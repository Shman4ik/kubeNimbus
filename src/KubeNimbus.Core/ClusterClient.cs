using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using k8s;
using k8s.Models;

namespace KubeNimbus.Core;

/// <summary>
/// Connection to one cluster (one kubeconfig context). All list operations are
/// streaming: watches are informer-style (list + watch with resourceVersion
/// resume, relist on 410 Gone) and everything honors cancellation mid-stream.
/// </summary>
/// <remarks>
/// KubernetesClient.Aot ships no reflection-based <c>WatchAsync</c> helper, so
/// watches and log follows are issued directly against the client's own
/// <see cref="Kubernetes.HttpClient"/> — that reuses its fully configured auth
/// (client cert on the handler, bearer/exec token via <see cref="Kubernetes.Credentials"/>)
/// and TLS. Watch frames are line-delimited JSON parsed with <see cref="JsonDocument"/>
/// (AOT-safe) and materialized through source-generated <see cref="KubernetesJson"/>.
/// Discovery, generic (CRD-capable) watch, server-side apply, events, exec and
/// port-forward live in the other <c>ClusterClient.*.cs</c> partial-class files;
/// they all funnel through the same <see cref="SendRequestAsync"/>/<see cref="WatchAsync{T}"/>
/// primitives declared here.
/// </remarks>
public sealed partial class ClusterClient : IDisposable
{
    private static readonly TimeSpan InitialBackoff = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The generated client every request goes through. Replaced, never mutated, by
    /// <see cref="RefreshCredentialsAsync"/> — which is how a tab re-resolves its
    /// credentials without a new <see cref="ClusterClient"/>: every inspector pane, fleet
    /// member and palette source holds <em>this</em> object, so swapping what is inside it
    /// reaches all of them at once, and none of them has to learn that a reconnect exists.
    /// </summary>
    private volatile Kubernetes _client;

    /// <summary>Clients replaced by a refresh, kept alive so streams already open on them are not cut.</summary>
    private readonly List<Kubernetes> _retired = [];

    private readonly Lock _gate = new();
    private Task? _refreshing;
    private DateTimeOffset _lastRefresh = DateTimeOffset.MinValue;
    private bool _disposed;

    /// <summary>
    /// How many replaced clients are kept for the streams still open on them. A credential
    /// that stays broken is refreshed on every retry of every watch; past this the oldest
    /// is disposed, which ends whatever was still reading from it.
    /// </summary>
    private const int MaxRetiredClients = 4;

    /// <summary>
    /// Watches that hit a 401 at the same moment (the list, the metrics poll, the
    /// Applications mode's reads) share one plugin run rather than each starting their own.
    /// </summary>
    private static readonly TimeSpan RefreshCoalesceWindow = TimeSpan.FromSeconds(5);

    public ClusterContext Context { get; }

    /// <summary>
    /// The HTTP version every request asks for: 2.0 unless <c>DISABLE_HTTP2</c> is set, read
    /// once when the client is built (<see cref="ApiServerHttpVersion"/>). Tests set it to
    /// compare the two in one process.
    /// </summary>
    internal Version RequestVersion { get; set; } = ApiServerHttpVersion.Current;

    /// <summary>The proxy from the cluster's <c>proxy-url</c>, or null when requests go direct. Tests read it.</summary>
    internal IWebProxy? Proxy { get; private set; }

    /// <summary>
    /// Whether the cluster entry sets <c>insecure-skip-tls-verify</c>: the API server's
    /// certificate is not checked at all, so anyone on the path can read the credential. The
    /// one case <see cref="ApiServerCertificateValidator"/> is not installed, and the app says
    /// so for as long as such a tab is connected.
    /// </summary>
    public bool SkipsTlsVerification { get; private set; }

    /// <summary>
    /// Whether the cluster entry's server is a plain <c>http://</c> URL: no TLS at all, so the
    /// credential and every response cross the network readable by anyone on the path (ENG-59).
    /// Stated the way <see cref="SkipsTlsVerification"/> is, and where both are true this is
    /// the one that applies — there is no certificate to skip checking.
    /// </summary>
    public bool UsesPlainHttp => string.Equals(_client.BaseUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);

    private ClusterClient(ClusterContext context, ClientSetup setup)
    {
        Context = context;
        _client = Create(setup);
        Proxy = setup.Proxy;
        SkipsTlsVerification = SkipsTls(setup);
        Watches = new WatchCache((descriptor, @namespace, connectionLost, ct) =>
            WatchResourceAsync(descriptor, @namespace, connectionLost, ct));
    }

    /// <summary>
    /// The shared list+watch of each collection this connection reads: the Resources list, the
    /// Applications mode and the fleet views go through it, so one kind is listed once however
    /// many of them show it, and the last few kinds stay live after they are left. A watch with
    /// a label or field selector is not a collection and goes to <see cref="WatchResourceAsync"/>.
    /// </summary>
    public WatchCache Watches { get; }

    private static bool SkipsTls(ClientSetup setup) => setup.Configuration.SkipTlsVerify;

    /// <summary>
    /// A generated client for <paramref name="setup"/>, with kubeNimbus's own rules on both of
    /// its transports — the <c>SocketsHttpHandler</c> every HTTP request goes through and the
    /// <c>ClientWebSocket</c> exec and port-forward open, which the handler's settings never
    /// reach:
    /// <list type="bullet">
    /// <item>the API server's certificate is checked by <see cref="ApiServerCertificateValidator"/>,
    /// replacing the library's callback, which ignores a host-name mismatch;</item>
    /// <item><c>tls-server-name</c> and the kubeconfig's impersonation are sent
    /// (<see cref="ApiServerRequestHandler"/>, <see cref="ApiServerWebSocketBuilder"/>);</item>
    /// <item>the proxy from <c>proxy-url</c> reaches the WebSocket too.</item>
    /// </list>
    /// </summary>
    /// <remarks>
    /// The handler is private to the library, so it is captured through
    /// <c>FirstMessageHandlerSetup</c> (chained after whatever the setup put there — the
    /// proxy), and the callback is replaced after the constructor returns: the library assigns
    /// its own in <c>InitializeFromConfig</c>, which runs after that hook. No request has been
    /// sent at that point, so nothing ever goes out under the library's check.
    /// <c>ApiServerTlsTests</c> pin every case, and fail if this replacement is removed.
    /// </remarks>
    private static Kubernetes Create(ClientSetup setup)
    {
        var configuration = setup.Configuration;
        SocketsHttpHandler? handler = null;
        var previous = configuration.FirstMessageHandlerSetup;
        configuration.FirstMessageHandlerSetup = h =>
        {
            previous?.Invoke(h);
            ApiServerHttpVersion.Configure(h, compress: !setup.DisableCompression);
            handler = h;
        };

        var client = new Kubernetes(configuration, new ApiServerRequestHandler(configuration.TlsServerName, setup.Impersonation));
        try
        {
            var validator = ApiServerCertificateValidator.For(configuration, client.BaseUri);
            if (validator is not null)
            {
                // Fail closed: without the handler there is no way to replace the library's check.
                (handler ?? throw new InvalidOperationException("The client library did not expose its HTTP handler; refusing to connect with its certificate check."))
                    .SslOptions.RemoteCertificateValidationCallback = validator.Validate;
            }

            var proxy = setup.Proxy;
            var tlsServerName = configuration.TlsServerName;
            var impersonation = setup.Impersonation;
            client.CreateWebSocketBuilder = () => new ApiServerWebSocketBuilder(proxy, validator, tlsServerName, impersonation);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Re-reads the kubeconfig and re-runs its credential plugin, then routes every later
    /// request through a client built from the result. The answer to an expired session:
    /// after <c>aws sso login</c> in a terminal, this is what picks the new credential up
    /// without closing the tab.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Hard rule 4 is why this re-runs rather than remembers. Nothing the plugin returned
    /// is kept anywhere but inside the configuration it was built into — the same as the
    /// first connect.
    /// </para>
    /// <para>
    /// It also covers what the library does not: a plugin that returns a client
    /// <em>certificate</em> gets no refresh provider upstream (only token-returning plugins
    /// do), so before this such a connection went stale for the life of the tab.
    /// </para>
    /// <para>
    /// Single-flight, and without <paramref name="force"/> a refresh that finished within
    /// the last few seconds counts: several watches failing together must not start one
    /// SSO prompt each. Streams already open on the old client are left to finish; it is
    /// disposed with this object.
    /// </para>
    /// </remarks>
    public Task RefreshCredentialsAsync(bool force = false, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_refreshing is { IsCompleted: false } running)
            {
                return running.WaitAsync(cancellationToken);
            }

            if (!force && DateTimeOffset.UtcNow - _lastRefresh < RefreshCoalesceWindow)
            {
                return _refreshing ?? Task.CompletedTask;
            }

            _refreshing = RefreshCoreAsync();
            return _refreshing.WaitAsync(cancellationToken);
        }
    }

    private async Task RefreshCoreAsync()
    {
        try
        {
            var setup = await Kubeconfig.BuildClientSetupAsync(Context).ConfigureAwait(false);
            var fresh = Create(setup);
            lock (_gate)
            {
                if (_disposed)
                {
                    fresh.Dispose();
                    return;
                }

                _retired.Add(_client);
                _client = fresh;

                // A new credential can be a different identity (another SSO role), so who
                // the server says this connection is gets asked again.
                _username = null;
                Proxy = setup.Proxy;
                SkipsTlsVerification = SkipsTls(setup);
                while (_retired.Count > MaxRetiredClients)
                {
                    _retired[0].Dispose();
                    _retired.RemoveAt(0);
                }
            }
        }
        finally
        {
            lock (_gate)
            {
                _lastRefresh = DateTimeOffset.UtcNow;
            }
        }
    }

    /// <summary>
    /// Whether <paramref name="exception"/> is the API server refusing the credentials —
    /// a 401 from either the hand-rolled requests or the generated client.
    /// </summary>
    public static bool IsUnauthorized(Exception exception) => exception switch
    {
        HttpRequestException { StatusCode: HttpStatusCode.Unauthorized } => true,
        k8s.Autorest.HttpOperationException { Response.StatusCode: HttpStatusCode.Unauthorized } => true,
        _ => false,
    };

    /// <summary>
    /// Builds a client for the given context. Credentials (including exec
    /// plugins) are resolved through the kubeconfig chain right now, never
    /// from app storage.
    /// </summary>
    /// <remarks>
    /// Blocks the calling thread while the kubeconfig is read and any exec plugin
    /// runs, so it is for tests and tooling only. Never call it on the UI thread:
    /// that is what hung the NativeAOT build at startup — see
    /// <see cref="Kubeconfig.BuildClientConfigAsync"/>. The app uses
    /// <see cref="ConnectAsync"/>.
    /// </remarks>
    public static ClusterClient Connect(ClusterContext context) =>
        new(context, Kubeconfig.BuildClientSetup(context));

    /// <summary>
    /// <see cref="Connect"/> without blocking the caller: the kubeconfig read,
    /// certificate loading and any exec credential plugin all run on the thread pool.
    /// </summary>
    public static async Task<ClusterClient> ConnectAsync(
        ClusterContext context,
        CancellationToken cancellationToken = default)
    {
        var setup = await Kubeconfig.BuildClientSetupAsync(context, cancellationToken).ConfigureAwait(false);
        return new ClusterClient(context, setup);
    }

    private string? _serverVersion;
    private Task<VersionInfo>? _versionRequest;

    /// <summary>
    /// Set from <see cref="Preload"/> until <c>/version</c> answers: a 401 in that window is
    /// the connect's to report, so a watch that meets one stops instead of running the
    /// credential plugin a second time beside a connect that is about to fail.
    /// </summary>
    private volatile bool _connecting;

    /// <summary>
    /// Starts the lists a connect is about to show (<see cref="WatchCache.Preload"/>), to be sent
    /// together with <see cref="GetServerVersionAsync"/>. A list that waits for <c>/version</c>
    /// costs the first screen one more round trip, 300 ms to a cluster on the other side of the
    /// world. Call <see cref="EndPreload"/> once the screen has taken its own, or the connect failed.
    /// </summary>
    public Task Preload(IEnumerable<(ResourceDescriptor Descriptor, string? Namespace)> collections)
    {
        _connecting = true;
        return Watches.Preload(collections);
    }

    /// <summary>Stops what <see cref="Preload"/> started and no list took.</summary>
    public void EndPreload()
    {
        _connecting = false;
        Watches.ReleaseUnclaimed();
    }

    /// <summary>
    /// <c>GET /version</c> — the connect path's reachability check.
    /// </summary>
    /// <remarks>
    /// Through <see cref="SendRequestAsync"/> rather than the generated
    /// <c>Version.GetCodeAsync</c>, because this is the first request a connect makes
    /// and therefore the one that meets whatever sits between the app and a cluster it
    /// cannot reach. The generated call reported a VPN or proxy sign-in page answering
    /// 200 with HTML as <c>'&lt;' is an invalid start of a value</c>, and a 502 as
    /// <c>Operation returned an invalid status code 'BadGateway'</c>; both now say what
    /// answered instead.
    /// </remarks>
    public Task<VersionInfo> GetServerVersionAsync(CancellationToken cancellationToken = default) =>
        _versionRequest = ReadServerVersionAsync(cancellationToken);

    private async Task<VersionInfo> ReadServerVersionAsync(CancellationToken cancellationToken)
    {
        using var response = await SendRequestAsync(
            HttpMethod.Get, "version", content: null, HttpCompletionOption.ResponseContentRead, cancellationToken)
            .ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        VersionInfo? version;
        try
        {
            version = KubernetesJson.Deserialize<VersionInfo>(body);
        }
        catch (JsonException)
        {
            version = null;
        }

        if (version is not { GitVersion.Length: > 0 })
        {
            throw NotAnApiServer(response, body);
        }

        // A server upgraded under an open tab. Not on the first answer: a catalog already here
        // was read beside this request, from the same server.
        if (_serverVersion is { } before && before != version.GitVersion) _resourceCatalog = null;
        _serverVersion = version.GitVersion;
        _connecting = false;
        return version;
    }

    /// <summary>
    /// Something answered <c>/version</c> successfully, but not with a Kubernetes
    /// version — a VPN portal, a corporate proxy's sign-in page, or the wrong port.
    /// </summary>
    private HttpRequestException NotAnApiServer(HttpResponseMessage response, string body)
    {
        var contentType = response.Content.Headers.ContentType?.MediaType;
        var head = body.Trim();
        head = head.Length == 0 ? "an empty response" : head.Length > 120 ? $"\"{head[..120]}…\"" : $"\"{head}\"";
        return new HttpRequestException(
            $"{_client.BaseUri.GetLeftPart(UriPartial.Authority)} answered, but not as a Kubernetes API server "
            + $"({(contentType is null ? "" : contentType + ": ")}{head}). A VPN, proxy or sign-in page may be in the way.");
    }

    /// <summary>
    /// Generic informer loop: paginated initial list (emitting Added per item
    /// after a Reset), then a resumable watch against <paramref name="listPath"/>.
    /// A relist inside the same stream (410 Gone, an <c>ERROR</c> frame, a lost first list)
    /// is a diff against what the reader already holds, keyed by <paramref name="keyOf"/>,
    /// and never another Reset (see <see cref="ListAndEmitAsync{T}"/>).
    /// <paramref name="extraQuery"/> is appended verbatim to the watch request's own
    /// query string (it must already start with <c>&amp;</c> and be escaped); the
    /// paginated list applies the same narrowing through <paramref name="listPage"/>.
    /// </summary>
    private async IAsyncEnumerable<ResourceEvent<T>> WatchAsync<T>(
        string listPath,
        Func<string?, CancellationToken, Task<(IList<T> Items, string? Continue, string? ResourceVersion)>> listPage,
        Func<JsonElement, T?> deserialize,
        Func<T, string?> resourceVersionOf,
        Func<T, string> keyOf,
        Action<Exception>? connectionLost,
        [EnumeratorCancellation] CancellationToken cancellationToken,
        string extraQuery = "",
        bool watchable = true)
        where T : class
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var channel = Channel.CreateUnbounded<ResourceEvent<T>>(
            new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });

        var pump = PumpAsync(listPath, listPage, deserialize, resourceVersionOf, keyOf, channel.Writer, connectionLost, extraQuery, watchable, linked.Token);
        try
        {
            await foreach (var evt in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return evt;
            }
        }
        finally
        {
            await linked.CancelAsync().ConfigureAwait(false);
            try
            {
                await pump.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // expected on cancellation
            }
        }
    }

    private async Task PumpAsync<T>(
        string listPath,
        Func<string?, CancellationToken, Task<(IList<T> Items, string? Continue, string? ResourceVersion)>> listPage,
        Func<JsonElement, T?> deserialize,
        Func<T, string?> resourceVersionOf,
        Func<T, string> keyOf,
        ChannelWriter<ResourceEvent<T>> writer,
        Action<Exception>? connectionLost,
        string extraQuery,
        bool watchable,
        CancellationToken ct)
        where T : class
    {
        try
        {
            var backoff = InitialBackoff;
            string? resourceVersion = null;
            var needRelist = true;

            // Set when a connection is lost and cleared by the next frame that says the stream is
            // back (#363); see the lost-connection catch below.
            var reconnecting = false;

            // What the reader holds, by key: every object this stream has delivered and not
            // deleted. A relist is a diff against it rather than a Reset (see ListAndEmitAsync).
            var held = new Dictionary<string, T>(StringComparer.Ordinal);

            // Relists asked for by the server (410 Gone, an ERROR frame) with no watch event
            // between them. The first one runs at once: after a laptop sleep or a VPN drop the
            // resourceVersion has simply expired. A second in a row means the watch fails the
            // same way every time ("Too large resource version" behind a load balancer whose
            // API servers disagree), and without a pause that was a tight loop of full lists.
            var relistsInARow = 0;

            async Task BackOffAsync()
            {
                await Task.Delay(backoff, ct).ConfigureAwait(false);
                backoff = backoff * 2 > MaxBackoff ? MaxBackoff : backoff * 2;
            }

            async Task RelistAskedAsync()
            {
                needRelist = true;
                if (++relistsInARow > 1)
                {
                    await BackOffAsync().ConfigureAwait(false);
                }
            }

            await writer.WriteAsync(ResourceEvent<T>.Reset, ct).ConfigureAwait(false);

            while (!ct.IsCancellationRequested)
            {
                try
                {
                    if (needRelist)
                    {
                        resourceVersion = await ListAndEmitAsync(listPage, keyOf, resourceVersionOf, held, writer, ct).ConfigureAwait(false);

                        // The list is complete. Reset was the *start* of the first one, so
                        // this is the only frame that can honestly end a "loading" state:
                        // an empty namespace produces a Reset and no Added at all, so a
                        // consumer with nothing else to wait for is left choosing between
                        // a spinner that never stops and an empty list rendered while the
                        // list request is still in flight (UI rule 18). After a relist it
                        // says the reader is current again, which clears a warning line.
                        await writer.WriteAsync(ResourceEvent<T>.Synced, ct).ConfigureAwait(false);
                        needRelist = false;
                        reconnecting = false;
                        if (relistsInARow == 0)
                        {
                            backoff = InitialBackoff;
                        }
                    }

                    if (!watchable || resourceVersion is not { } resumeFrom)
                    {
                        // Nothing to watch: discovery said the kind has no `watch` verb
                        // (metrics.k8s.io's PodMetrics and NodeMetrics: get and list only), or
                        // the list carried no resourceVersion to resume from. Asking anyway
                        // failed on every attempt (a 405, or a null dereference), and the pane
                        // said "Watch connection lost … retrying" for ever. The list stands as
                        // read until the reader leaves; a Refresh relists through a new pump.
                        // This holds no socket and runs no loop, so an idle WatchCache entry
                        // in this state costs only the objects it keeps.
                        await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
                        continue;
                    }

                    var relist = await StreamWatchAsync(
                        listPath, resumeFrom, deserialize, resourceVersionOf, keyOf, held, writer,
                        rv =>
                        {
                            // Any frame, a bookmark included, says this watch works.
                            resourceVersion = rv ?? resourceVersion;
                            relistsInARow = 0;
                        },
                        extraQuery, connectionLost, ct,
                        opened: () =>
                        {
                            if (reconnecting)
                            {
                                // The server answered the resumed watch: the reader is as up to
                                // date as a resumed watch makes it, which is what Synced says.
                                reconnecting = false;
                                writer.TryWrite(ResourceEvent<T>.Synced);
                            }
                        }).ConfigureAwait(false);
                    if (relist)
                    {
                        await RelistAskedAsync().ConfigureAwait(false);
                    }
                    else if (relistsInARow == 0)
                    {
                        // The watch closed cleanly (server timeout): loop resumes from the
                        // last observed resourceVersion with no relist.
                        backoff = InitialBackoff;
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Gone)
                {
                    await RelistAskedAsync().ConfigureAwait(false);
                }
                catch (Exception ex) when (WatchRefusedException.From(ex) is { } refused)
                {
                    // A 403 is an answer, not a lost connection: asking again every backoff
                    // changes nothing (#339). The stream ends with the server's sentence, so a
                    // selector watch that does not go through WatchCache (a workload's pods, a
                    // Service's endpoints, the pods on a node) stops too, and its reader states
                    // the refusal the way it states any other ending (#354).
                    writer.Complete(refused);
                    return;
                }
                catch (WatchFrameTooLargeException ex)
                {
                    // Said in its own words rather than as a lost connection, and relisted after
                    // the backoff rather than at once: a server that sends the same frame again
                    // must not turn this into a tight loop.
                    connectionLost?.Invoke(new UnreadableObjectException(ex.Message));
                    needRelist = true;
                    await Task.Delay(backoff, ct).ConfigureAwait(false);
                    backoff = backoff * 2 > MaxBackoff ? MaxBackoff : backoff * 2;
                }
                catch (Exception ex) when (_connecting && IsUnauthorized(ex))
                {
                    writer.Complete(ex);
                    return;
                }
                catch (Exception ex) when (IsUnauthorized(ex))
                {
                    // A 401 is not a transient fault: retrying with the same credential
                    // fails the same way for ever, which is what this loop used to do. It
                    // means the credential has expired or been revoked, so the kubeconfig is
                    // read again and its plugin re-run before the retry — and a sign-in done
                    // in a terminal meanwhile is picked up by the next attempt, with no
                    // reconnect and no closed tab. Relisting afterwards, because whatever
                    // happened while the watch was refused was not seen.
                    string outcome;
                    try
                    {
                        await RefreshCredentialsAsync(force: false, ct).ConfigureAwait(false);
                        outcome = "re-read the kubeconfig";
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception refresh)
                    {
                        outcome = $"re-reading the kubeconfig failed: {Describe(refresh)}";
                    }

                    connectionLost?.Invoke(new WatchConnectionException(
                        $"The cluster rejected the credentials (401) — they have probably expired. kubeNimbus {outcome}; retrying in {backoff.TotalSeconds:0}s. Sign in again and the retry picks it up.",
                        ex,
                        credentialsRejected: true));
                    needRelist = true;
                    await Task.Delay(backoff, ct).ConfigureAwait(false);
                    backoff = backoff * 2 > MaxBackoff ? MaxBackoff : backoff * 2;
                }
                catch (Exception ex)
                {
                    connectionLost?.Invoke(new WatchConnectionException(
                        $"Watch connection lost ({Describe(ex)}); retrying in {backoff.TotalSeconds:0}s.", ex));

                    // The retry resumes from the last resourceVersion and keeps what the reader
                    // holds: a relist would cost a full list at every backoff of an outage (and
                    // before relists became diffs, a Reset that blanked every list). But a reader clears
                    // its "connection lost" line on the next frame, and a resumed watch on a
                    // quiet collection sends none: the QA run left a Service pane on "retrying in
                    // 16s" for minutes with a healthy watch behind it (#363). So the first
                    // resumed watch the server answers after a loss is followed by a Synced,
                    // the frame that says the reader is current again.
                    reconnecting = true;
                    await Task.Delay(backoff, ct).ConfigureAwait(false);
                    backoff = backoff * 2 > MaxBackoff ? MaxBackoff : backoff * 2;
                }
            }

            writer.Complete();
        }
        catch (OperationCanceledException)
        {
            writer.Complete();
            throw;
        }
        catch (Exception ex)
        {
            writer.Complete(ex);
        }
    }

    /// <summary>
    /// What to put in the disconnected banner. The API server's own sentence
    /// when we have one ("pods is forbidden: …"); a bare exception type name
    /// otherwise, which is all a transport failure can honestly offer.
    /// </summary>
    private static string Describe(Exception ex) => ex switch
    {
        KubernetesApiException { ServerMessage: { } serverMessage } => serverMessage,

        // A token refresh that ran the plugin mid-session and failed: its own sentence
        // ("could not reach login.example.com") is the diagnosis, and the bare type name
        // this used to print was the one thing in the banner nobody could act on.
        ExecCredentialException or KubeconfigSetupException => ex.Message,

        // The certificate changed under a running tab (or the tab was opened before this
        // check existed): which name was expected is the whole diagnosis.
        _ when ApiServerCertificateException.Find(ex) is { } refusal => refusal.Message,
        _ => ex.GetType().Name,
    };

    /// <summary>
    /// Lists the collection page by page and tells the reader what changed against
    /// <paramref name="held"/>, the objects it already holds: an <c>Added</c> for a key it does
    /// not hold, a <c>Modified</c> for one whose resourceVersion moved, nothing for one that did
    /// not, and once the last page is in, a <c>Deleted</c> for every held key the list no longer
    /// names. On the stream's first list <paramref name="held"/> is empty, so that is an
    /// <c>Added</c> per object after the Reset, as before.
    /// </summary>
    /// <remarks>
    /// A relist used to start with a Reset, on which every list clears its rows, its selection
    /// and its warning and shows the spinner again: after a laptop sleep or a VPN drop longer
    /// than the API server's watch cache keeps, the list blanked, and on a 10 000-pod list every
    /// reader received 10 000 <c>Added</c> again. If the list fails part-way, what it delivered
    /// is already in <paramref name="held"/>, and the next attempt diffs against that.
    /// </remarks>
    private static async Task<string?> ListAndEmitAsync<T>(
        Func<string?, CancellationToken, Task<(IList<T> Items, string? Continue, string? ResourceVersion)>> listPage,
        Func<T, string> keyOf,
        Func<T, string?> resourceVersionOf,
        Dictionary<string, T> held,
        ChannelWriter<ResourceEvent<T>> writer,
        CancellationToken ct)
        where T : class
    {
        string? continueToken = null;
        string? resourceVersion = null;
        HashSet<string>? listed = held.Count == 0 ? null : new HashSet<string>(StringComparer.Ordinal);
        do
        {
            var (items, next, rv) = await listPage(continueToken, ct).ConfigureAwait(false);
            foreach (var item in items)
            {
                var key = keyOf(item);
                listed?.Add(key);
                ResourceEventType? type = ResourceEventType.Added;
                if (held.TryGetValue(key, out var before))
                {
                    type = resourceVersionOf(item) is { } now && now == resourceVersionOf(before)
                        ? null
                        : ResourceEventType.Modified;
                }

                held[key] = item;
                if (type is { } t)
                {
                    await writer.WriteAsync(new ResourceEvent<T>(t, item), ct).ConfigureAwait(false);
                }
            }

            resourceVersion = rv ?? resourceVersion;
            continueToken = next;
        } while (!string.IsNullOrEmpty(continueToken));

        if (listed is not null && listed.Count < held.Count)
        {
            foreach (var (key, gone) in held.Where(pair => !listed.Contains(pair.Key)).ToList())
            {
                held.Remove(key);
                await writer.WriteAsync(new ResourceEvent<T>(ResourceEventType.Deleted, gone), ct).ConfigureAwait(false);
            }
        }

        return resourceVersion;
    }

    /// <summary>
    /// Opens one watch connection and pumps events until it closes. Returns true
    /// when the server signalled that a full relist is required (410 Gone / Error
    /// frame), false when the watch simply ended (idle timeout).
    /// </summary>
    private async Task<bool> StreamWatchAsync<T>(
        string listPath,
        string resourceVersion,
        Func<JsonElement, T?> deserialize,
        Func<T, string?> resourceVersionOf,
        Func<T, string> keyOf,
        Dictionary<string, T> held,
        ChannelWriter<ResourceEvent<T>> writer,
        Action<string?> updateResourceVersion,
        string extraQuery,
        Action<Exception>? connectionLost,
        CancellationToken ct,
        Action? opened = null)
        where T : class
    {
        var query = $"?watch=true&allowWatchBookmarks=true&resourceVersion={Uri.EscapeDataString(resourceVersion)}{extraQuery}";
        using var response = await SendStreamingGetAsync(listPath + query, ct).ConfigureAwait(false);

        if (response.StatusCode == System.Net.HttpStatusCode.Gone)
        {
            return true;
        }

        if (response.StatusCode == System.Net.HttpStatusCode.Forbidden)
        {
            // A refused watch (list allowed, watch not) ends the stream (#354): read the
            // Status body so the refusal is stated in the server's words, which name the user
            // and the verb, rather than as "Response status code does not indicate success".
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
        }

        response.EnsureSuccessStatusCode();
        opened?.Invoke();

        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var reader = new BoundedLineReader(stream, MaxWatchFrameBytes, discardOverflow: false);

        while (true)
        {
            if (await reader.ReadLineAsync(ct).ConfigureAwait(false) is not { } line)
            {
                return false; // stream ended cleanly
            }

            if (line.Truncated)
            {
                // One frame is one object, and no object an API server stores comes near the
                // cap. Reading on would mean holding an unbounded line in memory; reading past
                // it would mean resuming mid-frame. Neither, so the stream ends here and the
                // pump relists after its backoff.
                throw new WatchFrameTooLargeException(
                    $"A watch frame was larger than {MaxWatchFrameBytes / (1024 * 1024)} MiB"
                    + $" ({ClusterJson.NameOf(line.Bytes.Span)}); kubeNimbus does not read frames that large.");
            }

            if (line.Bytes.IsEmpty)
            {
                continue;
            }

            JsonDocument doc;
            try
            {
                doc = ClusterJson.Parse(line.Bytes);
            }
            catch (JsonException ex)
            {
                // One object the app cannot read — nested past the depth limit, or not JSON —
                // costs that object, not the watch. It is said, and the stream goes on.
                connectionLost?.Invoke(new UnreadableObjectException(
                    $"Skipped {ClusterJson.Describe(line.Bytes.Span, ex)}: kubeNimbus could not read it."));
                continue;
            }

            using var owned = doc;
            var root = doc.RootElement;
            if (!root.TryGetProperty("type", out var typeEl) || !root.TryGetProperty("object", out var objEl))
            {
                continue;
            }

            var typeName = typeEl.ValueKind == JsonValueKind.String ? typeEl.GetString() : null;
            if (string.Equals(typeName, "ERROR", StringComparison.Ordinal))
            {
                // Expired resourceVersion or similar: caller must relist.
                return true;
            }

            T? resource;
            try
            {
                resource = deserialize(objEl);
            }
            catch (JsonException ex)
            {
                connectionLost?.Invoke(new UnreadableObjectException(
                    $"Skipped {ClusterJson.Describe(line.Bytes.Span, ex)}: kubeNimbus could not read it."));
                continue;
            }

            if (resource is null)
            {
                continue;
            }

            updateResourceVersion(resourceVersionOf(resource));

            if (string.Equals(typeName, "BOOKMARK", StringComparison.Ordinal))
            {
                continue; // bookmark only advances resourceVersion
            }

            var mapped = typeName switch
            {
                "ADDED" => ResourceEventType.Added,
                "MODIFIED" => ResourceEventType.Modified,
                "DELETED" => ResourceEventType.Deleted,
                _ => (ResourceEventType?)null,
            };
            if (mapped is { } m)
            {
                if (m == ResourceEventType.Deleted)
                {
                    held.Remove(keyOf(resource));
                }
                else
                {
                    held[keyOf(resource)] = resource;
                }

                await writer.WriteAsync(new ResourceEvent<T>(m, resource), ct).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Streams pod log lines. With follow=true the stream stays open until the
    /// pod goes away or <paramref name="cancellationToken"/> fires — cancellation
    /// is honored mid-stream, not just between lines. <paramref name="previous"/>
    /// fetches the prior (crashed/restarted) container instance's logs instead
    /// of the current one — the API server rejects follow=true with previous=true,
    /// so callers should pass follow=false alongside it. <paramref name="sinceSeconds"/>
    /// requests lines since the given number of seconds ago; omit both range arguments
    /// to request everything the kubelet still retains. <paramref name="timestamps"/>
    /// asks the server to prefix each line with an RFC3339 timestamp; the caller
    /// decides whether to display it (a client-side toggle can strip the prefix
    /// without needing to re-stream). <paramref name="responseReady"/> fires after
    /// successful HTTP headers arrive, even when a follow has not yielded a line.
    /// </summary>
    public async IAsyncEnumerable<string> StreamPodLogsAsync(
        string @namespace,
        string podName,
        string? container = null,
        bool follow = true,
        int? tailLines = null,
        int? sinceSeconds = null,
        bool previous = false,
        bool timestamps = false,
        Action? responseReady = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var path = $"api/v1/namespaces/{ResourceDescriptor.PathSegment(@namespace, "namespace")}/pods/{ResourceDescriptor.PathSegment(podName)}/log";
        var query = $"?follow={(follow ? "true" : "false")}";
        if (container is not null)
        {
            query += $"&container={Uri.EscapeDataString(container)}";
        }

        if (tailLines is { } tail)
        {
            query += $"&tailLines={tail}";
        }

        if (sinceSeconds is { } since)
        {
            query += $"&sinceSeconds={since}";
        }

        if (previous)
        {
            query += "&previous=true";
        }

        if (timestamps)
        {
            query += "&timestamps=true";
        }

        using var response = await SendStreamingGetAsync(path + query, cancellationToken).ConfigureAwait(false);

        // The two most common log failures on call — "previous terminated
        // container \"app\" in pod \"x\" not found" and "container \"app\" is
        // waiting to start: ContainerCreating" — are both plain 400s whose only
        // distinguishing content is the Status body. EnsureSuccessStatusCode
        // throws before reading it and leaves the user with "400 (Bad Request)".
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        responseReady?.Invoke();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var reader = new BoundedLineReader(stream, MaxLogLineBytes);

        while (true)
        {
            if (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is not { } line)
            {
                yield break;
            }

            yield return line.Truncated ? TruncatedLogLine(line.Bytes.Span) : line.Text;
        }
    }

    /// <summary>
    /// Issues a streaming GET against the client's own HttpClient with
    /// ResponseHeadersRead, applying the client's credentials so exec/token auth
    /// is honored. TLS and client-cert auth already live on the handler chain.
    /// </summary>
    private Task<HttpResponseMessage> SendStreamingGetAsync(string relativePath, CancellationToken ct) =>
        SendRequestAsync(HttpMethod.Get, relativePath, content: null, HttpCompletionOption.ResponseHeadersRead, ct);

    /// <summary>
    /// General-purpose request against the client's own HttpClient/credentials —
    /// the same auth path <see cref="SendStreamingGetAsync"/> uses, generalized
    /// with method/body/completion-option so discovery, generic get/apply/delete
    /// and events (the other <c>ClusterClient.*.cs</c> files) don't need their own
    /// copy of the credential-injection dance.
    /// </summary>
    internal async Task<HttpResponseMessage> SendRequestAsync(
        HttpMethod method, string relativePath, HttpContent? content, HttpCompletionOption completion, CancellationToken ct,
        string? accept = null, string? ifNoneMatch = null)
    {
        // The read-only switch's backstop (#464): refused before a credential plugin runs or
        // a byte is sent, whatever command asked.
        EnsureMayWrite(method, relativePath);

        // Read once: RefreshCredentialsAsync can replace the generated client between any
        // two reads, and one request should carry one client's credentials to that same
        // client's handler.
        var client = _client;
        var request = ApiServerHttpVersion.NewRequest(method, new Uri(client.BaseUri, relativePath), content, RequestVersion);
        if (accept is not null) request.Headers.TryAddWithoutValidation("Accept", accept);
        if (ifNoneMatch is not null) request.Headers.TryAddWithoutValidation("If-None-Match", ifNoneMatch);
        if (client.Credentials is { } credentials)
        {
            // An expired exec token is refreshed here, by running the plugin again —
            // so a plugin failing mid-session (VPN dropped) is translated the same way
            // as one failing at connect.
            await ExecCredentialCapture.RunAsync(() => credentials.ProcessHttpRequestAsync(request, ct)).ConfigureAwait(false);
        }

        return await client.HttpClient.SendAsync(request, completion, ct).ConfigureAwait(false);
    }

    /// <summary>Buffered GET returning a parsed JSON document — caller disposes.</summary>
    internal async Task<JsonDocument> GetJsonDocumentAsync(string relativePath, CancellationToken ct)
    {
        using var response = await SendRequestAsync(
            HttpMethod.Get, relativePath, content: null, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
        await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
        var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        return await ClusterJson.ParseAsync(stream, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Throws <see cref="KubernetesApiException"/> carrying the API server's own
    /// <c>message</c> when <paramref name="response"/> failed.
    /// </summary>
    /// <remarks>
    /// <see cref="HttpResponseMessage.EnsureSuccessStatusCode"/> throws *before*
    /// the body is read, so everything the server said about why is discarded:
    /// the user gets "Response status code does not indicate success: 403
    /// (Forbidden)" instead of <c>secrets "db-creds" is forbidden: User "x"
    /// cannot get resource "secrets" in namespace "y"</c>, which names the
    /// object, the subject and the fix. Every failure the API server produces
    /// carries a <c>Status</c> body; it is parsed with <see cref="JsonDocument"/>
    /// for the same reason watch frames are — AOT-safe, and the shape is one
    /// field deep. Success is left untouched: the body may be a stream this
    /// method must not consume.
    /// </remarks>
    internal static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        string body;
        try
        {
            body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // An unreadable error body must not replace the status code with a
            // different, less useful exception.
            body = "";
        }

        throw KubernetesApiException.From(response.StatusCode, response.ReasonPhrase, body);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Watches.Dispose();
            foreach (var retired in _retired)
            {
                retired.Dispose();
            }

            _retired.Clear();
            _client.Dispose();
        }
    }
}

/// <summary>
/// A non-success response from the API server, carrying the <c>message</c> out
/// of its <c>Status</c> body in <see cref="Exception.Message"/> and
/// <see cref="ServerMessage"/>.
/// </summary>
/// <remarks>
/// It derives from <see cref="HttpRequestException"/> deliberately: the informer
/// loop's 410-Gone relist branch and discovery's "this group vanished mid-walk"
/// guard both key off that type and its <see cref="HttpRequestException.StatusCode"/>,
/// and so do the App layer's generic catches — this must be strictly more
/// informative than what it replaced, never a new type they miss.
/// </remarks>
public sealed class KubernetesApiException : HttpRequestException
{
    private KubernetesApiException(
        string message, System.Net.HttpStatusCode statusCode, string? serverMessage, string body)
        : base(message, inner: null, statusCode)
    {
        ServerMessage = serverMessage;
        Body = body;
    }

    /// <summary>The server's own explanation, or null when the body wasn't a Status.</summary>
    public string? ServerMessage { get; }

    /// <summary>The raw response body, for a details view. Empty when it couldn't be read.</summary>
    public string Body { get; }

    internal static KubernetesApiException From(System.Net.HttpStatusCode statusCode, string? reasonPhrase, string body)
    {
        var serverMessage = ReadStatusMessage(body);
        var statusText = $"{(int)statusCode} {reasonPhrase ?? statusCode.ToString()}";

        // Server message first: it is the sentence a user acts on, and the code
        // is context, not the headline.
        return new KubernetesApiException(
            serverMessage is null ? statusText : $"{serverMessage} ({statusText})",
            statusCode,
            serverMessage,
            body);
    }

    /// <summary>
    /// Pulls <c>message</c> out of a Kubernetes <c>Status</c> body. A body that
    /// isn't JSON (a proxy's HTML error page, say) is still worth showing, but
    /// only its head — an unbounded blob in an exception message is unreadable.
    /// </summary>
    internal static string? ReadStatusMessage(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var doc = ClusterJson.Parse(body);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("message", out var message)
                && message.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(message.GetString())
                    ? message.GetString()
                    : null;
        }
        catch (JsonException)
        {
            var trimmed = body.Trim();
            return trimmed.Length <= MaxNonJsonBodyChars ? trimmed : trimmed[..MaxNonJsonBodyChars] + "…";
        }
    }

    private const int MaxNonJsonBodyChars = 500;
}

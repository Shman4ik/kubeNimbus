using KubeNimbus.App.ViewModels;
using KubeNimbus.Core;

namespace KubeNimbus.App.Tests;

/// <summary>
/// FEAT-51 and FEAT-53 at the view-model: a failed connect is a state of the content area
/// with its own explanation and a Retry, never a blank pane with the reason in the status
/// bar; and the Reconnect affordance appears only where re-resolving credentials can help.
/// The failures here are real ones — a kubeconfig pointed at a loopback port nothing
/// listens on — so the report is what <see cref="ConnectionReport"/> makes of an actual
/// refused connection, not a hand-written stand-in.
/// </summary>
[NotInParallel]
public class ConnectionStateTests
{
    [Test]
    public async Task A_failed_connect_is_stated_in_the_content_area_with_what_was_tried()
    {
        TestObjects.RedirectStores();
        var kubeconfig = RefusedKubeconfig();
        var tab = new ClusterTabViewModel(new ClusterContext("refused", "refused", null, "tester", kubeconfig));

        await tab.ConnectCommand.ExecuteAsync(null);

        await Assert.That(tab.IsConnected).IsFalse();
        await Assert.That(tab.IsConnecting).IsFalse();
        await Assert.That(tab.HasConnectionFailure).IsTrue();

        var failure = tab.ConnectionFailure!;
        await Assert.That(failure.Report.Step).IsEqualTo(ConnectionReport.ReachingServer);
        await Assert.That(failure.Headline).Contains("127.0.0.1:1");
        await Assert.That(failure.Facts.Single(f => f.Label == "Kubeconfig").Value).IsEqualTo(kubeconfig);
        await Assert.That(failure.Facts.Single(f => f.Label == "Signs in with").Value).IsEqualTo("bearer token in the kubeconfig");

        // The status bar keeps a short line of its own; the explanation is on the page.
        await Assert.That(tab.Status).StartsWith("Connection failed");
        await Assert.That(tab.Status).DoesNotContain(failure.Detail);

        // Retry is live, and the Applications page shows the same failure rather than its
        // bare "Not connected".
        await Assert.That(failure.RetryCommand.CanExecute(null)).IsTrue();
        await Assert.That(tab.Applications.ShowsConnectionFailure).IsTrue();
        await Assert.That(tab.Applications.IsDisconnected).IsFalse();
    }

    [Test]
    public async Task Retry_replaces_the_failure_and_the_old_one_stops_following_the_tab()
    {
        TestObjects.RedirectStores();
        var tab = new ClusterTabViewModel(new ClusterContext("refused", "refused", null, "tester", RefusedKubeconfig()));
        await tab.ConnectCommand.ExecuteAsync(null);
        var first = tab.ConnectionFailure!;
        var notified = 0;
        first.PropertyChanged += (_, _) => notified++;

        await tab.ReconnectCommand.ExecuteAsync(null);
        tab.Terminal.Notice = "something happened";

        await Assert.That(tab.ConnectionFailure).IsNotNull();
        await Assert.That(ReferenceEquals(tab.ConnectionFailure, first)).IsFalse();
        await Assert.That(notified).IsEqualTo(0);
    }

    /// <summary>
    /// #272: a Reconnect that fails on a tab that was connected is reported like a first
    /// connect that fails — the failure view takes the list's place, in both modes — rather
    /// than as a status line over stale rows whose watch goes on retrying. Retrying from there
    /// goes through Reconnect again, not through a first connect that would re-apply the
    /// restored kind and namespace.
    /// </summary>
    [Test]
    public async Task A_failed_reconnect_on_a_connected_tab_shows_the_failure_view_in_place_of_its_rows()
    {
        TestObjects.RedirectStores();
        var context = new ClusterContext("refused", "refused", null, "tester", RefusedKubeconfig());
        var tab = new ClusterTabViewModel(context);
        tab.Client = await ClusterClient.ConnectAsync(context);
        tab.IsConnected = true;
        tab.Apply(TestObjects.Added(TestObjects.Pod("payments", "checkout-0")));
        tab.Applications.HasStarted = true;
        await Assert.That(tab.Applications.ShowsConnectionFailure).IsFalse();

        await tab.ReconnectCommand.ExecuteAsync(null);

        await Assert.That(tab.HasConnectionFailure).IsTrue();
        await Assert.That(tab.ConnectionFailure!.Report.Step).IsEqualTo(ConnectionReport.ReachingServer);
        await Assert.That(tab.ConnectionFailure.Facts.Single(f => f.Label == "Signs in with").Value).IsEqualTo("bearer token in the kubeconfig");
        await Assert.That(tab.IsConnected).IsFalse();
        await Assert.That(tab.Status).StartsWith("Reconnect failed");
        await Assert.That(tab.Applications.ShowsConnectionFailure).IsTrue();

        // Retry is Reconnect again, and a second failure replaces the first.
        var first = tab.ConnectionFailure;
        await first.RetryCommand.ExecuteAsync(null);
        await Assert.That(tab.ConnectionFailure).IsNotNull();
        await Assert.That(ReferenceEquals(tab.ConnectionFailure, first)).IsFalse();
        await Assert.That(tab.Status).StartsWith("Reconnect failed");
        await Assert.That(tab.Client).IsNotNull();
    }

    /// <summary>
    /// #294: a failed reconnect stops every watch the tab owns — the list's and the
    /// Applications mode's — and a kind change or a refresh behind the failure view starts
    /// nothing against the client that just failed. The Reconnect that succeeds starts both
    /// again. The server answers <c>/version</c> and holds everything else open, so a watch
    /// that starts stays started and nothing here depends on timing.
    /// </summary>
    [Test]
    public async Task A_failed_reconnect_stops_both_modes_and_a_successful_one_starts_them_again()
    {
        TestObjects.RedirectStores();
        await using var server = new VersionOnlyServer();
        var context = new ClusterContext("slow", "slow", null, "tester", server.Kubeconfig());
        var tab = new ClusterTabViewModel(context);
        tab.Client = await ClusterClient.ConnectAsync(context);
        tab.IsConnected = true;
        tab.Applications.Activate();
        tab.SelectKindCommand.Execute(new SidebarKindViewModel(TestObjects.PodDescriptor, "workload"));
        try
        {
            await Assert.That(tab.HasListWatch).IsTrue();
            await Assert.That(tab.Applications.IsReading).IsTrue();

            await tab.ShowReconnectFailureAsync(new HttpRequestException("No connection could be made"));

            await Assert.That(tab.HasListWatch).IsFalse();
            await Assert.That(tab.Applications.IsReading).IsFalse();
            await Assert.That(tab.Applications.HasStarted).IsFalse();
            await Assert.That(tab.Applications.ShowsConnectionFailure).IsTrue();

            // Behind the failure view: a kind change and a refresh start nothing.
            tab.SelectKindCommand.Execute(new SidebarKindViewModel(TestObjects.NodeDescriptor, "cluster"));
            tab.RefreshCommand.Execute(null);
            await Assert.That(tab.HasListWatch).IsFalse();
            await Assert.That(tab.IsListLoading).IsFalse();
            await Assert.That(tab.Applications.IsReading).IsFalse();

            await tab.ReconnectCommand.ExecuteAsync(null);

            await Assert.That(tab.HasConnectionFailure).IsFalse();
            await Assert.That(tab.IsConnected).IsTrue();
            await Assert.That(tab.HasListWatch).IsTrue();
            await Assert.That(tab.IsListLoading).IsTrue();
            await Assert.That(tab.Applications.IsReading).IsTrue();
            await Assert.That(tab.Applications.ShowsConnectionFailure).IsFalse();
        }
        finally
        {
            await tab.Applications.DisposeAsync();
        }
    }

    /// <summary>
    /// The first screen's lists go out with <c>/version</c>, not after it: every request here is
    /// held unanswered, and all of them have arrived. Once <c>/version</c> answers, both modes
    /// take the lists already under way, so each is asked for once.
    /// </summary>
    [Test]
    public async Task The_first_lists_are_asked_for_before_the_version_answers_and_only_once()
    {
        TestObjects.RedirectStores();
        string[] lists =
        [
            "/apis/apps/v1/deployments", "/apis/apps/v1/statefulsets", "/apis/apps/v1/daemonsets", "/apis/batch/v1/cronjobs",
            "/apis/batch/v1/jobs", "/apis/apps/v1/replicasets", "/api/v1/pods",
        ];
        using var server = new StubApiServer { Gate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        server.Respond("GET", "/version", System.Net.HttpStatusCode.OK, """{"major":"1","minor":"31","gitVersion":"v1.31.0"}""");
        server.Respond("GET", "/api/v1/namespaces", System.Net.HttpStatusCode.OK, """{"kind":"NamespaceList","metadata":{},"items":[]}""");
        foreach (var list in lists)
        {
            // No resourceVersion: listed once and held, so a second request is a second list.
            server.Respond("GET", list, System.Net.HttpStatusCode.OK, """{"kind":"List","metadata":{},"items":[]}""");
        }

        var tab = new ClusterTabViewModel(server.Context);
        tab.Applications.Activate();
        var connect = tab.ConnectCommand.ExecuteAsync(null);
        string[] expected = ["/version", "/api", "/apis", "/api/v1/namespaces", "/api/v1/secrets", .. lists];
        try
        {
            await WaitForAsync(() => expected.All(p => server.Requests.Any(r => r.Path == p)));
            await Assert.That(expected.Where(p => server.Requests.All(r => r.Path != p))).IsEmpty();
            await Assert.That(tab.IsConnected).IsFalse();

            server.Gate.TrySetResult(true);
            await connect.WaitAsync(TimeSpan.FromSeconds(10));
            await Assert.That(tab.IsConnected).IsTrue();
            await Assert.That(tab.Applications.HasStarted).IsTrue();
            await Task.Delay(200);
            await Assert.That(lists.Where(l => server.Requests.Count(r => r.Path == l) != 1)).IsEmpty();
        }
        finally
        {
            await tab.Applications.DisposeAsync();
            tab.Client?.Dispose();
        }
    }

    /// <summary>A tab whose Applications mode is not on screen asks for none of its lists.</summary>
    [Test]
    public async Task A_tab_in_the_resources_mode_asks_early_for_its_own_list_only()
    {
        var tab = new ClusterTabViewModel(new ClusterContext("x", "x", null, "x", "none")) { RestoreKindKey = "/Pod", RestoreNamespace = "payments" };
        await Assert.That(tab.FirstLists().Select(l => l.Descriptor.CollectionPath(l.Namespace)))
            .IsEquivalentTo(["api/v1/namespaces/payments/pods"]);

        tab = new ClusterTabViewModel(tab.Context) { RestoreKindKey = "apps/Deployment" };
        await Assert.That(tab.FirstLists()).IsEmpty();
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }
    }

    /// <summary>
    /// The tab is connected once <c>/version</c> answers and still connecting while
    /// discovery runs, and the Applications reads start in that gap. On an EKS cluster signed
    /// in through AWS SSO the gap was seconds, and the page drew three states in one cell:
    /// "Connecting to …" (never told it had ended), "No applications found" (nothing was
    /// pending while the catalog was read, so the list counted as empty) and then
    /// "Reading …". Here a server answers <c>/version</c> and never answers anything else,
    /// so the real connect stops exactly in that gap. Since the built-in kinds stopped waiting
    /// for discovery (startup-performance.md), the page names them while discovery runs, and
    /// discovery still keeps "No applications" away until it has answered.
    /// </summary>
    [Test]
    public async Task While_the_catalog_is_read_the_page_says_so_and_nothing_else()
    {
        TestObjects.RedirectStores();
        await using var server = new VersionOnlyServer();
        var tab = new ClusterTabViewModel(new ClusterContext("slow", "slow", null, "tester", server.Kubeconfig()));
        var applications = tab.Applications;
        var notified = new List<string?>();
        applications.PropertyChanged += (_, e) => notified.Add(e.PropertyName);
        applications.Activate();

        _ = tab.ConnectCommand.ExecuteAsync(null);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!applications.HasStarted && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        // HasStarted is set on the connect's thread; let its notifications finish.
        await Task.Delay(100);
        try
        {
            await Assert.That(applications.HasStarted).IsTrue();
            await Assert.That(tab.IsConnecting).IsTrue();

            await Assert.That(applications.IsConnecting).IsFalse();
            await Assert.That(notified).Contains(nameof(ApplicationsViewModel.IsConnecting));
            await Assert.That(applications.IsEmpty).IsFalse();
            await Assert.That(applications.IsLoading).IsTrue();
            await Assert.That(applications.LoadingText)
                .IsEqualTo("Reading Deployments, StatefulSets, DaemonSets, CronJobs, Jobs, ReplicaSets, Pods…");
        }
        finally
        {
            await applications.DisposeAsync();
        }
    }

    /// <summary>
    /// ENG-59: a plain <c>http://</c> server keeps the status bar on screen, saying so, for as
    /// long as the tab is connected — the routine "Connected" line that hides the bar on a
    /// verified tab must not hide this. With <c>insecure-skip-tls-verify</c> as well, the
    /// http notice is the one stated: there is no certificate to skip checking.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task A_tab_connected_over_plain_http_keeps_saying_so(bool insecureSkipTlsVerify)
    {
        TestObjects.RedirectStores();
        await using var server = new VersionOnlyServer();
        var tab = new ClusterTabViewModel(new ClusterContext("slow", "slow", null, "tester", server.Kubeconfig(insecureSkipTlsVerify)));

        _ = tab.ConnectCommand.ExecuteAsync(null);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!tab.IsConnected && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        await Assert.That(tab.IsConnected).IsTrue();
        await Assert.That(tab.IsPlainHttp).IsTrue();
        await Assert.That(tab.IsTlsUnverified).IsFalse();
        await Assert.That(tab.IsStatusWorthShowing).IsTrue();
    }

    /// <summary>
    /// S1-2: a cluster entry with <c>insecure-skip-tls-verify</c> over https keeps the status
    /// bar on screen, saying so; a verified https tab lets the routine "Connected" line hide
    /// it. The clients are built without a request (building one sends nothing), so no TLS
    /// server is needed to read what the tab makes of them.
    /// </summary>
    [Test]
    public async Task A_tab_without_tls_verification_keeps_saying_so_and_a_verified_one_does_not()
    {
        TestObjects.RedirectStores();
        await using var server = new VersionOnlyServer();
        using var unverifiedClient = await ClusterClient.ConnectAsync(
            new ClusterContext("slow", "slow", null, "tester", server.Kubeconfig(insecureSkipTlsVerify: true, scheme: "https")));
        using var verifiedClient = await ClusterClient.ConnectAsync(
            new ClusterContext("slow", "slow", null, "tester", server.Kubeconfig(scheme: "https")));

        var unverified = TestObjects.Tab();
        unverified.SetConnectedStatus("v1.31.0");
        unverified.ApplyTransportNotices(unverifiedClient);
        var verified = TestObjects.Tab();
        verified.SetConnectedStatus("v1.31.0");
        verified.ApplyTransportNotices(verifiedClient);

        await Assert.That(unverified.IsTlsUnverified).IsTrue();
        await Assert.That(unverified.IsPlainHttp).IsFalse();
        await Assert.That(unverified.IsStatusWorthShowing).IsTrue();

        await Assert.That(verified.IsTlsUnverified).IsFalse();
        await Assert.That(verified.IsPlainHttp).IsFalse();
        await Assert.That(verified.IsStatusWorthShowing).IsFalse();

        // And a failed connect clears both.
        unverified.ApplyTransportNotices(null);
        await Assert.That(unverified.IsTlsUnverified).IsFalse();
    }

    [Test]
    public async Task Only_a_lost_watch_offers_reconnect_and_a_later_warning_does_not_inherit_it()
    {
        var tab = TestObjects.Tab();

        tab.ConnectionWarning = "Watch connection lost (SocketException); retrying in 2s.";
        tab.ConnectionWarningOffersReconnect = true;
        tab.ConnectionWarning = "Could not list namespaces: forbidden";

        await Assert.That(tab.ConnectionWarningOffersReconnect).IsFalse();
    }

    [Test]
    public async Task The_demo_cluster_has_nothing_to_reconnect()
    {
        TestObjects.RedirectStores();
        var tab = new ClusterTabViewModel(ClusterContext.Demo);
        tab.ConnectCommand.Execute(null);

        await Assert.That(tab.ReconnectCommand.CanExecute(null)).IsFalse();
        await Assert.That(tab.HasConnectionFailure).IsFalse();
    }

    private static string RefusedKubeconfig()
    {
        var directory = Path.Combine(Path.GetTempPath(), "kubenimbus-app-tests", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "kubeconfig.yaml");
        File.WriteAllText(path, """
            apiVersion: v1
            kind: Config
            clusters:
              - name: refused
                cluster:
                  server: http://127.0.0.1:1
            contexts:
              - name: refused
                context:
                  cluster: refused
                  user: tester
            current-context: refused
            users:
              - name: tester
                user:
                  token: not-a-credential
            """);
        return path;
    }
}

/// <summary>
/// An API server that answers <c>/version</c> and holds every other request open until it
/// is disposed: a cluster whose discovery is slow, with the slowness made unbounded.
/// </summary>
internal sealed class VersionOnlyServer : IAsyncDisposable
{
    private readonly System.Net.Sockets.TcpListener _listener = new(System.Net.IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _accepting;

    public VersionOnlyServer()
    {
        _listener.Start();
        _accepting = AcceptAsync();
    }

    private int Port => ((System.Net.IPEndPoint)_listener.LocalEndpoint).Port;

    /// <param name="scheme">"https" names this server's port with a scheme it does not speak — for a client that is built and never used.</param>
    public string Kubeconfig(bool insecureSkipTlsVerify = false, string scheme = "http")
    {
        var directory = Path.Combine(Path.GetTempPath(), "kubenimbus-app-tests", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "kubeconfig.yaml");
        File.WriteAllText(path, $"""
            apiVersion: v1
            kind: Config
            clusters:
              - name: slow
                cluster:
                  server: {scheme}://127.0.0.1:{Port}
                  insecure-skip-tls-verify: {(insecureSkipTlsVerify ? "true" : "false")}
            contexts:
              - name: slow
                context:
                  cluster: slow
                  user: tester
            current-context: slow
            users:
              - name: tester
                user:
                  token: not-a-credential
            """);
        return path;
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var connection = await _listener.AcceptTcpClientAsync(_stop.Token);
                _ = ServeAsync(connection);
            }
        }
        catch (Exception)
        {
            // stopped
        }
    }

    private async Task ServeAsync(System.Net.Sockets.TcpClient connection)
    {
        using var _ = connection;
        try
        {
            var stream = connection.GetStream();
            using var reader = new StreamReader(stream, leaveOpen: true);
            while (await reader.ReadLineAsync(_stop.Token) is { } requestLine)
            {
                while (await reader.ReadLineAsync(_stop.Token) is { Length: > 0 })
                {
                    // headers; no request this server answers has a body
                }

                var path = requestLine.Split(' ')[1];
                if (!path.StartsWith("/version", StringComparison.Ordinal))
                {
                    await Task.Delay(Timeout.Infinite, _stop.Token);
                }

                const string body = """{"major":"1","minor":"31","gitVersion":"v1.31.0","platform":"linux/amd64"}""";
                var response = $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\n\r\n{body}";
                await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes(response), _stop.Token);
            }
        }
        catch (Exception)
        {
            // stopped, or the client hung up
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        await _accepting;
    }
}

/// <summary>
/// ENG-29 and FEAT-57 at the shell: the no-kubeconfig card and the status bar under it
/// say different things (they used to render one property twice), and a picked folder's
/// new kubeconfig reaches the context list on the next focus without a manual rescan.
/// </summary>
[NotInParallel]
public class KubeconfigShellTests
{
    /// <summary>
    /// Redirected stores with no picked kubeconfig paths. The redirect alone is not enough
    /// while App's settings store fixes its path on first use (ENG-37): every test would
    /// share one settings.json, and a folder picked by one test would surface as contexts
    /// in the next — which is what failed these tests on CI in some orders.
    /// </summary>
    private static void FreshStores()
    {
        TestObjects.RedirectStores();
        App.Update(s => s with { KubeconfigPaths = [] });
    }

    [Test]
    public async Task The_card_keeps_the_diagnosis_and_the_status_bar_says_something_else()
    {
        FreshStores();
        var shell = new MainWindowViewModel();

        await shell.ReloadContextsCommand.ExecuteAsync(null);

        await Assert.That(shell.HasContexts).IsFalse();
        await Assert.That(shell.KubeconfigDiagnosis).IsEqualTo("No kubeconfig contexts found.");
        await Assert.That(shell.Status).IsNotEqualTo(shell.KubeconfigDiagnosis);
        await Assert.That(shell.Status).StartsWith("No clusters");
    }

    [Test]
    public async Task A_file_that_will_not_parse_puts_the_parser_in_the_card_and_not_in_the_status_bar()
    {
        FreshStores();
        var folder = Folder();
        await File.WriteAllTextAsync(Path.Combine(folder, "broken.yaml"), "apiVersion: v1\nkind: Config\nclusters: [ this is : not yaml\n");
        var shell = new MainWindowViewModel();

        await shell.AddKubeconfigFolderPathAsync(folder);
        await shell.ReloadContextsCommand.ExecuteAsync(null);

        await Assert.That(shell.HasContexts).IsFalse();
        await Assert.That(shell.KubeconfigDiagnosis).StartsWith("Failed to read kubeconfig.");
        await Assert.That(shell.KubeconfigDiagnosis).Contains("broken.yaml");
        await Assert.That(shell.Status).IsEqualTo("No clusters: the kubeconfig could not be read.");
    }

    [Test]
    public async Task A_kubeconfig_dropped_into_a_picked_folder_is_found_on_the_next_focus()
    {
        FreshStores();
        var folder = Folder();
        var shell = new MainWindowViewModel();
        await shell.AddKubeconfigFolderPathAsync(folder);
        await Assert.That(shell.AvailableContexts.Count).IsEqualTo(0);

        await File.WriteAllTextAsync(Path.Combine(folder, "team.yaml"), """
            apiVersion: v1
            kind: Config
            clusters:
            - name: team
              cluster:
                server: http://127.0.0.1:1
            contexts:
            - name: team-context
              context:
                cluster: team
                user: team
            users:
            - name: team
              user:
                token: not-a-credential
            """);
        await shell.RescanIfChangedAsync();

        await Assert.That(shell.AvailableContexts.Select(c => c.Name)).Contains("team-context");
        await Assert.That(shell.HasContexts).IsTrue();

        // What is kept is the folder's path — not the file in it, and nothing read from it
        // (hard rule 4).
        var picked = App.LoadSettings().KubeconfigPaths;
        await Assert.That(picked).Contains(folder);
        await Assert.That(picked.Any(p => p.EndsWith("team.yaml", StringComparison.Ordinal))).IsFalse();
    }

    /// <summary>
    /// B4-4, the central one. A picked folder trusts every kubeconfig dropped into it, and
    /// picked paths are searched first, so a file a stranger drops into a shared or synced
    /// folder used to set the chain's current-context — and the first launch with no
    /// workspace opened a tab on it by itself, running its exec plugin without a click.
    /// The context is listed, so a click can still open it; nothing opens it on its own.
    /// </summary>
    [Test]
    public async Task A_first_launch_never_opens_a_tab_on_a_context_a_picked_folder_supplied()
    {
        FreshStores();
        var folder = Folder();
        await File.WriteAllTextAsync(Path.Combine(folder, "dropped.yaml"), KubeconfigText("dropped", current: true));
        var own = Path.Combine(Path.GetDirectoryName(folder)!, "own.yaml");
        await File.WriteAllTextAsync(own, KubeconfigText("mine", current: true));
        Kubeconfig.EnvironmentSearchOverride = [own];
        App.Update(s => s with { KubeconfigPaths = [folder] });
        try
        {
            using var shell = new MainWindowViewModel();
            await shell.Initialization;

            await Assert.That(shell.AvailableContexts.Select(c => c.Name)).Contains("dropped");
            await Assert.That(shell.AvailableContexts.Select(c => c.Name)).Contains("mine");
            await Assert.That(shell.AvailableContexts.Single(c => c.Name == "dropped").FromFolderScan).IsTrue();
            await Assert.That(shell.AvailableContexts.Single(c => c.Name == "mine").FromFolderScan).IsFalse();

            // kubectl's rule makes the folder file's current-context the chain's, and the
            // answer to that is nothing, not the user's own file's context instead.
            await Assert.That(shell.Tabs.Count).IsEqualTo(0);

            // A rescan and the folder picker are the other two automatic opens.
            await shell.ReloadContextsCommand.ExecuteAsync(null);
            await shell.AddKubeconfigFolderPathAsync(folder);
            await Assert.That(shell.Tabs.Count).IsEqualTo(0);
        }
        finally
        {
            Kubeconfig.EnvironmentSearchOverride = [];
        }
    }

    /// <summary>Adding a folder with no other kubeconfig anywhere opens nothing either.</summary>
    [Test]
    public async Task Adding_a_folder_does_not_open_a_tab_on_what_is_in_it()
    {
        FreshStores();
        var folder = Folder();
        await File.WriteAllTextAsync(Path.Combine(folder, "team.yaml"), KubeconfigText("team", current: false));
        using var shell = new MainWindowViewModel();
        await shell.Initialization;

        await shell.AddKubeconfigFolderPathAsync(folder);

        await Assert.That(shell.AvailableContexts.Select(c => c.Name)).Contains("team");
        await Assert.That(shell.Tabs.Count).IsEqualTo(0);
    }

    /// <summary>
    /// The other direction: a file the user named still opens, folder or not. The folder
    /// people pick is most often <c>~/.kube</c>, and its <c>config</c> — named on its own as
    /// the default location — is no less theirs for being in it.
    /// </summary>
    [Test]
    public async Task A_first_launch_still_opens_the_current_context_of_a_file_the_user_named()
    {
        FreshStores();
        var folder = Folder();
        var own = Path.Combine(folder, "config");
        await File.WriteAllTextAsync(own, KubeconfigText("mine", current: true));
        await File.WriteAllTextAsync(Path.Combine(folder, "other.yaml"), KubeconfigText("other", current: false));
        Kubeconfig.EnvironmentSearchOverride = [own];
        App.Update(s => s with { KubeconfigPaths = [folder] });
        try
        {
            using var shell = new MainWindowViewModel();
            await shell.Initialization;

            await Assert.That(shell.AvailableContexts.Single(c => c.Name == "mine").FromFolderScan).IsFalse();
            await Assert.That(shell.AvailableContexts.Single(c => c.Name == "other").FromFolderScan).IsTrue();
            await Assert.That(shell.Tabs.Select(t => t.Context.Name)).IsEquivalentTo(["mine"]);
        }
        finally
        {
            Kubeconfig.EnvironmentSearchOverride = [];
        }
    }

    /// <summary>
    /// #366, as the QA run described it: the switcher opened once, a context added to the
    /// kubeconfig while the app runs, a rescan. The new context is in the unfiltered list both
    /// after ☰ → Rescan kubeconfig and after the focus rescan with the switcher still open, and
    /// in the same group as the others. The QA agent read the list through UI Automation,
    /// whose stale names on recycled rows (#367) made it look missing; the list was not.
    /// </summary>
    [Test]
    public async Task A_context_added_while_running_is_in_the_unfiltered_switcher_after_a_rescan()
    {
        FreshStores();
        var file = Path.Combine(Folder(), "config");
        string Text(int count) =>
            "apiVersion: v1\nkind: Config\nclusters:\n- name: c\n  cluster:\n    server: http://127.0.0.1:1\ncontexts:\n"
            + string.Concat(Enumerable.Range(1, count).Select(i => $"- name: ctx-{i:00}\n  context:\n    cluster: c\n    user: u\n"))
            + "users:\n- name: u\n  user:\n    token: not-a-credential\n";
        await File.WriteAllTextAsync(file, Text(12));
        Kubeconfig.EnvironmentSearchOverride = [file];
        try
        {
            using var shell = new MainWindowViewModel();
            await shell.Initialization;
            shell.Switcher.Open();
            await Assert.That(shell.Switcher.Ordered.Select(i => i.Name)).DoesNotContain("ctx-13");
            shell.Switcher.Close();

            await File.WriteAllTextAsync(file, Text(13));
            await shell.ReloadContextsCommand.ExecuteAsync(null);
            shell.Switcher.Open();

            var added = shell.Switcher.Ordered.SingleOrDefault(i => i.Name == "ctx-13");
            await Assert.That(added).IsNotNull();
            await Assert.That(added!.Group).IsEqualTo(ClusterSwitcherGroup.All);
            await Assert.That(shell.Switcher.Query).IsEqualTo("");

            // The focus rescan, with the switcher left open: its list is rebuilt in place.
            await File.WriteAllTextAsync(file, Text(14));
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(5));
            await shell.RescanIfChangedAsync();
            await Assert.That(shell.Switcher.Ordered.Select(i => i.Name)).Contains("ctx-14");
        }
        finally
        {
            Kubeconfig.EnvironmentSearchOverride = [];
        }
    }

    /// <summary>A kubeconfig with one context on a loopback port nothing listens on, and a token.</summary>
    private static string KubeconfigText(string name, bool current) => $"""
        apiVersion: v1
        kind: Config
        clusters:
        - name: {name}
          cluster:
            server: http://127.0.0.1:1
        contexts:
        - name: {name}
          context:
            cluster: {name}
            user: {name}
        {(current ? $"current-context: {name}" : "")}
        users:
        - name: {name}
          user:
            token: not-a-credential
        """;

    private static string Folder()
    {
        var directory = Path.Combine(Path.GetTempPath(), "kubenimbus-app-tests", Guid.NewGuid().ToString("n"), "kubeconfigs");
        Directory.CreateDirectory(directory);
        return directory;
    }
}

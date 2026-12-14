using System.Net;
using System.Net.Sockets;

namespace KubeNimbus.Core;

/// <summary>
/// The TCP connection to the API server, opened while the credential plugin runs and handed to
/// the first request that needs one.
/// </summary>
/// <remarks>
/// <para>
/// <c>aws eks get-token</c> takes a second or more, and nothing can be sent before it ends. The
/// name lookup and the TCP handshake need no credential, so they happen meanwhile: one round
/// trip and a DNS answer that the connect no longer waits for. TLS is left to the handler,
/// which owns the certificate check and the HTTP/2 negotiation, and nothing is written to the
/// socket here, so the server sees a connection a little earlier and no request it has to refuse.
/// </para>
/// <para>
/// <b>Only for a direct connection.</b> With a proxy (the cluster's <c>proxy-url</c>, or the
/// environment's) the first hop is not the server, so there is nothing to open early.
/// </para>
/// <para>
/// <b>Only while it is fresh.</b> A sign-in that opens a browser can take minutes, and a server
/// closes a connection that says nothing (an API server gives a TLS handshake 32 seconds). A
/// connection nobody took within its lifetime is closed, which is also what becomes of one
/// whose connect failed on something else. Then, and when the early attempt failed for any
/// reason, the handler connects as it would have, and that attempt's error is the one reported.
/// </para>
/// </remarks>
internal sealed class EarlyConnection
{
    internal static readonly TimeSpan DefaultLifetime = TimeSpan.FromSeconds(20);

    private readonly DnsEndPoint _server;
    private Task<Socket?>? _attempt;

    private EarlyConnection(Uri server, TimeSpan lifetime)
    {
        _server = new DnsEndPoint(server.IdnHost, server.Port);

        // On the pool, the proxy lookup included: on Windows it can mean a search for a proxy script.
        var attempt = Task.Run<Socket?>(async () =>
            IsProxied(server) ? null : await ConnectAsync(_server, CancellationToken.None).ConfigureAwait(false));
        _attempt = attempt;
        _ = ExpireAsync(attempt, lifetime);
    }

    /// <summary>Starts connecting to <paramref name="server"/>; null when it is not an address requests could go to.</summary>
    internal static EarlyConnection? Start(string? server, TimeSpan? lifetime = null) =>
        Uri.TryCreate(server, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http"
            ? new EarlyConnection(uri, lifetime ?? DefaultLifetime)
            : null;

    /// <summary>Makes <paramref name="handler"/> take this connection for its first one to the same address.</summary>
    internal void Attach(SocketsHttpHandler handler) =>
        handler.ConnectCallback = async (context, ct) =>
            new NetworkStream(
                await TakeAsync(context.DnsEndPoint, ct).ConfigureAwait(false)
                ?? await ConnectAsync(context.DnsEndPoint, ct).ConfigureAwait(false),
                ownsSocket: true);

    private static bool IsProxied(Uri server) =>
        !HttpClient.DefaultProxy.IsBypassed(server)
        && HttpClient.DefaultProxy.GetProxy(server) is { } proxy
        && proxy != server;

    /// <summary>The early connection, once, if it is to <paramref name="endpoint"/> and still open; else null.</summary>
    private async Task<Socket?> TakeAsync(DnsEndPoint endpoint, CancellationToken ct)
    {
        if (!string.Equals(endpoint.Host, _server.Host, StringComparison.OrdinalIgnoreCase)
            || endpoint.Port != _server.Port
            || Interlocked.Exchange(ref _attempt, null) is not { } attempt)
        {
            return null;
        }

        try
        {
            // Readable before anything was sent means the server closed it.
            if (await attempt.WaitAsync(ct).ConfigureAwait(false) is { } socket)
            {
                if (!socket.Poll(0, SelectMode.SelectRead))
                {
                    return socket;
                }

                socket.Dispose();
            }
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // The caller connects again, and that failure is the one to report.
        }
        catch
        {
            Close(attempt);
            throw;
        }

        return null;
    }

    private async Task ExpireAsync(Task<Socket?> attempt, TimeSpan lifetime)
    {
        await Task.Delay(lifetime).ConfigureAwait(false);
        if (Interlocked.CompareExchange(ref _attempt, null, attempt) == attempt)
        {
            Close(attempt);
        }
    }

    private static void Close(Task<Socket?> attempt) =>
        _ = attempt.ContinueWith(
            static t =>
            {
                if (t.IsCompletedSuccessfully)
                {
                    t.Result?.Dispose();
                }
                else
                {
                    _ = t.Exception;
                }
            },
            TaskScheduler.Default);

    /// <summary>What <see cref="SocketsHttpHandler"/> does without a callback.</summary>
    private static async Task<Socket> ConnectAsync(DnsEndPoint endpoint, CancellationToken ct)
    {
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(endpoint, ct).ConfigureAwait(false);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}

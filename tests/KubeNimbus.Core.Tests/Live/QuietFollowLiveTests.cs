namespace KubeNimbus.Core.Tests.Live;

/// <summary>
/// #368: does anything between the client and a real API server end a follow that is left
/// open? The QA VM saw multi-pod chips read "The connection closed, not the container" within
/// a minute with Follow on. The 2026-10 probe kept five follows open for 180 s over HTTP/1.1;
/// since 1.1 every request asks for HTTP/2 (startup-performance.md), so the follows of one
/// client now share one connection, and this asks the question again over it: a quiet container
/// and a chatty one, two follows each, all through one <see cref="ClusterClient"/>, held for
/// 150 s. None may end.
///
/// <para>
/// Explicit, so the ordinary live run does not pay two and a half minutes for it; run it with
/// <c>--treenode-filter "/*/*/QuietFollowLiveTests/*"</c>.
/// </para>
/// </summary>
public class QuietFollowLiveTests
{
    private static readonly TimeSpan Hold = TimeSpan.FromSeconds(150);

    [Test]
    [Explicit]
    [Timeout(300_000)]
    public async Task Follows_left_open_over_one_client_are_not_ended_by_the_server(CancellationToken ct)
    {
        using var client = await LiveCluster.ConnectAsync(ct);
        var quiet = LiveCluster.Named("quiet");
        var chatty = LiveCluster.Named("chatty");
        await LiveCluster.ApplyAsync(client, LiveCluster.Deployments, quiet,
            LiveCluster.DeploymentYaml(quiet, 1, "echo started; trap 'exit 0' TERM; while true; do sleep 3600 & wait $!; done"), ct);
        await LiveCluster.ApplyAsync(client, LiveCluster.Deployments, chatty,
            LiveCluster.DeploymentYaml(chatty, 1, LiveCluster.Loop("echo tick", "3")), ct);
        await LiveCluster.WaitForReadyPodsAsync(client, quiet, 1, ct);
        await LiveCluster.WaitForReadyPodsAsync(client, chatty, 1, ct);
        var quietPod = (await LiveCluster.PodsOfAsync(client, quiet, ct)).Single().Name;
        var chattyPod = (await LiveCluster.PodsOfAsync(client, chatty, ct)).Single().Name;

        using var hold = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var follows = new[] { quietPod, quietPod, chattyPod, chattyPod }
            .Select(pod => FollowAsync(client, pod, hold.Token))
            .ToArray();

        await Task.Delay(Hold, ct);
        var endedEarly = follows.Where(f => f.IsCompleted).ToList();
        await hold.CancelAsync();
        var results = await Task.WhenAll(follows);

        // Every follow was still open when the hold ended, and each one read its pod's lines.
        await Assert.That(endedEarly.Count).IsEqualTo(0);
        await Assert.That(results.All(r => r.CancelledByUs)).IsTrue();
        await Assert.That(results.All(r => r.Lines > 0)).IsTrue();
    }

    private static async Task<(bool CancelledByUs, int Lines)> FollowAsync(ClusterClient client, string pod, CancellationToken token)
    {
        var lines = 0;
        try
        {
            await foreach (var _ in client.StreamPodLogsAsync(LiveCluster.Namespace, pod, follow: true, cancellationToken: token))
            {
                lines++;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return (true, lines);
        }

        return (false, lines);
    }
}

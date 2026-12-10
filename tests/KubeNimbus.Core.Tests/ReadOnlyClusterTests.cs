using KubeNimbus.Core;

namespace KubeNimbus.Core.Tests;

/// <summary>
/// #464: a read-only context's <see cref="ClusterClient"/> refuses every write path with
/// <see cref="ReadOnlyClusterException"/> before anything is sent, and still reads. Over real
/// HTTP against a stand-in API server, so "nothing was sent" is observed, not argued: the
/// server records every request, and no write verb may reach it.
/// </summary>
public class ReadOnlyClusterTests
{
    private static readonly ResourceDescriptor Deployments =
        new("apps", "v1", "Deployment", "deployments", "deployment", Namespaced: true, ShortNames: [], Categories: []);

    private static readonly ResourceDescriptor CronJobs =
        new("batch", "v1", "CronJob", "cronjobs", "cronjob", Namespaced: true, ShortNames: [], Categories: []);

    private static readonly ResourceDescriptor Jobs =
        new("batch", "v1", "Job", "jobs", "job", Namespaced: true, ShortNames: [], Categories: []);

    private static readonly ResourceDescriptor Nodes =
        new("", "v1", "Node", "nodes", "node", Namespaced: false, ShortNames: [], Categories: []);

    private static readonly ResourceDescriptor Applications =
        new("argoproj.io", "v1alpha1", "Application", "applications", "application", Namespaced: true, ShortNames: [], Categories: []);

    private const string DeploymentYaml = """
        apiVersion: apps/v1
        kind: Deployment
        metadata:
          name: web
          namespace: shop
        """;

    private const string CronJobBody = """
        {"apiVersion":"batch/v1","kind":"CronJob","metadata":{"name":"nightly","namespace":"shop","uid":"u1"},
         "spec":{"schedule":"0 0 * * *","jobTemplate":{"spec":{"template":{"spec":{"containers":[{"name":"c","image":"busybox"}]}}}}}}
        """;

    private const string ReviewBody = """
        {"kind":"SelfSubjectReview","apiVersion":"authentication.k8s.io/v1","status":{"userInfo":{"username":"jane"}}}
        """;

    /// <summary>Answers every request as a server would that allows it, so a refusal can only come from the client.</summary>
    private static ScriptedApiServer PermissiveServer() => new(request => request.Target switch
    {
        var t when t.Contains("selfsubjectreviews", StringComparison.Ordinal) => new ScriptedResponse(201, ReviewBody),
        var t when t.Contains("cronjobs/nightly", StringComparison.Ordinal) => new ScriptedResponse(200, CronJobBody),
        var t when t.StartsWith("/version", StringComparison.Ordinal) => new ScriptedResponse(200, ScriptedApiServer.VersionBody),
        var t when t.Contains("/scale", StringComparison.Ordinal) =>
            new ScriptedResponse(200, """{"kind":"Scale","spec":{"replicas":2},"status":{"replicas":2}}"""),
        _ => new ScriptedResponse(200, """{"kind":"Deployment","apiVersion":"apps/v1","metadata":{"name":"web","namespace":"shop"}}"""),
    });

    private static async Task<ClusterClient> ConnectAsync(ScriptedApiServer server, bool readOnly)
    {
        var client = await ClusterClient.ConnectAsync(ApiServerTlsTests.Context(ApiServerTlsTests.Kubeconfig(server.Url, null)));
        client.IsReadOnly = readOnly;
        return client;
    }

    private static string[] Writes(ScriptedApiServer server) =>
        [.. server.Requests
            .Where(r => r.Method is not ("GET" or "HEAD") && !r.Target.Contains("reviews", StringComparison.Ordinal))
            .Select(r => $"{r.Method} {r.Target}")];

    /// <summary>Every write path the app has, by the method that sends it.</summary>
    private static readonly (string Name, Func<ClusterClient, Task> Send)[] WritePaths =
    [
        ("delete", c => c.DeleteResourceAsync(Deployments, "shop", "web")),
        ("scale", c => c.ScaleAsync(Deployments, "shop", "web", 0)),
        ("rollout restart", c => c.RestartWorkloadAsync(Deployments, "shop", "web")),
        ("apply", c => c.ApplyYamlAsync(Deployments, "shop", "web", DeploymentYaml, "kubenimbus")),
        ("apply preview (dry run)", c => c.PreviewApplyAsync(Deployments, "shop", "web", DeploymentYaml, "kubenimbus")),
        ("cordon", c => c.SetNodeSchedulableAsync(Nodes, "node-1", schedulable: false)),
        ("uncordon", c => c.SetNodeSchedulableAsync(Nodes, "node-1", schedulable: true)),
        ("evict", c => c.EvictPodAsync(ResourceDescriptor.Pods, "shop", "web-1")),
        ("drain", async c =>
        {
            await foreach (var _ in c.DrainNodeAsync(Nodes, ResourceDescriptor.Pods, "node-1", new DrainOptions()))
            {
            }
        }),
        ("suspend cronjob", c => c.SetCronJobSuspendedAsync(CronJobs, "shop", "nightly", suspended: true)),
        ("run cronjob now", c => c.CreateJobFromCronJobAsync(CronJobs, Jobs, "shop", "nightly")),
        ("argo sync", c => c.SyncArgoApplicationAsync(Applications, "argocd", "checkout")),
        ("argo refresh", c => c.RefreshArgoApplicationAsync(Applications, "argocd", "checkout")),
        ("argo terminate", c => c.TerminateArgoOperationAsync(Applications, "argocd", "checkout")),
        ("debug container", c => c.AddDebugContainerAsync("shop", "web-1", "app", "busybox")),
        ("exec", c => c.ExecAsync("shop", "web-1", "app", ["sh"])),
    ];

    public static IEnumerable<string> WritePathNames() => WritePaths.Select(p => p.Name);

    [Test]
    [MethodDataSource(nameof(WritePathNames))]
    public async Task A_read_only_client_refuses_the_write_and_sends_nothing(string name)
    {
        using var server = PermissiveServer();
        using var client = await ConnectAsync(server, readOnly: true);
        var send = WritePaths.Single(p => p.Name == name).Send;

        var refusal = await Assert.ThrowsAsync<ReadOnlyClusterException>(() => send(client));

        await Assert.That(refusal!.ContextName).IsEqualTo("tls");
        await Assert.That(refusal.Message).Contains("read-only");
        await Assert.That(Writes(server)).IsEmpty();
    }

    [Test]
    public async Task A_writable_client_sends_the_same_write()
    {
        // The other half of the test above: without the switch the very same call reaches the
        // server, so the refusal is the switch's doing and not a stand-in that cannot answer.
        using var server = PermissiveServer();
        using var client = await ConnectAsync(server, readOnly: false);

        await client.DeleteResourceAsync(Deployments, "shop", "web");

        await Assert.That(Writes(server)).IsEquivalentTo(["DELETE /apis/apps/v1/namespaces/shop/deployments/web"]);
    }

    [Test]
    public async Task A_read_only_client_still_reads()
    {
        using var server = PermissiveServer();
        using var client = await ConnectAsync(server, readOnly: true);

        var scale = await client.GetScaleAsync(Deployments, "shop", "web");
        var read = await client.ReadResourceAsync(Deployments, "shop", "web");

        await Assert.That(scale.Replicas).IsEqualTo(2);
        await Assert.That(read).IsNotNull();
    }

    [Test]
    public async Task The_switch_can_be_turned_off_on_a_live_client()
    {
        using var server = PermissiveServer();
        using var client = await ConnectAsync(server, readOnly: true);
        await Assert.ThrowsAsync<ReadOnlyClusterException>(() => client.DeleteResourceAsync(Deployments, "shop", "web"));

        client.IsReadOnly = false;
        await client.DeleteResourceAsync(Deployments, "shop", "web");

        await Assert.That(Writes(server)).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments("GET", "api/v1/pods", true)]
    [Arguments("HEAD", "api/v1/pods", true)]
    [Arguments("POST", "apis/authentication.k8s.io/v1/selfsubjectreviews", true)]
    [Arguments("POST", "apis/authentication.k8s.io/v1beta1/selfsubjectreviews", true)]
    [Arguments("POST", "apis/authorization.k8s.io/v1/selfsubjectrulesreviews", true)]
    [Arguments("POST", "apis/authorization.k8s.io/v1/subjectaccessreviews", true)]
    [Arguments("POST", "/apis/authorization.k8s.io/v1/selfsubjectaccessreviews?x=1", true)]
    [Arguments("POST", "apis/example.com/v1/namespaces/a/subjectaccessreviews", false)]
    [Arguments("POST", "api/v1/namespaces/a/pods/b/eviction", false)]
    [Arguments("PATCH", "apis/apps/v1/namespaces/a/deployments/b?dryRun=All", false)]
    [Arguments("PUT", "api/v1/namespaces/a/configmaps/b", false)]
    [Arguments("DELETE", "api/v1/namespaces/a/pods/b", false)]
    [Arguments("OPTIONS", "api/v1/pods", false)]
    public async Task Only_reads_and_review_questions_count_as_reads(string method, string path, bool expected)
    {
        await Assert.That(ClusterClient.IsReadRequest(new HttpMethod(method), path)).IsEqualTo(expected);
    }
}

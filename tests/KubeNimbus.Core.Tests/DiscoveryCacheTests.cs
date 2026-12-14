using System.Text.Json;
namespace KubeNimbus.Core.Tests;

public class DiscoveryCacheTests
{
    [Test]
    public async Task Cache_round_trips_capabilities_and_rejects_changed_version_server_expiry_and_corruption()
    {
        var directory = Directory.CreateTempSubdirectory("discovery-cache-test").FullName;
        try
        {
            var cache = new DiscoveryCache(directory);
            var pods = ResourceDescriptor.Pods with { Subresources = ["log", "exec"], Verbs = ["list", "watch"] };
            await cache.WriteAsync("server-a", "v1.31", [pods], default);
            var loaded = (await cache.ReadAsync("server-a", default))!;
            await Assert.That(loaded.Resources.Single().HasSubresource("exec")).IsTrue();
            await Assert.That(loaded.Resources.Single().AllowsVerb("delete")).IsFalse();
            await Assert.That(loaded.HasETags).IsFalse();
            await Assert.That(loaded.IsCurrentFor("v1.31")).IsTrue();
            await Assert.That(loaded.IsCurrentFor("v1.32")).IsFalse();
            await Assert.That(loaded.IsCurrentFor(null)).IsFalse();
            await Assert.That(await cache.ReadAsync("server-b", default)).IsNull();
            var path = Directory.GetFiles(directory).Single();
            var old = new DiscoveryCacheEntry(1, "v1.31", DateTimeOffset.UtcNow - DiscoveryCache.Lifetime - TimeSpan.FromMinutes(1), [pods]);
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(old, DiscoveryCacheJson.Default.DiscoveryCacheEntry));
            await Assert.That((await cache.ReadAsync("server-a", default))!.IsCurrentFor("v1.31")).IsFalse();
            await File.WriteAllTextAsync(path, "broken json");
            await Assert.That(await cache.ReadAsync("server-a", default)).IsNull();
        }
        finally { Directory.Delete(directory, true); }
    }

    [Test]
    public async Task A_stored_catalog_with_etags_is_confirmed_with_the_server_whatever_its_age()
    {
        var served = "apps";
        using var server = new ScriptedApiServer(request =>
        {
            if (request.Target == "/version") return new ScriptedResponse(200, ScriptedApiServer.VersionBody);
            var core = request.Target == "/api";
            var etag = core ? "\"core\"" : $"\"{served}\"";
            if (request.Headers.GetValueOrDefault("If-None-Match") == etag) return new ScriptedResponse(304, "");
            return new ScriptedResponse(200, Aggregated(core ? "" : served), Headers: [$"ETag: {etag}"]);
        });
        using var directory = new Live.TempDirectory("kubenimbus-etag");

        async Task<IReadOnlyList<ResourceDescriptor>> LaunchAsync()
        {
            using var client = await server.ConnectAsync(directory.Path);
            client.DiscoveryCacheDirectory = directory.Path;

            // Beside /version, not after it: nothing here waits for the server's version.
            return await client.GetResourceCatalogAsync();
        }

        int Conditional() => server.Requests.Count(r => r.Headers.ContainsKey("If-None-Match"));

        await Assert.That((await LaunchAsync()).Select(r => r.Group)).IsEquivalentTo(["", "apps"]);
        await Assert.That(Conditional()).IsEqualTo(0);

        // A week later, nothing changed: two empty answers.
        var path = Directory.GetFiles(directory.Path, "*.json").Single();
        var entry = JsonSerializer.Deserialize(await File.ReadAllTextAsync(path), DiscoveryCacheJson.Default.DiscoveryCacheEntry)!;
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(
            entry with { WrittenAt = DateTimeOffset.UtcNow - TimeSpan.FromDays(7) }, DiscoveryCacheJson.Default.DiscoveryCacheEntry));
        await Assert.That((await LaunchAsync()).Select(r => r.Group)).IsEquivalentTo(["", "apps"]);
        await Assert.That(Conditional()).IsEqualTo(2);

        // A CRD's group replaced the old one: the half that changed is read, the other kept.
        served = "argoproj.io";
        await Assert.That((await LaunchAsync()).Select(r => r.Group)).IsEquivalentTo(["", "argoproj.io"]);
        await Assert.That((await LaunchAsync()).Select(r => r.Group)).IsEquivalentTo(["", "argoproj.io"]);
    }

    private static string Aggregated(string group) => $$"""
        {"kind":"APIGroupDiscoveryList","items":[{"metadata":{"name":"{{group}}"},"versions":[{"version":"v1","freshness":"Current",
        "resources":[{"resource":"things","responseKind":{"kind":"Thing"},"scope":"Namespaced","verbs":["list","watch"]}]}]}]}
        """;

    [Test]
    public async Task Stale_aggregated_discovery_requests_legacy_fallback()
    {
        using var doc = JsonDocument.Parse("""
            {"kind":"APIGroupDiscoveryList","items":[{"metadata":{"name":"apps"},
            "versions":[{"version":"v1","freshness":"Stale","resources":[]}]}]}
            """);
        await Assert.That(ClusterClient.ParseAggregatedDiscovery(doc.RootElement)).IsNull();
    }
}

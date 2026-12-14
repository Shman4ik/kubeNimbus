using System.Text.Json;

namespace KubeNimbus.Core;

/// <summary>
/// Discovery API: walks <c>/api</c> (core) and <c>/apis</c> (grouped) to build
/// the catalog of browsable resource kinds — CRDs show up here automatically,
/// nothing is hardcoded. Parsed with raw <see cref="JsonDocument"/>, same as
/// the watch/log paths in ClusterClient.cs, since the discovery response shape
/// isn't worth a source-generated model for.
/// </summary>
public sealed partial class ClusterClient
{
    /// <summary>
    /// All resource kinds the server exposes (core + every API group's preferred
    /// version), skipping subresources (e.g. "pods/status") and non-listable
    /// entries. Order is not guaranteed — callers group/sort for the sidebar.
    /// </summary>
    public async Task<IReadOnlyList<ResourceDescriptor>> DiscoverResourcesAsync(CancellationToken cancellationToken = default) =>
        (await DiscoverAsync(held: null, cancellationToken).ConfigureAwait(false)).Resources;

    /// <summary>What a discovery found, and the ETags to ask with next time (null when the answer was not aggregated).</summary>
    private readonly record struct Discovered(
        IReadOnlyList<ResourceDescriptor> Resources, bool Unchanged = false, string? CoreETag = null, string? GroupsETag = null);

    /// <summary>
    /// Discovery, telling the server what <paramref name="held"/> already has. Each half the
    /// server answers with 304 is taken from there; aggregated discovery is the only kind that
    /// carries an ETag, so a server without it never answers one.
    /// </summary>
    private async Task<Discovered> DiscoverAsync(DiscoveryCacheEntry? held, CancellationToken cancellationToken)
    {
        _discoveryComplete = true;
        var answers = await Task.WhenAll(FetchDiscoveryAsync("api", held?.CoreETag, cancellationToken),
            FetchDiscoveryAsync("apis", held?.GroupsETag, cancellationToken)).ConfigureAwait(false);
        using var core = answers[0].Document;
        using var grouped = answers[1].Document;
        if (held is not null && answers[0].NotModified && answers[1].NotModified)
            return new Discovered(held.Resources, Unchanged: true);

        IReadOnlyList<ResourceDescriptor>? coreAggregated = held is not null && answers[0].NotModified
            ? [.. held.Resources.Where(r => r.Group.Length == 0)]
            : ParseAggregatedDiscovery(core?.RootElement);
        IReadOnlyList<ResourceDescriptor>? groupedAggregated = held is not null && answers[1].NotModified
            ? [.. held.Resources.Where(r => r.Group.Length > 0)]
            : ParseAggregatedDiscovery(grouped?.RootElement);
        if (coreAggregated is not null && groupedAggregated is not null)
        {
            var (coreETag, groupsETag) = (answers[0].ETag, answers[1].ETag);
            return coreETag is null || groupsETag is null
                ? new Discovered([.. coreAggregated, .. groupedAggregated])
                : new Discovered([.. coreAggregated, .. groupedAggregated], CoreETag: coreETag, GroupsETag: groupsETag);
        }

        var coreTask = coreAggregated is not null
            ? Task.FromResult(coreAggregated)
            : FetchResourceListAsync("api/v1", "", false, cancellationToken);
        List<(string Group, string Version)> groupVersions = [];
        // Reuse the legacy response when negotiation fell back to APIGroupList. The core read
        // is already in flight: when this one throws, the method leaves without awaiting it,
        // so it is observed here, or its own failure would surface as an unobserved task
        // exception at the next garbage collection (#446).
        JsonDocument? legacyGroupsDocument;
        try
        {
            legacyGroupsDocument = groupedAggregated is null
                && (grouped is null || IsAggregated(grouped.RootElement))
                ? await GetJsonDocumentAsync("apis", cancellationToken).ConfigureAwait(false) : null;
        }
        catch
        {
            ObserveFault(coreTask);
            throw;
        }

        using var legacyGroups = legacyGroupsDocument;
        var groupRoot = legacyGroups?.RootElement ?? grouped?.RootElement;
        if (groupedAggregated is null && groupRoot is { } root
            && root.TryGetProperty("groups", out var groups) && groups.ValueKind == JsonValueKind.Array)
            foreach (var group in groups.EnumerateArray())
            {
                var groupName = group.TryGetProperty("name", out var n) ? n.GetString() : null;
                var version = PreferredVersion(group);
                // Both go into a path unescaped, so a value that could not be part of one is
                // not requested at all (see ResourceDescriptor.IsSafeDiscoveryValue).
                if (ResourceDescriptor.IsSafeDiscoveryValue(groupName) && ResourceDescriptor.IsSafeDiscoveryValue(version))
                    groupVersions.Add((groupName!, version!));
            }

        // One request per API group, issued concurrently. These used to go out one after
        // another, which made connect time scale with round-trip time × group count: a
        // cluster running cert-manager, Istio and Argo serves 50+ groups, so at 100 ms
        // to a distant API server the sidebar — and the first pod list, which waits on
        // it — took five seconds that were nothing but queueing. The bound keeps a
        // 100-group cluster from opening 100 connections at once; kubectl's own
        // discovery client fans out the same way.
        using var gate = new SemaphoreSlim(MaxConcurrentDiscoveryRequests);
        var groupTasks = groupVersions.Select(async gv =>
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await FetchResourceListAsync(
                    $"apis/{gv.Group}/{gv.Version}", gv.Group, tolerateFailure: true, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                gate.Release();
            }
        }).ToArray();

        List<ResourceDescriptor> result;
        try
        {
            result = [.. await coreTask.ConfigureAwait(false)];
        }
        catch
        {
            // The group reads tolerate an HTTP failure but not a cancellation; none of them is
            // awaited once the core read has failed.
            foreach (var task in groupTasks) ObserveFault(task);
            throw;
        }

        // Awaited in the order the server listed the groups, so the catalog's order is
        // as stable as it was when the requests were sequential.
        foreach (var descriptors in await Task.WhenAll(groupTasks).ConfigureAwait(false))
        {
            result.AddRange(descriptors);
        }

        if (groupedAggregated is not null) result.AddRange(groupedAggregated);
        return new Discovered(result);
    }

    /// <summary>
    /// Reads a task's exception if it faults, so that a request the caller has stopped waiting
    /// for never raises <see cref="TaskScheduler.UnobservedTaskException"/>.
    /// </summary>
    private static void ObserveFault(Task task) =>
        task.ContinueWith(static t => _ = t.Exception, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

    /// <summary>
    /// How many group discovery requests may be in flight at once. High enough that a
    /// typical cluster's groups all go out in two or three waves, low enough not to look
    /// like a burst to an API server's priority-and-fairness limits.
    /// </summary>
    internal const int MaxConcurrentDiscoveryRequests = 16;

    private async Task<IReadOnlyList<ResourceDescriptor>> FetchResourceListAsync(
        string path, string group, bool tolerateFailure, CancellationToken cancellationToken)
    {
        try
        {
            using var doc = await GetJsonDocumentAsync(path, cancellationToken).ConfigureAwait(false);

            // Materialized before the document is disposed: ParseResourceList is lazy
            // and reads JsonElements that die with it.
            return [.. ParseResourceList(doc.RootElement, group)];
        }
        catch (HttpRequestException) when (tolerateFailure)
        {
            _discoveryComplete = false;
            // A group can vanish between listing and querying (webhook-backed
            // aggregated APIs); skip it rather than fail the whole catalog.
            return [];
        }
    }

    private bool _discoveryComplete;
    internal const string DiscoveryAccept =
        "application/json;g=apidiscovery.k8s.io;v=v2;as=APIGroupDiscoveryList," +
        "application/json;g=apidiscovery.k8s.io;v=v2beta1;as=APIGroupDiscoveryList,application/json";

    /// <summary>One discovery endpoint's answer: a document with its ETag, "not modified" (with the ETag asked about), or neither.</summary>
    private readonly record struct DiscoveryAnswer(JsonDocument? Document, string? ETag = null, bool NotModified = false);

    private async Task<DiscoveryAnswer> FetchDiscoveryAsync(string path, string? etag, CancellationToken ct)
    {
        using var response = await SendRequestAsync(HttpMethod.Get, path, null,
            HttpCompletionOption.ResponseContentRead, ct, DiscoveryAccept, ifNoneMatch: etag).ConfigureAwait(false);
        if (etag is not null && response.StatusCode == System.Net.HttpStatusCode.NotModified)
            return new DiscoveryAnswer(null, etag, NotModified: true);
        if (response.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.NotAcceptable)
            return default;
        await EnsureSuccessAsync(response, ct).ConfigureAwait(false);

        // As sent: the API server compares the header to its own value, character for character.
        var tag = response.Headers.NonValidated.TryGetValues("ETag", out var values) ? values.ToString() : null;
        return new DiscoveryAnswer(
            ClusterJson.Parse(await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false)),
            string.IsNullOrEmpty(tag) ? null : tag);
    }

    private static bool IsAggregated(JsonElement root) =>
        root.TryGetProperty("kind", out var kind) && kind.GetString() == "APIGroupDiscoveryList";

    /// <summary>Null means legacy or stale discovery: query the individual group endpoints.</summary>
    internal static IReadOnlyList<ResourceDescriptor>? ParseAggregatedDiscovery(JsonElement? document)
    {
        if (document is not { } root || !IsAggregated(root)
            || !root.TryGetProperty("items", out var groups) || groups.ValueKind != JsonValueKind.Array) return null;
        var result = new List<ResourceDescriptor>();
        foreach (var group in groups.EnumerateArray())
        {
            var name = group.TryGetProperty("metadata", out var metadata) && metadata.TryGetProperty("name", out var n)
                ? n.GetString() ?? "" : "";
            if (!group.TryGetProperty("versions", out var versions) || versions.GetArrayLength() == 0) continue;
            // The server sorts versions in preference order, matching preferredVersion in legacy discovery.
            var version = versions[0];
            if (!version.TryGetProperty("freshness", out var freshness) || freshness.GetString() != "Current") return null;
            if (!version.TryGetProperty("resources", out var resources)) return null;

            // Group, version and plural go into every path for the kind unescaped, so a group
            // or version that could not be a path segment is dropped with its resources.
            var versionName = version.TryGetProperty("version", out var vn) ? vn.GetString() : null;
            if ((name.Length > 0 && !ResourceDescriptor.IsSafeDiscoveryValue(name))
                || !ResourceDescriptor.IsSafeDiscoveryValue(versionName)) continue;
            foreach (var resource in resources.EnumerateArray())
            {
                var plural = resource.GetProperty("resource").GetString() ?? "";
                if (!ResourceDescriptor.IsSafeDiscoveryValue(plural) || !IsListable(resource, out var verbs)) continue;
                if (!resource.TryGetProperty("responseKind", out var responseKind)
                    || !responseKind.TryGetProperty("kind", out var kind) || string.IsNullOrEmpty(kind.GetString())) continue;
                result.Add(new ResourceDescriptor(name, versionName!,
                    kind.GetString()!, plural,
                    resource.TryGetProperty("singularResource", out var singular) ? singular.GetString() ?? plural : plural,
                    resource.TryGetProperty("scope", out var scope) && scope.GetString() == "Namespaced",
                    Strings(resource, "shortNames"), Strings(resource, "categories"))
                {
                    Verbs = verbs,
                    Subresources = resource.TryGetProperty("subresources", out var subs)
                        ? subs.EnumerateArray().Select(sub => sub.GetProperty("subresource").GetString() ?? "").ToArray() : [],
                });
            }
        }
        return result;
    }

    /// <summary>
    /// Whether discovery says a resource can be listed — the test for being a row in the
    /// sidebar at all. Shared by the aggregated and the per-group parse so the two cannot
    /// drift apart again: they had, one dropping a resource with no <c>verbs</c> and the
    /// other keeping it. Three shapes, and they mean different things:
    /// <list type="bullet">
    /// <item><c>verbs</c> names <c>list</c>: listable.</item>
    /// <item><c>verbs</c> is present and does not name it — <c>"verbs": []</c> included — is
    /// the server stating what the resource supports, and "nothing" is an answer: not
    /// listable. client-go's own <c>SupportsAllVerbs{"list"}</c> filter (what
    /// <c>kubectl api-resources --verbs=list</c> runs) excludes it too, and keeping it would
    /// put a row in the sidebar whose watch the server refuses on the first request.</item>
    /// <item><c>verbs</c> is absent, or not an array: the server did not say, and this app
    /// never reads "did not say" as "no". The descriptor's <c>Verbs</c> stays empty, which
    /// every capability check (cordon, sync, scale) reads as "unknown — offer it and let the
    /// server answer"; dropping the kind here would hide it outright on a server that simply
    /// omits the field.</item>
    /// </list>
    /// An empty array and a missing one are therefore opposite answers. Once parsed, both
    /// become an empty <c>Verbs</c>, so this is the last place the difference is visible.
    /// Pinned by <c>DiscoveryVerbsTests</c>.
    /// </summary>
    internal static bool IsListable(JsonElement resource, out string[] verbs)
    {
        if (!resource.TryGetProperty("verbs", out var element) || element.ValueKind != JsonValueKind.Array)
        {
            verbs = [];
            return true;
        }

        verbs = [.. element.EnumerateArray().Select(v => v.GetString() ?? "").Where(v => v.Length > 0)];
        return verbs.Contains("list", StringComparer.Ordinal);
    }

    private static string[] Strings(JsonElement element, string name) =>
        element.TryGetProperty(name, out var values) && values.ValueKind == JsonValueKind.Array
            ? values.EnumerateArray().Select(v => v.GetString() ?? "").ToArray() : [];

    private static string? PreferredVersion(JsonElement group)
    {
        if (group.TryGetProperty("preferredVersion", out var preferred)
            && preferred.TryGetProperty("version", out var pv))
        {
            return pv.GetString();
        }

        if (group.TryGetProperty("versions", out var versions) && versions.ValueKind == JsonValueKind.Array)
        {
            foreach (var v in versions.EnumerateArray())
            {
                if (v.TryGetProperty("version", out var ver))
                {
                    return ver.GetString();
                }
            }
        }

        return null;
    }

    internal static IEnumerable<ResourceDescriptor> ParseResourceList(JsonElement resourceList, string group)
    {
        var version = resourceList.TryGetProperty("groupVersion", out var gv)
            ? (gv.GetString() ?? "v1").Split('/').Last()
            : "v1";

        if (!resourceList.TryGetProperty("resources", out var resources) || resources.ValueKind != JsonValueKind.Array
            || (group.Length > 0 && !ResourceDescriptor.IsSafeDiscoveryValue(group))
            || !ResourceDescriptor.IsSafeDiscoveryValue(version))
        {
            return [];
        }

        // Subresources are entries in the same array ("deployments/scale"), and their
        // order relative to the parent is not guaranteed, so they are collected in a
        // first pass and attached in the second. They are what tells the app that a
        // kind can be scaled without a hardcoded list of kinds that can — including a
        // CRD that declares `scale`, and excluding an apps/v1 resource on a server
        // that (for whatever reason) doesn't serve one.
        var subresources = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var res in resources.EnumerateArray())
        {
            if (res.TryGetProperty("name", out var n) && n.GetString() is { } name
                && name.IndexOf('/') is var slash && slash > 0)
            {
                var parent = name[..slash];
                var child = name[(slash + 1)..];
                if (!subresources.TryGetValue(parent, out var list))
                {
                    subresources[parent] = list = [];
                }

                list.Add(child);
            }
        }

        return ParseParents(resources, group, version, subresources);
    }

    private static IEnumerable<ResourceDescriptor> ParseParents(
        JsonElement resources, string group, string version, Dictionary<string, List<string>> subresources)
    {
        foreach (var res in resources.EnumerateArray())
        {
            var name = res.TryGetProperty("name", out var n) ? n.GetString() : null;
            if (name is null || name.Contains('/'))
            {
                continue; // subresource (status, scale, log, exec, ...) — not independently browsable
            }

            if (!IsListable(res, out var verbs))
            {
                continue; // not listable — nothing to show in a table
            }

            if (!ResourceDescriptor.IsSafeDiscoveryValue(name))
            {
                continue; // a plural that could not be a path segment — "..", or "a%2f" — never builds one
            }

            yield return new ResourceDescriptor(
                Group: group,
                Version: version,
                Kind: res.TryGetProperty("kind", out var k) ? k.GetString() ?? name : name,
                Plural: name,
                SingularName: res.TryGetProperty("singularName", out var sn) ? sn.GetString() ?? name : name,
                Namespaced: res.TryGetProperty("namespaced", out var ns) && ns.ValueKind == JsonValueKind.True,
                ShortNames: res.TryGetProperty("shortNames", out var short_) && short_.ValueKind == JsonValueKind.Array
                    ? [.. short_.EnumerateArray().Select(s => s.GetString() ?? "")]
                    : [],
                Categories: res.TryGetProperty("categories", out var cat) && cat.ValueKind == JsonValueKind.Array
                    ? [.. cat.EnumerateArray().Select(c => c.GetString() ?? "")]
                    : [])
            {
                Subresources = subresources.TryGetValue(name, out var subs) ? subs : [],
                Verbs = verbs,
            };
        }
    }
}

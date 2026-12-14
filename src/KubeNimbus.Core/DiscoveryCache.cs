using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KubeNimbus.Core;

/// <summary>Best-effort discovery metadata only. Credentials and object contents never enter this store.</summary>
internal sealed class DiscoveryCache(string? directory = null)
{
    internal static readonly TimeSpan Lifetime = TimeSpan.FromHours(6);
    // AppDataDirectory, not GetFolderPath directly: on Linux with a fresh HOME the latter
    // is "" and this cache used to land in ./kubeNimbus/discovery of whatever directory
    // the app was started from.
    private readonly string _directory = directory ?? Path.Combine(AppDataDirectory.Local, "discovery");
    private string PathFor(string identity) => Path.Combine(_directory,
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity))) + ".json");

    /// <summary>The entry for <paramref name="identity"/>, whatever its age, or null when there is none that can be read.</summary>
    internal async Task<DiscoveryCacheEntry?> ReadAsync(string identity, CancellationToken ct)
    {
        try
        {
            await using var stream = File.OpenRead(PathFor(identity));
            var entry = await JsonSerializer.DeserializeAsync(stream, DiscoveryCacheJson.Default.DiscoveryCacheEntry, ct);
            if (entry is null || entry.Format != 1
                || entry.Resources is null || entry.Resources.Any(r => r is null || string.IsNullOrEmpty(r.Version)
                    || string.IsNullOrEmpty(r.Kind) || string.IsNullOrEmpty(r.Plural) || r.Group is null
                    || r.Verbs is null || r.Subresources is null || r.ShortNames is null || r.Categories is null
                    // A cache written before discovery checked its values for a path: re-discover.
                    || !r.HasSafePath)) return null;
            return entry;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    internal void Invalidate(string identity)
    {
        try { File.Delete(PathFor(identity)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    internal async Task WriteAsync(string identity, string version, IReadOnlyList<ResourceDescriptor> resources, CancellationToken ct,
        string? coreETag = null, string? groupsETag = null)
    {
        string? temporary = null;
        try
        {
            AppDataDirectory.CreatePrivate(_directory);
            var path = PathFor(identity);
            temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            await using (var stream = new FileStream(temporary, AppDataDirectory.CreateNewOptions()))
                await JsonSerializer.SerializeAsync(stream, new DiscoveryCacheEntry(1, version, DateTimeOffset.UtcNow, resources.ToArray(), coreETag, groupsETag),
                    DiscoveryCacheJson.Default.DiscoveryCacheEntry, ct);
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        finally
        {
            if (temporary is not null)
                try { File.Delete(temporary); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}

/// <param name="CoreETag">The ETag of <c>/api</c>'s aggregated answer, which <see cref="Resources"/>' core group came from.</param>
/// <param name="GroupsETag">The ETag of <c>/apis</c>', which every other group came from.</param>
internal sealed record DiscoveryCacheEntry(
    int Format, string ServerVersion, DateTimeOffset WrittenAt, ResourceDescriptor[] Resources,
    string? CoreETag = null, string? GroupsETag = null)
{
    /// <summary>Whether the server can be asked if this is still what it serves.</summary>
    [JsonIgnore]
    public bool HasETags => !string.IsNullOrEmpty(CoreETag) && !string.IsNullOrEmpty(GroupsETag);

    /// <summary>The rule for an entry the server cannot be asked about: the same version, and six hours.</summary>
    internal bool IsCurrentFor(string? version) =>
        version is not null && ServerVersion == version
        && WrittenAt <= DateTimeOffset.UtcNow && DateTimeOffset.UtcNow - WrittenAt <= DiscoveryCache.Lifetime;
}

[JsonSerializable(typeof(DiscoveryCacheEntry))]
internal sealed partial class DiscoveryCacheJson : JsonSerializerContext;

using System.Text.Json;
using System.Text.Json.Serialization;
using KubeNimbus.Core;

namespace KubeNimbus.App;

/// <summary>One remembered cluster tab. Only a context name + kubeconfig path — re-resolved
/// through the kubeconfig chain on restore, never a credential (CLAUDE.md rule #4).</summary>
/// <param name="KindKey">
/// The kind the tab was showing, as <c>&lt;group&gt;/&lt;Kind&gt;</c>
/// (<see cref="GridLayoutStore.KeyFor"/>). Null in a file from an older build, and then
/// the tab opens on Pods as it always did.
/// </param>
/// <param name="Namespace">
/// The namespace the tab was showing (<see cref="ViewModels.ClusterTabViewModel.AllNamespaces"/>
/// included). Null in an older file, which falls back to the context's own namespace.
/// </param>
/// <remarks>
/// The kind and namespace are what turn a restart into "back where I was" rather than
/// "Pods, all namespaces, pick again" — two or three clicks on every launch, on every
/// tab, which is exactly the tax the fast start was supposed to remove.
/// </remarks>
/// <param name="Namespace">The namespace the tab showed — the first, when it showed several.</param>
/// <param name="Namespaces">
/// Every namespace, when the tab showed more than one; null otherwise. Kept beside
/// <paramref name="Namespace"/> rather than in it, so a version that knows only the one opens
/// on the first.
/// </param>
public sealed record TabSnapshot(
    string ContextName, string KubeconfigPath, string? KindKey = null, string? Namespace = null,
    IReadOnlyList<string>? Namespaces = null);

/// <summary>
/// Persisted shell state. Everything added after the initial (Theme, Tabs) pair is
/// nullable and normalized in <see cref="WorkspaceStore.Load"/>: a workspace.json
/// written by an older build simply has no such property, and a non-nullable
/// collection would deserialize to null and NRE on first use.
///
/// Contexts are keyed by name alone — kubeconfig merge semantics already make
/// context names unique across the whole chain (<c>Kubeconfig.LoadContextsAsync</c>
/// dedupes on exactly that), so the path adds nothing here and would only break
/// the key when a file moves.
/// </summary>
public sealed record WorkspaceSettings(
    string? Theme,
    List<TabSnapshot> Tabs,
    /// <summary>Contexts pinned to the top of the switcher, in user order.</summary>
    List<string>? PinnedContexts = null,
    /// <summary>Most-recently-opened contexts, newest first. Capped on write.</summary>
    List<string>? RecentContexts = null,
    /// <summary>Context name → <see cref="KubeNimbus.Core.ClusterEnvironment"/> name, where
    /// the user has corrected (or supplied) the guess. Always wins over the heuristic.</summary>
    Dictionary<string, string>? EnvironmentOverrides = null,
    // The advanced-view switch used to be a property here, before it moved to settings.json
    // (AppSettings.IsAdvancedView). It is gone (#318): Normalize wrote `false` into it on every
    // save, so a fresh profile's workspace.json read "IsAdvancedView": false beside a sidebar
    // toggle reading On. An older file's property is ignored on read, like any unknown one.
    /// <summary>
    /// Kubeconfig files the user pointed the app at through "Open kubeconfig file…",
    /// so the choice survives a restart. <b>Paths only</b> — never the file's contents
    /// and never anything read out of it (CLAUDE.md rule #4): the chain is re-resolved
    /// at load and at connect time exactly as it is for $KUBECONFIG and ~/.kube/config,
    /// so a rotated cert or an exec plugin keeps working and nothing is copied into app
    /// storage. A path that has since gone away is reported as missing by
    /// <c>Kubeconfig.CandidatePaths</c> rather than failing the load.
    /// </summary>
    List<string>? KubeconfigPaths = null,
    /// <summary>
    /// Per-kind resource-list layout — what each column was dragged to and which column
    /// the list is sorted by — keyed by <c>&lt;group&gt;/&lt;Kind&gt;</c>
    /// (<see cref="GridLayoutStore.KeyFor"/>). Session state, on the same test as the
    /// open tabs: it is what the window looked like, not what the app should do.
    /// Nullable with a null default like everything else added after
    /// <c>(Theme, Tabs)</c>.
    /// </summary>
    Dictionary<string, GridLayout>? GridLayouts = null,
    /// <summary>
    /// Which tab was in front, by index into <see cref="Tabs"/>. Restoring every tab and
    /// then showing the last one in the strip rather than the one being worked in is a
    /// click on every launch. Out-of-range (a tab whose context has since gone) falls
    /// back to the first.
    /// </summary>
    int? SelectedTabIndex = null,
    Dictionary<string, List<string>>? RecentNamespaces = null,
    /// <summary>
    /// "Applications" or "Resources" — which of the two ways into a cluster the window was
    /// showing. Session state, on the same test as the open tabs: it is what the window
    /// looked like. Null in an older file, and then the window opens on Applications, the
    /// mode built for the "something is broken, where do I look" moment a launch usually is.
    /// </summary>
    string? ShellMode = null,
    /// <summary>
    /// The sidebar's Recent section, per cluster, keyed exactly as
    /// <see cref="RecentNamespaces"/> is (kubeconfig path and context name): each value is
    /// up to five <c>&lt;group&gt;/&lt;Kind&gt;</c> keys (<see cref="GridLayoutStore.KeyFor"/>),
    /// newest first. Kind names only — resolved against the catalog discovery returns on the
    /// next connect, and a kind that has since gone is dropped rather than shown. It is what
    /// the reader was browsing, not anything read from the cluster, so it is session state
    /// on the same test as the open tabs (ENG-5).
    /// </summary>
    Dictionary<string, List<string>>? RecentKinds = null,
    /// <summary>
    /// Context name → the name the user gave it in the app ("payments prod" for
    /// <c>arn:aws:eks:…:cluster/payments-prod</c>). Display only: the kubeconfig is never
    /// written, every key, pin, recent and override stays on the context name, and kubectl
    /// keeps seeing the context as it is. Beside <see cref="EnvironmentOverrides"/>, the
    /// other correction made from a cluster tab's right-click menu.
    /// </summary>
    Dictionary<string, string>? ContextAliases = null);

[JsonSerializable(typeof(WorkspaceSettings))]
internal sealed partial class WorkspaceJsonContext : JsonSerializerContext;

/// <summary>
/// Persists the theme choice and the open cluster tabs so a restart restores
/// the workspace. Source-generated JSON (<see cref="WorkspaceJsonContext"/>)
/// keeps this NativeAOT/trim-safe — no reflection-based serialization.
/// </summary>
public static class WorkspaceStore
{
    /// <summary>Recents past this are noise — the switcher's search covers the long tail.</summary>
    public const int MaxRecentContexts = 8;

    private static WorkspaceSettings Empty => new(null, [], [], [], [], [], []);

    /// <summary>
    /// Overrides where the workspace is read from and written to. Set by the
    /// screenshot harness, which builds real <c>MainWindowViewModel</c>s and would
    /// otherwise read — and, as soon as a scenario pins a cluster, overwrite — the
    /// developer's actual workspace while rendering fixtures.
    /// </summary>
    public static string? DirectoryOverride { get; set; }

    private static string FilePath => Path.Combine(
        DirectoryOverride ?? AppDataDirectory.Roaming,
        "workspace.json");

    public static WorkspaceSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return Empty;
            }

            var json = File.ReadAllText(FilePath);
            var settings = JsonSerializer.Deserialize(json, WorkspaceJsonContext.Default.WorkspaceSettings);
            return settings is null ? Empty : Normalize(settings);
        }
        catch (Exception)
        {
            return Empty;
        }
    }

    /// <summary>
    /// Fills in the properties a file written by an older build has no entry
    /// for. <see cref="WorkspaceSettings.Tabs"/> is non-nullable in the record but
    /// still deserializes to null from such a file, so it is normalized too.
    /// </summary>
    private static WorkspaceSettings Normalize(WorkspaceSettings settings) => settings with
    {
        Tabs = settings.Tabs ?? [],
        PinnedContexts = settings.PinnedContexts ?? [],
        RecentContexts = settings.RecentContexts ?? [],
        EnvironmentOverrides = settings.EnvironmentOverrides ?? [],
        KubeconfigPaths = settings.KubeconfigPaths ?? [],
        GridLayouts = settings.GridLayouts ?? [],
        RecentNamespaces = settings.RecentNamespaces ?? [],
        RecentKinds = settings.RecentKinds ?? [],
        ContextAliases = settings.ContextAliases ?? [],
    };

    public static void Save(WorkspaceSettings settings)
    {
        try
        {
            // Atomically and owner-only (0600 in a 0700 directory on Linux and macOS): the
            // file names every context and namespace the user has open.
            var json = JsonSerializer.Serialize(settings, WorkspaceJsonContext.Default.WorkspaceSettings);
            AppDataDirectory.WriteAllTextAtomically(FilePath, json);
        }
        catch (Exception)
        {
            // Best-effort persistence — a failed save shouldn't crash the app.
        }
    }
}

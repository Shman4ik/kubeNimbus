using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KubeNimbus.App.Demo;
using KubeNimbus.Core;

namespace KubeNimbus.App.ViewModels;

/// <summary>
/// Pod detail: containers, live status, live log streaming (follow/container
/// picker/previous/search/timestamps/wrap/copy/download), environment
/// variables (with on-demand Secret/ConfigMap reveal), live CPU/Mem usage plus
/// its over-time graphs (metrics.k8s.io, when present) and events. Tracks the same
/// <see cref="ResourceRowViewModel"/> instance the live list uses, so
/// container status stays current without a second watch.
/// </summary>
public sealed partial class PodDetailTabViewModel : InspectorTabViewModelBase, ILiveRowTab
{
    /// <summary>
    /// Log scrollback cap. Read from settings once per tab rather than held as a
    /// constant: someone reading a crash loop wants far more history than someone
    /// watching a chatty ingress, and 4000 was a guess that suited neither. Read at
    /// construction — a live tab does not re-trim itself when the preference changes,
    /// which would mean a setting could silently discard buffered lines someone was
    /// mid-way through reading.
    /// </summary>
    private readonly int _maxLogLines = App.LoadSettings().LogBufferLines;

    /// <summary>
    /// Same cadence as the list view, and from the same setting — metrics.k8s.io
    /// aggregates over ~30s, so this is a "how quiet do you want to be" dial rather
    /// than a resolution one.
    /// </summary>
    private static TimeSpan MetricsPollInterval =>
        TimeSpan.FromSeconds(App.LoadSettings().MetricsPollSeconds);

    /// <summary>Null on the demo cluster — see <see cref="InspectorTabViewModelBase.IsDemo"/>.</summary>
    private readonly ClusterClient? _client;
    private ResourceRowViewModel _row;
    private readonly Action<InspectorTabViewModelBase> _openTab;
    private readonly Func<OwnerRef, string?, Task> _openOwner;
    private readonly List<LogLineViewModel> _allLogLines = [];
    private readonly Dictionary<string, Task<DynamicResource?>> _secretConfigMapCache = new(StringComparer.Ordinal);
    private CancellationTokenSource? _logCts;
    private readonly CancellationTokenSource _metricsCts = new();

    public override string Key { get; }

    public string PodNamespace { get; }

    public string PodName { get; }

    /// <summary>Cluster this pod came from in an aggregated fleet list; empty otherwise.</summary>
    public string ClusterName { get; }

    public ObservableCollection<ContainerViewModel> Containers { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExecCommand))]
    [NotifyCanExecuteChangedFor(nameof(PortForwardCommand))]
    [NotifyPropertyChangedFor(nameof(LogPlaceholder))]
    [NotifyPropertyChangedFor(nameof(HasLogPlaceholder))]
    private ContainerViewModel? _selectedContainer;

    /// <summary>
    /// The shown projection of the buffered log lines — narrowed by <see cref="Levels"/>,
    /// and by <see cref="LogSearchText"/> only while <see cref="IsLogFilterMode"/> is on.
    /// This is what's rendered.
    /// </summary>
    public LogLineCollection LogLines => Projection.Shown;

    private LogProjection? _projection;

    /// <summary>Which buffered lines are shown; the level filter is this pane's own narrowing.</summary>
    private LogProjection Projection => _projection ??= new LogProjection(line => Levels.Admits(line));

    [ObservableProperty]
    private bool _isFollowingLogs;

    /// <summary>True while showing the previous (crashed/restarted) container instance's logs — a one-shot fetch, not a follow.</summary>
    [ObservableProperty]
    private bool _isShowingPreviousLogs;

    /// <summary>
    /// The log search. By default it <em>finds</em>: every line stays, matches are
    /// highlighted, and next/previous step through them (FEAT-33). With
    /// <see cref="IsLogFilterMode"/> on it filters instead, hiding the lines that do not
    /// match — the pane's older behaviour, kept as the other mode.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLogSearch), nameof(IsFinding))]
    private string _logSearchText = "";

    /// <summary>Hide non-matching lines rather than highlight matches. Not persisted — see <c>AppSettings.LogShowTimestamps</c>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFinding))]
    private bool _isLogFilterMode;

    public bool HasLogSearch => LogSearchText.Length > 0;

    /// <summary>A search is running in find mode — the box shows its previous/next arrows.</summary>
    public bool IsFinding => HasLogSearch && !IsLogFilterMode;

    /// <summary>The search is a regular expression (Alt+R). Not persisted, like the rest of the search.</summary>
    [ObservableProperty]
    private bool _isLogRegex;

    /// <summary>The search matches case (Alt+C).</summary>
    [ObservableProperty]
    private bool _isLogMatchCase;

    /// <summary>Lines kept around each match while filtering — <c>grep -C</c>; see <see cref="LogContextChoices"/>.</summary>
    [ObservableProperty]
    private int _logContextLines;

    public IReadOnlyList<int> LogContextChoices => LogSearch.ContextChoices;

    /// <summary>The compiled search the lines, the highlight and the ruler read; null when there is none.</summary>
    [ObservableProperty]
    private LogQuery? _logQuery;

    /// <summary>Why the pattern does not parse, shown under the box; null when it does.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLogSearchError))]
    private string? _logSearchError;

    public bool HasLogSearchError => LogSearchError is not null;

    /// <summary>Errors and warnings among the shown lines, and which one the problem arrows are on.</summary>
    public LogProblems Problems { get; } = new();

    /// <summary>Searches pinned as coloured highlights (Notepad++'s Mark); see <see cref="LogPin"/>.</summary>
    public LogPins Pins { get; } = new();

    /// <summary>Pins what the box searches for and empties it for the next search — the pin button, or Alt+P in the box.</summary>
    [RelayCommand(CanExecute = nameof(CanPinSearch))]
    private void PinSearch()
    {
        if (LogQuery?.IncludeText is { } text && Pins.Add(text, IsLogRegex, IsLogMatchCase))
        {
            LogSearchText = "";
        }

        PinSearchCommand.NotifyCanExecuteChanged();
    }

    private bool CanPinSearch => LogQuery is { HasInclude: true } && !Pins.IsFull;

    partial void OnLogQueryChanged(LogQuery? value) => PinSearchCommand.NotifyCanExecuteChanged();

    /// <summary>The search box's counter: "3 of 17" while finding, "12 lines" while filtering.</summary>
    [ObservableProperty]
    private string _logSearchSummary = "";

    /// <summary>The line next/previous is on. The view scrolls it into sight when it changes.</summary>
    [ObservableProperty]
    private LogLineViewModel? _currentLogMatch;

    /// <summary>Which severities are shown; unclassified lines always are (FEAT-36).</summary>
    public LogLevelFilter Levels { get; } = new();

    // The three display toggles are preferences (FEAT-37): read from settings when the
    // pane opens and written back when they change, so the next pane opens the way the
    // last one was left. Previous is deliberately not among them.
    [ObservableProperty]
    private bool _showLogTimestamps;

    [ObservableProperty]
    private bool _wrapLogLines;

    /// <summary>Print timestamps as the server sent them (UTC) instead of in local time (FEAT-39).</summary>
    [ObservableProperty]
    private bool _useUtcTimestamps;

    /// <summary>Set while the constructor applies the saved display toggles, so reading a preference does not write it back.</summary>
    private bool _restoringDisplayPreferences;

    /// <summary>
    /// How many lines the reader cleared, while nothing has arrived since — the placeholder
    /// says "cleared" rather than "no lines", which after a clear would be a false verdict
    /// about the stream (FEAT-40). Null once a new stream starts.
    /// </summary>
    private int? _clearedLines;

    /// <summary>
    /// What <see cref="_clearedLines"/> was once lines arrived after the clear: the pane's
    /// status notice keeps saying so while it shows them (#319). Reset with the buffer.
    /// </summary>
    private int? _clearedEarlier;

    private readonly LogFind _find = new();

    public IReadOnlyList<LogRange> LogRanges => LogRange.Choices;

    /// <summary>The Range combo's tooltip, which mentions the demo only on the demo cluster (#290).</summary>
    public string LogRangeTooltip => LogRange.Tooltip(IsDemo);

    [ObservableProperty]
    private LogRange _selectedLogRange = LogRange.Last200;

    [ObservableProperty]
    private string? _trimNotice;

    private bool _loadingLogRange;
    private bool _logHeadersReady;

    public ObservableCollection<EventRowViewModel> Events { get; } = [];

    /// <summary>The selected container's env vars — literal values inline, Secret/ConfigMap refs shown
    /// unresolved until <see cref="RevealEnvVarCommand"/> is invoked on that row.</summary>
    public ObservableCollection<EnvVarViewModel> EnvironmentVars { get; } = [];

    /// <summary>
    /// The selected container's <c>envFrom</c> sources. Still reference-only — the pod
    /// spec doesn't declare individual keys for these — but each one now opens the
    /// Secret/ConfigMap it names. It used to be one dead grey line with no way to
    /// reach the object, which is the only thing anyone wanted from it.
    /// </summary>
    public ObservableCollection<EnvFromSourceViewModel> EnvFromSources { get; } = [];

    public IReadOnlyList<OwnerRef> Owners => _row.Resource.OwnerReferences;

    // ------------------------------------------------------------- overview
    //
    // The Overview tab: the pod's own conditions, tolerations, node selector, QoS and
    // priority class, and the selected container's probes. Everything here is read out
    // of the object the list already holds (see PodDetails in Core) — no extra GET, no
    // second watch — so it costs a parse per changed tick and nothing else.

    public ObservableCollection<PodConditionViewModel> Conditions { get; } = [];

    /// <summary>Every toleration, the two the DefaultTolerationSeconds plugin adds included — see <see cref="PodDetails.Placement"/>.</summary>
    public ObservableCollection<PodToleration> Tolerations { get; } = [];

    public ObservableCollection<PodNodeSelectorTerm> NodeSelector { get; } = [];

    /// <summary>The selected container's liveness/readiness/startup probes, in that order.</summary>
    public ObservableCollection<ContainerProbe> Probes { get; } = [];

    /// <summary>Guaranteed / Burstable / BestEffort, as the API server computed it. Empty when the object carries none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasQosClass))]
    private string _qosClass = "";

    public bool HasQosClass => QosClass.Length > 0;

    /// <summary>The priority class name and the number the scheduler compares ("high-priority (100000)").</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPriority))]
    private string _priorityText = "";

    public bool HasPriority => PriorityText.Length > 0;

    [ObservableProperty]
    private bool _hasConditions;

    [ObservableProperty]
    private bool _hasTolerations;

    [ObservableProperty]
    private bool _hasNodeSelector;

    [ObservableProperty]
    private bool _hasProbes;

    /// <summary>
    /// Whole-pod usage over time (sum across containers), behind the Usage tab's two
    /// headline charts. The per-container windows hang off each
    /// <see cref="ContainerViewModel"/>.
    /// </summary>
    public UsageHistory PodHistory { get; } = new();

    [ObservableProperty]
    private IReadOnlyList<double?> _podCpuSeries = [];

    [ObservableProperty]
    private IReadOnlyList<double?> _podMemorySeries = [];

    [ObservableProperty]
    private string _podCpuText = "—";

    [ObservableProperty]
    private string _podMemoryText = "—";

    [ObservableProperty]
    private string _podPeakCpuText = "—";

    [ObservableProperty]
    private string _podPeakMemoryText = "—";

    [ObservableProperty]
    private string _podCpuTooltip = "";

    [ObservableProperty]
    private string _podMemoryTooltip = "";

    /// <summary>Caption under the charts: how far back the graph goes ("last 7 min · 28 samples").</summary>
    [ObservableProperty]
    private string _usageWindowCaption = "collecting…";

    /// <summary>True once at least one poll landed — the Usage tab shows a "collecting" state until then (UI rule 8).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCollectingUsage))]
    private bool _hasUsageSamples;

    /// <summary>
    /// True when this cluster has no usable metrics.k8s.io. Distinguishes "no
    /// metrics-server here" from "samples haven't arrived yet", which look
    /// identical otherwise and lead to very different next steps.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCollectingUsage))]
    private bool _isMetricsUnavailable;

    /// <summary>
    /// Metrics are served here but nothing has arrived yet. The two "no charts" states
    /// used to be mutually exclusive full-tab panels; they are notices above the
    /// requests/limits section now, so each one needs to know the other is not showing.
    /// </summary>
    public bool IsCollectingUsage => !HasUsageSamples && !IsMetricsUnavailable;

    /// <summary>
    /// The tab strip's caption says how far back the charts go, and its "collecting…"
    /// opening value contradicts the notice on a cluster that serves no metrics at all —
    /// nothing is being collected there and nothing ever will be. Work in the generated
    /// changed-partial rather than in a command, as UI rule 8b requires of anything a
    /// control could also toggle.
    /// </summary>
    partial void OnIsMetricsUnavailableChanged(bool value)
    {
        if (value)
        {
            UsageWindowCaption = "";
        }
    }

    public string UsagePollHint =>
        $"metrics.k8s.io has no watch endpoint, so usage is polled every {MetricsPollInterval.TotalSeconds:0}s. "
        + "History is kept for this session only — kubeNimbus is a viewer, not a time-series store.";

    /// <summary>Which of the Logs/Env/Events/Usage tabs is showing — lets the screenshot harness (and any future deep link) pick a specific tab.</summary>
    [ObservableProperty]
    private int _selectedDetailTabIndex;

    /// <summary>
    /// Tab identity, qualified by cluster when the row came from an aggregated fleet
    /// list: two clusters routinely hold a pod with the same namespace/name, and
    /// without the qualifier the second one would reuse the first one's tab.
    /// </summary>
    public static string KeyFor(string clusterName, string? @namespace, string name) =>
        clusterName.Length == 0 ? $"pod:{@namespace}/{name}" : $"pod@{clusterName}:{@namespace}/{name}";

    public PodDetailTabViewModel(
        ClusterClient? client,
        ResourceRowViewModel row,
        Action<InspectorTabViewModelBase> openTab,
        Func<OwnerRef, string?, Task> openOwner,
        string clusterName = "")
        : base(
            clusterName.Length == 0 ? $"Pod/{row.Name}" : $"Pod/{row.Name} · {clusterName}",
            isDemo: client is null)
    {
        _client = client;
        _row = row;
        _openTab = openTab;
        _openOwner = openOwner;
        PodNamespace = row.Namespace;
        PodName = row.Name;
        ClusterName = clusterName;
        Key = KeyFor(clusterName, PodNamespace, PodName);

        _row.PropertyChanged += OnRowChanged;
        Levels.Changed += (_, _) => ApplyLogFilter();
        Pins.PropertyChanged += (_, _) => PinSearchCommand.NotifyCanExecuteChanged();
        RestoreDisplayPreferences();
        RefreshFromRow();

        // Logs start on open, with no click. Double-click on a pod is documented as
        // "pod → logs" (it is in the F1 cheat sheet), and what it actually landed on
        // was a blank card with no message and two toggles that did nothing. Opening
        // straight into the stream is also what kubectl logs, k9s and Lens all do.
        StartLogs();

        if (client is null)
        {
            // No poll and no event fetch on the demo cluster: both usage and events come
            // straight from the shipped dataset, through the same entry points a real
            // poll and a real fetch land on.
            LoadDemoEvents();
            DemoUsage.SeedPod(this);
            return;
        }

        _ = RefreshEventsAsync();
        _ = Task.Run(() => PollMetricsAsync(_metricsCts.Token), _metricsCts.Token);
    }

    /// <summary>Events for this pod, from the demo dataset rather than the API server.</summary>
    private void LoadDemoEvents()
    {
        Events.Clear();

        // The dataset also carries node events, which belong to node detail's own tab;
        // a pod's feed showing its node's disk pressure would be a match no API server makes.
        foreach (var e in DemoData.Events.Where(e => e.InvolvedObject() is not { Kind: "Node" }))
        {
            Events.Add(new EventRowViewModel(e));
        }
    }

    /// <summary>
    /// Polls this pod's per-container usage. Silently does nothing on clusters
    /// without metrics-server — the container rows just don't show a usage line.
    /// </summary>
    private async Task PollMetricsAsync(CancellationToken token)
    {
        if (_client is null)
        {
            return;
        }

        using var timer = new PeriodicTimer(MetricsPollInterval);
        try
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    var metrics = await _client.GetPodMetricsAsync(PodNamespace, PodName, token);
                    if (metrics is not null)
                    {
                        await Dispatcher.UIThread.InvokeAsync(() => ApplyMetrics(metrics));
                    }
                }
                catch (MetricsUnavailableException)
                {
                    // No metrics API on this cluster (or it is registered but dead):
                    // stop asking, and say so in the Usage tab rather than leaving it
                    // looking like samples are still on the way.
                    await Dispatcher.UIThread.InvokeAsync(() => IsMetricsUnavailable = true);
                    return;
                }
                catch (Exception) when (!token.IsCancellationRequested)
                {
                    // transient — keep the last sample and retry on the next tick
                }

                await timer.WaitForNextTickAsync(token);
            }
        }
        catch (OperationCanceledException)
        {
            // normal when the tab closes
        }
    }

    /// <summary>
    /// Folds one poll's reading into the per-container and whole-pod windows. Public
    /// because it is the single entry point for a sample — the screenshot harness
    /// feeds it fixture <see cref="PodMetrics"/> rather than re-deriving the chart
    /// state, so what gets rendered offline is what a real poll would produce.
    /// </summary>
    public void ApplyMetrics(PodMetrics metrics, DateTimeOffset? at = null)
    {
        foreach (var container in Containers)
        {
            // A container the response didn't mention (init containers, or one that
            // hasn't been aggregated yet) records a gap, so every container's series
            // stays index-aligned with the same poll ticks.
            var sample = metrics.Containers.FirstOrDefault(c => c.Name == container.Name);
            container.ApplyUsage(sample?.CpuNanocores, sample?.MemoryBytes, at);
        }

        PodHistory.Add(metrics.CpuNanocores, metrics.MemoryBytes, at);
        PodCpuSeries = PodHistory.CpuSeries();
        PodMemorySeries = PodHistory.MemorySeries();
        PodCpuText = Quantity.FormatCpu(metrics.CpuNanocores);
        PodMemoryText = Quantity.FormatMemory(metrics.MemoryBytes);
        PodPeakCpuText = Quantity.FormatCpu(PodHistory.PeakCpuNanocores);
        PodPeakMemoryText = Quantity.FormatMemory(PodHistory.PeakMemoryBytes);
        PodCpuTooltip = UsageFormat.Tooltip("Pod CPU", PodCpuText, PodPeakCpuText, PodHistory);
        PodMemoryTooltip = UsageFormat.Tooltip("Pod Mem", PodMemoryText, PodPeakMemoryText, PodHistory);
        UsageWindowCaption = UsageFormat.WindowCaption(PodHistory);
        HasUsageSamples = true;
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ResourceRowViewModel.Resource) or null)
        {
            Dispatcher.UIThread.Post(RefreshFromRow);
        }
    }

    /// <summary>
    /// The pod is gone: the list said Deleted, or listed its namespace again without it. What
    /// the pane shows is its last state, and an InfoBar above every tab says so, as the Service
    /// pane does (#264). Cleared when the list delivers the pod again.
    /// </summary>
    [ObservableProperty]
    private bool _isDeleted;

    public const string DeletedHeadline = "This pod was deleted";

    public string DeletedDetail =>
        $"{_row.Namespace}/{_row.Name} was deleted while this pane was open. What it shows is the pod as it was last seen.";

    ResourceRowViewModel ILiveRowTab.Row => _row;

    bool ILiveRowTab.IsOf(ResourceDescriptor descriptor) => descriptor is { Kind: "Pod", Group: "" };

    void ILiveRowTab.Rebind(ResourceRowViewModel row)
    {
        IsDeleted = false;
        if (ReferenceEquals(row, _row))
        {
            return;
        }

        _row.PropertyChanged -= OnRowChanged;
        _row = row;
        _row.PropertyChanged += OnRowChanged;
        RefreshFromRow();
    }

    void ILiveRowTab.MarkDeleted() => IsDeleted = true;

    partial void OnSelectedContainerChanged(ContainerViewModel? value)
    {
        RefreshEnvironment();

        // Probes are container-scoped, and the strip above the tabs is already their
        // selector — the same relationship the Environment tab has with it, which is why
        // the Overview tab needs no picker of its own (UI rule 10).
        RefreshOverview();

        // The stream follows the picker. It used not to: switching container left the
        // old container's lines arriving under a header that named the new one, and
        // Download saved them under the new one's filename. Nothing about the pane
        // said which container you were actually reading.
        if (value is null)
        {
            StopLogs();
            return;
        }

        if (IsShowingPreviousLogs)
        {
            LoadPreviousLogs();
        }
        else
        {
            StartLogs();
        }
    }

    /// <summary>
    /// Identity of what <see cref="RefreshOverview"/> last rendered. A watch tick on a
    /// healthy pod is almost always a status refresh that changes none of these fields,
    /// and rebuilding four ItemsControls per tick throws away scroll position and any
    /// text selection someone was in the middle of making — the same reason the
    /// Environment tab is signature-guarded.
    /// </summary>
    private int? _overviewSignature;

    /// <summary>
    /// Rebuilds the Overview tab from the object the row already holds. Conditions do
    /// change with the watch — that is the point of showing them — so this is guarded on
    /// the fields' own text rather than skipped.
    /// </summary>
    private void RefreshOverview()
    {
        var raw = _row.Resource.Raw;
        var spec = raw.TryGetProperty("spec", out var s) && s.ValueKind == JsonValueKind.Object ? s : default;
        var status = raw.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.Object ? st : default;

        var probeSource = SelectedContainer is { } selected && PodDetails.ContainerSpec(spec, selected.Name) is { } cs
            ? ProbeText(cs)
            : "";

        var signature = HashCode.Combine(
            RawTextOf(status, "conditions"),
            RawTextOf(spec, "tolerations"),
            RawTextOf(spec, "nodeSelector"),
            RawTextOf(status, "qosClass"),
            RawTextOf(spec, "priorityClassName"),
            RawTextOf(spec, "priority"),
            probeSource);

        if (_overviewSignature == signature)
        {
            return;
        }

        _overviewSignature = signature;

        Conditions.Clear();
        foreach (var condition in PodDetails.Conditions(_row.Resource))
        {
            Conditions.Add(new PodConditionViewModel(condition));
        }

        var placement = PodDetails.Placement(_row.Resource);
        QosClass = placement.QosClass;
        PriorityText = placement.PriorityDisplay;

        Tolerations.Clear();
        foreach (var toleration in placement.Tolerations)
        {
            Tolerations.Add(toleration);
        }

        NodeSelector.Clear();
        foreach (var term in placement.NodeSelector)
        {
            NodeSelector.Add(term);
        }

        Probes.Clear();
        if (SelectedContainer is { } container)
        {
            foreach (var probe in PodDetails.Probes(_row.Resource, container.Name))
            {
                Probes.Add(probe);
            }
        }

        HasConditions = Conditions.Count > 0;
        HasTolerations = Tolerations.Count > 0;
        HasNodeSelector = NodeSelector.Count > 0;
        HasProbes = Probes.Count > 0;
    }

    /// <summary>The three probe blocks as text — the half of a container spec the Overview tab reads.</summary>
    private static string ProbeText(JsonElement containerSpec) =>
        string.Concat(
            RawTextOf(containerSpec, "livenessProbe"),
            RawTextOf(containerSpec, "readinessProbe"),
            RawTextOf(containerSpec, "startupProbe"));

    private static string RawTextOf(JsonElement owner, string property) =>
        owner.ValueKind == JsonValueKind.Object && owner.TryGetProperty(property, out var value)
            ? value.GetRawText()
            : "";

    /// <summary>
    /// Re-reads everything this pane derives from the pod object. <c>internal</c> rather
    /// than private for the same reason <c>ClusterTabViewModel.Apply</c> is: the watch's
    /// own path posts it to the UI thread, and a test that cannot pump a dispatcher has to
    /// be able to deliver a tick the way the watch does rather than against a copy of it.
    /// </summary>
    internal void RefreshFromRow()
    {
        var raw = _row.Resource.Raw;
        var status = raw.TryGetProperty("status", out var s) ? s : default;

        // All three status arrays, because all three kinds of container are listed
        // below. An init container that will not start is one of the most common
        // reasons a pod never runs, and its logs were unreachable entirely.
        var statuses = new Dictionary<string, (bool Ready, int Restarts, string State)>(StringComparer.Ordinal);
        ReadContainerStatuses(status, "containerStatuses", statuses);
        ReadContainerStatuses(status, "initContainerStatuses", statuses);
        ReadContainerStatuses(status, "ephemeralContainerStatuses", statuses);

        if (!raw.TryGetProperty("spec", out var spec) || spec.ValueKind != JsonValueKind.Object)
        {
            // Conditions live in status, so an object with no spec still has an Overview
            // worth rendering — and one with no spec is exactly the object someone is
            // trying to work out what happened to.
            RefreshOverview();
            return;
        }

        // Order matters: init containers run first and read first. Ephemeral ones are
        // debug attachments and come last.
        ReadContainerSpecs(spec, "initContainers", ContainerRole.Init, statuses);
        ReadContainerSpecs(spec, "containers", ContainerRole.App, statuses);
        ReadContainerSpecs(spec, "ephemeralContainers", ContainerRole.Ephemeral, statuses);

        // The container `kubectl logs` picks with no -c: the one the pod names with
        // kubectl.kubernetes.io/default-container, else the first *app* container — not
        // the first row, which with init containers present has already exited. A mesh
        // sidecar injected ahead of the app is why the annotation exists, and opening on
        // the proxy's access log is the wrong first screen (FEAT-38).
        if (SelectedContainer is null)
        {
            var preferred = PodDetails.DefaultContainer(raw);
            SelectedContainer = Containers.FirstOrDefault(c => c.Name == preferred)
                ?? Containers.FirstOrDefault(c => c.Role == ContainerRole.App)
                ?? Containers.FirstOrDefault();
        }

        RefreshEnvironment();
        RefreshOverview();

        if (_followWhenStarted is { } waiting
            && SelectedContainer?.Name == waiting.Container
            && _streaming is null
            && LogFollowRetry.HasStarted(PodDetails.ContainerRunOf(raw, waiting.Container)))
        {
            StartLogs(waiting.Follow);
        }
    }

    private static void ReadContainerStatuses(
        JsonElement status, string arrayName, Dictionary<string, (bool Ready, int Restarts, string State)> into)
    {
        if (status.ValueKind != JsonValueKind.Object
            || !status.TryGetProperty(arrayName, out var array) || array.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var c in array.EnumerateArray())
        {
            var name = c.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            var ready = c.TryGetProperty("ready", out var r) && r.ValueKind == JsonValueKind.True;
            var restarts = c.TryGetProperty("restartCount", out var rc) && rc.TryGetInt32(out var count) ? count : 0;

            // state is a one-of: running / waiting / terminated. The waiting reason is
            // the useful half of it ("CrashLoopBackOff" beats "waiting"), and it is what
            // points a user at the Previous button.
            var state = "Unknown";
            if (c.TryGetProperty("state", out var st) && st.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in st.EnumerateObject())
                {
                    state = prop.Value.ValueKind == JsonValueKind.Object
                        && prop.Value.TryGetProperty("reason", out var reason)
                        && reason.ValueKind == JsonValueKind.String
                        && reason.GetString() is { Length: > 0 } reasonText
                            ? reasonText
                            : prop.Name;
                    break;
                }
            }

            into[name] = (ready, restarts, state);
        }
    }

    private void ReadContainerSpecs(
        JsonElement spec,
        string arrayName,
        ContainerRole role,
        Dictionary<string, (bool Ready, int Restarts, string State)> statuses)
    {
        if (!spec.TryGetProperty(arrayName, out var containers) || containers.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var c in containers.EnumerateArray())
        {
            var name = c.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            var image = c.TryGetProperty("image", out var img) ? img.GetString() ?? "" : "";

            var ports = new List<ContainerPort>();
            if (c.TryGetProperty("ports", out var portsEl) && portsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var p in portsEl.EnumerateArray())
                {
                    if (p.TryGetProperty("containerPort", out var cp) && cp.TryGetInt32(out var port)
                        && (!p.TryGetProperty("protocol", out var proto) || proto.GetString() is null or "TCP"))
                    {
                        var portName = p.TryGetProperty("name", out var pn) ? pn.GetString() : null;
                        ports.Add(new ContainerPort(port, portName));
                    }
                }
            }

            var existing = Containers.FirstOrDefault(x => x.Name == name);
            if (existing is null)
            {
                existing = new ContainerViewModel(name, image) { Role = role };
                Containers.Add(existing);
            }

            existing.Ports = ports;

            // Requests/limits give the usage numbers a scale to be read against.
            if (c.TryGetProperty("resources", out var resources) && resources.ValueKind == JsonValueKind.Object)
            {
                var (cpuRequest, memoryRequest) = ReadResourceList(resources, "requests");
                var (cpuLimit, memoryLimit) = ReadResourceList(resources, "limits");
                existing.CpuRequestNanocores = cpuRequest;
                existing.MemoryRequestBytes = memoryRequest;
                existing.CpuLimitNanocores = cpuLimit;
                existing.MemoryLimitBytes = memoryLimit;
            }

            if (statuses.TryGetValue(name, out var st))
            {
                existing.Ready = st.Ready;
                existing.RestartCount = st.Restarts;
                existing.State = st.State;
            }
        }
    }

    /// <summary>
    /// Identity of the container currently reflected in <see cref="EnvironmentVars"/>,
    /// so a watch tick that changed nothing about the env doesn't rebuild it.
    /// </summary>
    private (string Container, int SpecHash)? _environmentSignature;

    /// <summary>
    /// Rebuilds the Environment tab — but only when the selected container's env
    /// actually changed. This used to run on every watch tick and clear the
    /// collection unconditionally, so a value you had just revealed disappeared a few
    /// seconds later with no explanation, which is about the worst possible behaviour
    /// for a control whose whole job is "show me this once".
    /// </summary>
    private void RefreshEnvironment()
    {
        if (SelectedContainer is not { } container)
        {
            EnvironmentVars.Clear();
            EnvFromSources.Clear();
            _environmentSignature = null;
            return;
        }

        var raw = _row.Resource.Raw;
        if (!raw.TryGetProperty("spec", out var spec) || spec.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        // The container may be an init or ephemeral one — those carry env too, and
        // looking only in spec.containers left their Environment tab permanently blank.
        if (FindContainerSpec(spec, container.Name) is not { } containerSpec)
        {
            return;
        }

        var env = containerSpec.TryGetProperty("env", out var e) && e.ValueKind == JsonValueKind.Array ? e : default;
        var envFrom = containerSpec.TryGetProperty("envFrom", out var ef) && ef.ValueKind == JsonValueKind.Array ? ef : default;

        // The raw text of both blocks is the signature — a pod object that changed its
        // status (which is what a watch tick almost always is) hashes identically, and
        // the rebuild is skipped along with the revealed values it would have thrown away.
        var signature = (container.Name, HashCode.Combine(
            env.ValueKind == JsonValueKind.Array ? env.GetRawText() : "",
            envFrom.ValueKind == JsonValueKind.Array ? envFrom.GetRawText() : ""));
        if (_environmentSignature == signature)
        {
            return;
        }

        _environmentSignature = signature;
        EnvironmentVars.Clear();
        EnvFromSources.Clear();

        foreach (var item in Elements(env))
        {
            EnvironmentVars.Add(ParseEnvVar(item, _row.Resource.Raw));
        }

        foreach (var source in Elements(envFrom))
        {
            var prefix = source.TryGetProperty("prefix", out var p) ? p.GetString() : null;
            var prefixSuffix = string.IsNullOrEmpty(prefix) ? "" : $" (prefix \"{prefix}\")";
            var optional = source.TryGetProperty("optional", out var opt) && opt.ValueKind == JsonValueKind.True
                ? " · optional"
                : "";

            if (source.TryGetProperty("secretRef", out var sr) && sr.TryGetProperty("name", out var srName))
            {
                EnvFromSources.Add(new EnvFromSourceViewModel(
                    "Secret", srName.GetString() ?? "", $"All keys from Secret/{srName.GetString()}{prefixSuffix}{optional}"));
            }
            else if (source.TryGetProperty("configMapRef", out var cr) && cr.TryGetProperty("name", out var crName))
            {
                EnvFromSources.Add(new EnvFromSourceViewModel(
                    "ConfigMap", crName.GetString() ?? "", $"All keys from ConfigMap/{crName.GetString()}{prefixSuffix}{optional}"));
            }
        }

        // Fire-and-forget: the tab is already usable, and each row fills itself in as
        // its ConfigMap comes back. Guarded by the signature above, so a watch tick
        // that changed nothing doesn't re-issue these. Failures land on their own row
        // (RevealError), which is why nothing is observed here.
        _ = ResolveConfigMapValuesAsync();
    }

    /// <summary>Finds one container's spec across all three container arrays.</summary>
    private static JsonElement? FindContainerSpec(JsonElement spec, string name)
    {
        foreach (var arrayName in (string[])["containers", "initContainers", "ephemeralContainers"])
        {
            if (!spec.TryGetProperty(arrayName, out var array) || array.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var c in array.EnumerateArray())
            {
                if (c.TryGetProperty("name", out var n) && n.GetString() == name)
                {
                    return c;
                }
            }
        }

        return null;
    }

    /// <summary>Enumerating <c>default(JsonElement)</c> throws; a missing array is just empty.</summary>
    private static IEnumerable<JsonElement> Elements(JsonElement array)
    {
        if (array.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        foreach (var item in array.EnumerateArray())
        {
            yield return item;
        }
    }

    private static EnvVarViewModel ParseEnvVar(JsonElement e, JsonElement pod)
    {
        var name = e.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";

        if (e.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.String)
        {
            return new EnvVarViewModel(name, v.GetString(), null, null, null, null);
        }

        if (!e.TryGetProperty("valueFrom", out var valueFrom) || valueFrom.ValueKind != JsonValueKind.Object)
        {
            return new EnvVarViewModel(name, "", null, null, null, null);
        }

        if (valueFrom.TryGetProperty("secretKeyRef", out var skr))
        {
            var refName = skr.TryGetProperty("name", out var rn) ? rn.GetString() ?? "" : "";
            var key = skr.TryGetProperty("key", out var rk) ? rk.GetString() ?? "" : "";
            return new EnvVarViewModel(
                name, null, $"Secret/{refName} · key={key}{OptionalSuffix(skr)}", "Secret", refName, key)
            {
                IsOptionalReference = IsOptional(skr),
            };
        }

        if (valueFrom.TryGetProperty("configMapKeyRef", out var cmkr))
        {
            var refName = cmkr.TryGetProperty("name", out var rn) ? rn.GetString() ?? "" : "";
            var key = cmkr.TryGetProperty("key", out var rk) ? rk.GetString() ?? "" : "";
            return new EnvVarViewModel(
                name, null, $"ConfigMap/{refName} · key={key}{OptionalSuffix(cmkr)}", "ConfigMap", refName, key)
            {
                IsOptionalReference = IsOptional(cmkr),
            };
        }

        // fieldRef and resourceFieldRef resolve against the pod object we already hold,
        // so showing only the path was withholding an answer that was already in hand.
        // ("fieldRef: status.podIP" tells you nothing; the IP tells you everything.)
        if (valueFrom.TryGetProperty("fieldRef", out var fr) && fr.TryGetProperty("fieldPath", out var fp))
        {
            var path = fp.GetString() ?? "";
            var resolved = ResolveFieldPath(pod, path);
            return new EnvVarViewModel(name, resolved, $"fieldRef: {path}", null, null, null)
            {
                // Resolved from the object rather than typed into the spec — worth
                // saying, since it is not a literal even though it reads like one.
                IsDerivedValue = resolved is not null,
            };
        }

        if (valueFrom.TryGetProperty("resourceFieldRef", out var rfr) && rfr.TryGetProperty("resource", out var res))
        {
            var container = rfr.TryGetProperty("containerName", out var cn) ? cn.GetString() : null;
            var suffix = container is null ? "" : $" (container {container})";
            return new EnvVarViewModel(name, null, $"resourceFieldRef: {res.GetString()}{suffix}", null, null, null);
        }

        return new EnvVarViewModel(name, "", null, null, null, null);
    }

    private static bool IsOptional(JsonElement reference) =>
        reference.TryGetProperty("optional", out var optional) && optional.ValueKind == JsonValueKind.True;

    private static string OptionalSuffix(JsonElement reference) => IsOptional(reference) ? " · optional" : "";

    /// <summary>
    /// Walks a Downward-API <c>fieldPath</c> ("metadata.name", "status.podIP",
    /// "metadata.labels['app']") over the pod object. Only the dotted and
    /// bracket-quoted forms Kubernetes actually accepts here; anything else comes back
    /// null and the row keeps showing the path, which is what it did before.
    /// </summary>
    private static string? ResolveFieldPath(JsonElement pod, string path)
    {
        var current = pod;
        var index = 0;
        while (index < path.Length)
        {
            string segment;
            if (path[index] == '[')
            {
                var close = path.IndexOf(']', index);
                if (close < 0)
                {
                    return null;
                }

                segment = path[(index + 1)..close].Trim('\'', '"');
                index = close + 1;
                if (index < path.Length && path[index] == '.')
                {
                    index++;
                }
            }
            else
            {
                var next = path.IndexOfAny(['.', '['], index);
                segment = next < 0 ? path[index..] : path[index..next];
                index = next < 0 ? path.Length : next < path.Length && path[next] == '.' ? next + 1 : next;
            }

            if (segment.Length == 0
                || current.ValueKind != JsonValueKind.Object
                || !current.TryGetProperty(segment, out current))
            {
                return null;
            }
        }

        return current.ValueKind switch
        {
            JsonValueKind.String => current.GetString(),
            JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => current.GetRawText(),
            _ => null,
        };
    }

    /// <summary>
    /// The eye toggle on a Secret row. Once fetched the value is kept, so hiding and
    /// showing it again costs nothing and doesn't re-hit the API server — the button
    /// is a visibility control, which is what an eye icon promises.
    /// </summary>
    [RelayCommand]
    private async Task ToggleEnvVarAsync(EnvVarViewModel v)
    {
        if (v.RevealedValue is not null)
        {
            v.IsRevealed = !v.IsRevealed;
            return;
        }

        await RevealEnvVarAsync(v);
    }

    /// <summary>
    /// Resolves every <c>configMapKeyRef</c> row in the current list. ConfigMaps are
    /// ordinary configuration, so their values are on screen without being asked for;
    /// the fetches are sequential because the cache dedupes by object name and a
    /// container referencing eight keys of one ConfigMap should issue one GET, not
    /// eight parallel ones that all miss the cache together.
    /// </summary>
    private async Task ResolveConfigMapValuesAsync()
    {
        foreach (var v in EnvironmentVars.Where(v => v.SecretOrConfigMapKind == "ConfigMap").ToList())
        {
            await RevealEnvVarAsync(v);
        }
    }

    [RelayCommand]
    private async Task RevealEnvVarAsync(EnvVarViewModel v)
    {
        if (!v.CanReveal || v.SecretOrConfigMapName is not { } refName || v.Key is not { } key || v.SecretOrConfigMapKind is not { } kind)
        {
            return;
        }

        v.IsRevealing = true;
        v.RevealError = null;
        var cacheKey = $"{kind}/{refName}";
        try
        {
            if (!_secretConfigMapCache.TryGetValue(cacheKey, out var fetchTask))
            {
                var descriptor = kind == "Secret" ? ResourceDescriptor.Secrets : ResourceDescriptor.ConfigMaps;

                // On the demo cluster the referenced object comes out of the shipped
                // dataset instead of a GET. It still goes through the same cache and the
                // same decode below, so the eye toggle, the base64 decode and the
                // per-row "not found" all behave identically to the live path.
                fetchTask = _client is null
                    ? Task.FromResult(DemoData.ReadObject(kind, PodNamespace, refName))
                    : _client.ReadResourceAsync(descriptor, PodNamespace, refName);
                _secretConfigMapCache[cacheKey] = fetchTask;
            }

            var resource = await fetchTask;
            if (resource is null)
            {
                v.RevealError = $"{kind} \"{refName}\" not found.";
                return;
            }

            if (!resource.Raw.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object
                || !data.TryGetProperty(key, out var rawValue) || rawValue.ValueKind != JsonValueKind.String)
            {
                v.RevealError = $"Key \"{key}\" not found in {kind}/{refName}.";
                return;
            }

            v.RevealedValue = kind == "Secret" ? DecodeBase64(rawValue.GetString()!) : rawValue.GetString();
            v.IsRevealed = true;
        }
        catch (Exception ex)
        {
            // A stale cached failure (e.g. transient network error) shouldn't block a retry;
            // an RBAC 403 will keep failing the same way, which is the correct behavior.
            _secretConfigMapCache.Remove(cacheKey);
            v.RevealError = ex.Message;
        }
        finally
        {
            v.IsRevealing = false;
        }
    }

    private static string DecodeBase64(string base64)
    {
        try
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(base64));
        }
        catch (FormatException)
        {
            return "<invalid base64>";
        }
    }

    /// <summary>Reads spec.containers[].resources.{requests|limits} as (nanocores, bytes).</summary>
    private static (long? Cpu, long? Memory) ReadResourceList(JsonElement resources, string listName)
    {
        if (!resources.TryGetProperty(listName, out var list) || list.ValueKind != JsonValueKind.Object)
        {
            return (null, null);
        }

        var cpu = list.TryGetProperty("cpu", out var c) ? Quantity.ParseCpuNanocores(c.GetString()) : null;
        var memory = list.TryGetProperty("memory", out var m) ? Quantity.ParseBytes(m.GetString()) : null;
        return (cpu, memory);
    }

    private async Task RefreshEventsAsync()
    {
        if (_client is null)
        {
            LoadDemoEvents();
            return;
        }

        try
        {
            var events = await _client.GetEventsForAsync(_row.Resource);
            Events.Clear();
            foreach (var e in events)
            {
                Events.Add(new EventRowViewModel(e));
            }
        }
        catch (Exception)
        {
            // events are supplementary; a failure here shouldn't disrupt the rest of the tab
        }
    }

    [RelayCommand]
    private void RefreshEvents() => _ = RefreshEventsAsync();

    [RelayCommand]
    private Task OpenEventInvolvedObject(EventRowViewModel evt) =>
        evt.InvolvedObject is { } involved ? _openOwner(involved, evt.InvolvedObjectNamespace ?? PodNamespace) : Task.CompletedTask;

    // ------------------------------------------------------------------ logs
    //
    // Neither of the two log toggles is a Command, deliberately, and this is the one
    // note to read before touching them. `ToggleButton.IsChecked` is registered
    // two-way, and `ToggleButton.OnClick()` calls `Toggle()` *before*
    // `Button.OnClick()` invokes the `Command`. A ToggleButton wired with both a
    // two-way `IsChecked` binding and a toggling command therefore flips the property
    // twice per click and lands exactly where it started — a guaranteed no-op. That
    // is precisely what "Follow" and "Previous" did: Follow read IsFollowingLogs as
    // already true and called StopLogs(), and Previous started a live follow of the
    // current container instead of fetching the crashed instance's logs, which made
    // LoadPreviousLogs unreachable from the UI. The work lives in the generated
    // On<Property>Changed hooks instead; the view binds IsChecked and nothing else.

    /// <summary>
    /// Guards the two On<c>*</c>Changed hooks against this class's own writes.
    /// StartLogs/StopLogs set the flags to describe what they just did, and those
    /// writes must not re-enter the hook that called them.
    /// </summary>
    private bool _applyingLogState;

    /// <summary>
    /// Bumped by every start/stop. A stream's teardown only writes state when its
    /// generation is still current — otherwise a stream cancelled a moment ago
    /// clears the flag belonging to the one that replaced it, and the pane says
    /// "stopped" over a stream that is very much running.
    /// </summary>
    private int _logGeneration;

    /// <summary>What the running stream is reading, so a redundant restart is skipped.</summary>
    private (string Container, bool Previous, bool Follow)? _streaming;

    /// <summary>
    /// The container whose follow ended because it had never started (an unscheduled pod
    /// answers a follow request with an immediate 204 No Content; a scheduled one whose
    /// container is not up yet, with a 400 — see <see cref="WaitForStartAsync"/>). The next
    /// watch tick that shows it started starts the follow again, so a pane opened on a pod that is
    /// coming up does not sit on "has not started" after it has. Cleared by any start or
    /// stop, which is the reader choosing something else. It keeps the refused request's own
    /// Follow flag, because the retry asks again what the reader asked: a Follow-off range
    /// load refused this way is loaded as a range once the container runs, never turned into
    /// a live follow behind the reader's back (#331).
    /// </summary>
    private (string Container, bool Follow)? _followWhenStarted;

    /// <summary>
    /// Why the pane looks the way it does — the reason a stream ended, or null while
    /// one is healthy. Rendered next to the state line, because "no lines" and "no
    /// lines because the container has not started yet" need different next steps.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LogPlaceholder))]
    [NotifyPropertyChangedFor(nameof(HasLogPlaceholder))]
    [NotifyPropertyChangedFor(nameof(LogStatusNotice))]
    [NotifyPropertyChangedFor(nameof(HasLogStatusNotice))]
    private string? _logStatus;

    /// <summary>True when <see cref="LogStatus"/> is a failure rather than an ordinary end.</summary>
    [ObservableProperty]
    private bool _isLogStatusProblem;

    /// <summary>
    /// The explicit empty state for the log pane (UI rule 9). Five distinguishable
    /// situations used to render as the same blank card: nothing selected, connected
    /// but silent, stopped, the stream ended with a reason, and a filter that matched
    /// none of the buffered lines. The last one is the nastiest — a filter typo looks
    /// exactly like a container that went quiet — so it reports what it filtered out.
    /// </summary>
    public string? LogPlaceholder
    {
        get
        {
            if (LogLines.Count > 0)
            {
                return null;
            }

            if (SelectedContainer is null)
            {
                return "No container selected.";
            }

            if (_allLogLines.Count > 0)
            {
                var buffered = $"{_allLogLines.Count:N0} line{(_allLogLines.Count == 1 ? "" : "s")} buffered";
                if (IsLogFilterMode && LogSearchText.Length > 0)
                {
                    return Levels.IsFiltering
                        ? $"No lines match “{LogSearchText}” at the shown levels ({Levels.Label}) — {buffered}."
                        : $"No lines match “{LogSearchText}” — {buffered}.";
                }

                return Levels.IsFiltering
                    ? $"Every buffered line is at a hidden level — {buffered}. Levels shows them again."
                    : null;
            }

            if (_clearedLines is { } cleared)
            {
                var what = $"Cleared {cleared:N0} line{(cleared == 1 ? "" : "s")}";
                return LogStatus is { Length: > 0 } after
                    ? $"{what}. {after}"
                    : IsFollowingLogs
                        ? $"{what} — still following; new lines appear here."
                        : $"{what}. Nothing new arrives until Follow is pressed.";
            }

            if (LogStatus is { Length: > 0 } status)
            {
                return status;
            }

            if (_loadingLogRange)
            {
                return _logHeadersReady
                    ? $"Reading {SelectedLogRange.Label.ToLowerInvariant()} — waiting for opening log lines…"
                    : $"Waiting for log response ({SelectedLogRange.Label.ToLowerInvariant()})…";
            }

            if (_logHeadersReady && IsFollowingLogs)
            {
                return SelectedLogRange.WaitingForOutputMessage;
            }

            return IsShowingPreviousLogs
                ? $"Fetching the previous instance of {SelectedContainer.Name}…"
                : IsFollowingLogs
                    ? $"Connected to {SelectedContainer.Name} — waiting for output. The container hasn't logged anything yet."
                    : "Log streaming is stopped. Press Follow to start it.";
        }
    }

    public bool HasLogPlaceholder => LogPlaceholder is not null;

    /// <summary>
    /// The pane's state while it holds lines (#319): how the stream ended or that what is
    /// shown is a snapshot ("Selected range loaded — this is a snapshot.", "Previous logs
    /// loaded — …", "Stream ended — app exited."), and that lines were cleared. These used to
    /// be drawn only as <see cref="LogPlaceholder"/>, which a pane with lines does not show,
    /// so a snapshot over earlier lines looked exactly like a live tail (UI rules 9 and 18).
    /// Null while the buffer is empty, where the placeholder already says it, and while a
    /// healthy stream runs, where there is nothing to say.
    /// </summary>
    public string? LogStatusNotice => LogNotice.Compose(_allLogLines.Count, _clearedEarlier, LogStatus);

    public bool HasLogStatusNotice => LogStatusNotice is not null;

    partial void OnSelectedLogRangeChanged(LogRange value)
    {
        if (IsDemo || SelectedContainer is null)
        {
            return;
        }

        // Force a fresh request even when the same container remains selected.
        _streaming = null;
        if (IsShowingPreviousLogs)
        {
            LoadPreviousLogs();
        }
        else
        {
            StartLogs(IsFollowingLogs);
        }
    }

    partial void OnIsFollowingLogsChanged(bool value)
    {
        if (_applyingLogState)
        {
            return;
        }

        if (value)
        {
            StartLogs();
        }
        else
        {
            StopLogs("Log streaming is stopped. Press Follow to start it.", problem: false);
        }
    }

    partial void OnIsShowingPreviousLogsChanged(bool value)
    {
        if (_applyingLogState)
        {
            return;
        }

        if (value)
        {
            LoadPreviousLogs();
        }
        else
        {
            StartLogs();
        }
    }

    /// <summary>Writes a log flag without re-entering its own change hook.</summary>
    private void SetLogFlags(bool following, bool previous)
    {
        _applyingLogState = true;
        IsFollowingLogs = following;
        IsShowingPreviousLogs = previous;
        _applyingLogState = false;
        RaiseLogPlaceholder();
    }

    private void LoadPreviousLogs()
    {
        if (SelectedContainer is not { } container)
        {
            SetLogFlags(following: false, previous: false);
            return;
        }

        if (_streaming == (container.Name, true, false))
        {
            return;
        }

        var token = BeginLogStream(container.Name, previous: true, follow: false);
        SetLogFlags(following: false, previous: true);
        var generation = _logGeneration;

        if (_client is null)
        {
            _ = ReplayDemoLogsAsync(container.Name, previous: true, generation, token);
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await foreach (var line in _client.StreamPodLogsAsync(
                    PodNamespace, PodName, container.Name, follow: false,
                    tailLines: SelectedLogRange.TailLines, sinceSeconds: SelectedLogRange.SinceSeconds,
                    previous: true, timestamps: true,
                    responseReady: () => OnLogResponseReady(generation, token, follow: false),
                    cancellationToken: token))
                {
                    Enqueue(line);
                }

                await EndLogStreamAsync(generation, "Previous logs loaded — this is a snapshot, not a live stream.", problem: false);
            }
            catch (OperationCanceledException)
            {
                // normal on stop/close
            }
            catch (Exception ex) when (LogFollowRetry.IsNotFound(ex))
            {
                await NotFoundAsync(generation, ex, _client, token);
            }
            catch (Exception ex)
            {
                // The API server explains this one properly ("previous terminated
                // container \"app\" in pod \"x\" not found"), which is why Core stopped
                // using EnsureSuccessStatusCode — the sentence IS the diagnosis.
                await EndLogStreamAsync(generation, FirstLine(ex.Message), problem: true);
            }
        }, token);
    }

    private void StartLogs(bool follow = true)
    {
        if (SelectedContainer is not { } container)
        {
            SetLogFlags(following: false, previous: false);
            return;
        }

        if (_streaming == (container.Name, false, follow))
        {
            return;
        }

        var token = BeginLogStream(container.Name, previous: false, follow);
        SetLogFlags(following: follow, previous: false);
        var generation = _logGeneration;

        if (_client is null)
        {
            _ = ReplayDemoLogsAsync(container.Name, previous: false, generation, token);
            return;
        }

        // The run being followed, so a restart can be told apart from the same run still
        // going once the stream ends.
        var atStart = PodDetails.ContainerRunOf(_row.Resource.Raw, container.Name);
        var client = _client;

        _ = Task.Run(async () =>
        {
            try
            {
                var received = 0;
                await foreach (var line in client.StreamPodLogsAsync(
                    PodNamespace, PodName, container.Name, follow: follow,
                    tailLines: SelectedLogRange.TailLines, sinceSeconds: SelectedLogRange.SinceSeconds,
                    timestamps: true,
                    responseReady: () => OnLogResponseReady(generation, token, follow),
                    cancellationToken: token))
                {
                    received++;
                    Enqueue(line);
                }

                if (!follow)
                {
                    // An empty range is judged against the pod as the server has it now, not the
                    // row this pane holds, which goes stale while the list shows another kind (#441).
                    var podNow = received == 0 ? await ReadPodForVerdictAsync(client, token) : null;
                    await Dispatcher.UIThread.InvokeAsync(() => EndRangeLoad(generation, container.Name, atStart, podNow));
                    if (received == 0)
                    {
                        await WatchUntilStartedAsync(generation, container.Name, client, token);
                    }

                    return;
                }

                // A follow that returns cleanly is the container exiting — or a proxy, a
                // load balancer or the API server closing the connection. The pod says
                // which; the pane used to say "exited" for all of them.
                await EndLogStreamAsync(generation, LogStreamEnd.Checking(container.Name), problem: false);
                var (text, problem, notStarted) = await LogStreamEnd.ExplainAsync(
                    client, PodNamespace, PodName, container.Name, atStart, token);
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (generation != _logGeneration || _streaming is not null)
                    {
                        return;
                    }

                    LogStatus = text;
                    IsLogStatusProblem = problem;

                    // Picked up again by RefreshFromRow once the container runs — the
                    // multi-pod pane does the same for a pod that was pending.
                    _followWhenStarted = notStarted ? (container.Name, follow) : null;
                });
            }
            catch (OperationCanceledException)
            {
                // normal on stop/close
            }
            catch (Exception ex) when (LogFollowRetry.IsNotStartedRefusal(ex, atStart))
            {
                await WaitForStartAsync(generation, container.Name, follow, FirstLine(ex.Message), client, atStart, token);
            }
            catch (Exception ex) when (LogFollowRetry.IsNotFound(ex))
            {
                await NotFoundAsync(generation, ex, client, token);
            }
            catch (Exception ex)
            {
                await EndLogStreamAsync(generation, FirstLine(ex.Message), problem: true);
            }
        }, token);
    }

    /// <summary>
    /// A follow refused because the container has not started (#184, the 0.7.0 QA run's
    /// G-13). The pane keeps the API server's sentence ("container \"app\" in pod \"x\" is
    /// not available") as an ordinary wait rather than a failure, arms
    /// <see cref="_followWhenStarted"/> so the watch picks the container up once it runs, and
    /// reads the pod again in case the watch tick that would have done so came before the
    /// refusal did (#309's race, which this pane has too). It used to end there: a pod whose
    /// scheduling gate was released sat on "is not available (400 Bad Request)" while running.
    /// </summary>
    private async Task WaitForStartAsync(
        int generation, string container, bool follow, string refusal, ClusterClient client, ContainerRun? atStart,
        CancellationToken token)
    {
        await EndLogStreamAsync(generation, refusal, problem: true);
        await Dispatcher.UIThread.InvokeAsync(() => ArmFollowWhenStarted(generation, container, follow));

        ContainerRun? now;
        try
        {
            (_, _, _, now) = await LogStreamEnd.ExplainWithRunAsync(client, PodNamespace, PodName, container, atStart, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await Dispatcher.UIThread.InvokeAsync(() => FollowIfStarted(generation, container, atStart, now));
    }

    /// <summary>
    /// A log request answered 404 (#341), the rule the multi-pod pane follows too (#332,
    /// <see cref="WorkloadLogsTabViewModel.NotFoundVerdict"/>). A pod deleted while its logs
    /// are open, or replaced by a rollout, answers its follow with "the server could not find
    /// the requested resource", and the pane used to show that as a problem over lines that
    /// were simply the pod's last. So the pod is read once: gone or being deleted, and the
    /// pane says the pod was deleted and keeps its lines; still there, and the 404 is a
    /// failure, said as before.
    /// </summary>
    private async Task NotFoundAsync(int generation, Exception error, ClusterClient client, CancellationToken token)
    {
        DynamicResource? now;
        try
        {
            now = await client.ReadResourceAsync(ResourceDescriptor.Pods, PodNamespace, PodName, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception)
        {
            // The read failed too; the 404 is all the pane knows.
            await EndLogStreamAsync(generation, FirstLine(error.Message), problem: true);
            return;
        }

        await Dispatcher.UIThread.InvokeAsync(() => EndNotFound(generation, error, now));
    }

    /// <summary>
    /// The second half of <see cref="NotFoundAsync"/>, on the UI thread, given the pod as read
    /// after the 404. Internal so the view-model tests can deliver that read.
    /// </summary>
    internal void EndNotFound(int generation, Exception error, DynamicResource? podNow)
    {
        if (LogFollowRetry.IsPodGone(error, podNow))
        {
            // Said even when no line had arrived: "no lines in this range" would be a guess
            // about a pod the cluster has just said is gone.
            EndLogStream(generation, WorkloadLogsTabViewModel.PodDeletedMessage, problem: false, keepStatus: true);
        }
        else
        {
            EndLogStream(generation, FirstLine(error.Message), problem: true);
        }
    }

    /// <summary>
    /// The end of a range load (Follow off), on the UI thread. A pod that is not scheduled
    /// answers a range read as it answers a follow, with an empty 204 (ENG-45), so the read
    /// ends cleanly with no lines; it used to say "No lines in the last 5 minutes." and never
    /// look again, so the pane kept saying so after the pod was scheduled and logging (the
    /// 1.0 QA run's G-17). Read against the watched pod: a container that has not started is
    /// said as a wait and armed for <see cref="RefreshFromRow"/>, which loads the range again
    /// once it runs — as a range, Follow staying off (#331). A container that started while
    /// the request was in flight is asked again at once; it cannot loop, because that request
    /// starts from a started container. Internal so the view-model tests can deliver the end.
    /// </summary>
    /// <remarks>
    /// <paramref name="podNow"/> is the pod as read from the server once the range came back
    /// empty (null when no read was made, as in the demo, or the read failed). The pane follows
    /// its pod by name, and its row is only as fresh as the list that delivers it: a list moved
    /// to another kind updates nothing, so a pod deleted and recreated under the same name left
    /// the pane reading the old pod's started container, and the range ended "No lines in the
    /// last 5 minutes." for good (#441, the 1.1.0 QA run's G-17). So the read decides: gone, and
    /// the pane says the pod is gone and marks itself deleted; a new pod under the name, and the
    /// pane adopts it (<see cref="AdoptPodRead"/>) and forgets the old run.
    /// </remarks>
    internal void EndRangeLoad(int generation, string container, ContainerRun? atStart, PodRead? podNow = null)
    {
        if (generation != _logGeneration)
        {
            return;
        }

        FlushLogLines();
        if (_allLogLines.Count == 0)
        {
            switch (podNow is { } read ? AdoptPodRead(read) : PodReadOutcome.Unchanged)
            {
                case PodReadOutcome.Gone:
                    EndLogStream(generation, LogStreamEnd.Describe(container, atStart, null, podGone: true).Text,
                        problem: false, keepStatus: true);
                    return;
                case PodReadOutcome.Recreated:
                    // The run the request started from was the old pod's; the new pod's is unknown.
                    atStart = null;
                    break;
            }

            var pod = _row.Resource.Raw;
            if (LogStreamEnd.DescribePod(pod, container, atStart) is (var text, _, NotStarted: true))
            {
                EndLogStream(generation, text, problem: false, keepStatus: true);
                _followWhenStarted = (container, false);
                return;
            }

            if (LogFollowRetry.ShouldFollowAgain(atStart, PodDetails.ContainerRunOf(pod, container)))
            {
                _streaming = null;
                StartLogs(follow: false);
                return;
            }
        }

        EndLogStream(generation, "Selected range loaded — this is a snapshot.", problem: false);
    }

    /// <summary>
    /// The pod as read from the server after an empty range: <see cref="Pod"/> is null when the
    /// server has no pod by this name. A read that failed is no <see cref="PodRead"/> at all, and
    /// the pane falls back on its row.
    /// </summary>
    internal sealed record PodRead(DynamicResource? Pod);

    internal enum PodReadOutcome { Unchanged, Updated, Recreated, Gone }

    private async Task<PodRead?> ReadPodForVerdictAsync(ClusterClient client, CancellationToken token)
    {
        try
        {
            return new PodRead(await client.ReadResourceAsync(ResourceDescriptor.Pods, PodNamespace, PodName, token));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The row is all the pane knows; it is judged against as before.
            return null;
        }
    }

    /// <summary>
    /// Takes the pod as read into the pane's row when the row is behind on what matters here: a
    /// different pod under the same name (the pane follows the name), or a container started by
    /// the server's account and not yet by the row's. Never otherwise, so a read that lost a race
    /// with the watch cannot set a live row back. Updating the row is what the watch would have
    /// done, and <see cref="RefreshFromRow"/> runs from it, which starts an armed wait.
    /// </summary>
    internal PodReadOutcome AdoptPodRead(PodRead read)
    {
        if (read.Pod is not { } pod)
        {
            IsDeleted = true;
            return PodReadOutcome.Gone;
        }

        var current = _row.Resource;
        if (pod.Uid is { Length: > 0 } uid && !string.Equals(uid, current.Uid, StringComparison.Ordinal))
        {
            _row.Update(pod);
            IsDeleted = false;
            return PodReadOutcome.Recreated;
        }

        var container = _followWhenStarted?.Container ?? SelectedContainer?.Name;
        if (container is not null
            && !LogFollowRetry.HasStarted(PodDetails.ContainerRunOf(current.Raw, container))
            && LogFollowRetry.HasStarted(PodDetails.ContainerRunOf(pod.Raw, container)))
        {
            _row.Update(pod);
            return PodReadOutcome.Updated;
        }

        return PodReadOutcome.Unchanged;
    }

    /// <summary>
    /// While an empty range waits for its container to start, watches this one pod (a selector
    /// watch, <c>fieldSelector=metadata.name=…</c> in its namespace) and hands each event to
    /// <see cref="ApplyWatchedPod"/>. The list's tick through <see cref="RefreshFromRow"/> only
    /// reaches the pane while the list shows pods, and a row no list updates any more is how an
    /// empty range waited for good (#441). The watch reconnects as every watch does (resume from
    /// the last resourceVersion, relist on 410) and ends with the wait: the container started
    /// (<see cref="StartLogs"/> opens a new generation, which cancels <paramref name="token"/>),
    /// the reader moved on, or the pane closed (<see cref="StopLogs"/> cancels it too).
    /// </summary>
    private async Task WatchUntilStartedAsync(int generation, string container, ClusterClient client, CancellationToken token)
    {
        try
        {
            await foreach (var change in client.WatchResourceAsync(
                               ResourceDescriptor.Pods, PodNamespace, cancellationToken: token,
                               fieldSelector: $"metadata.name={PodName}"))
            {
                if (!await Dispatcher.UIThread.InvokeAsync(() => ApplyWatchedPod(generation, container, change)))
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The wait ended: the range started again, the reader moved on or the pane closed.
        }
        catch (Exception)
        {
            // The watch could not be opened at all (a 403 on watch, say): the list's tick is
            // still there, as it was before this watch existed.
        }
    }

    internal bool IsWaitingForStart(int generation, string container) =>
        generation == _logGeneration && _streaming is null && _followWhenStarted?.Container == container;

    /// <summary>
    /// One event of <see cref="WatchUntilStartedAsync"/>, on the UI thread; false ends the watch.
    /// A Deleted says the pod is gone but keeps watching, since a pod recreated under the name
    /// arrives as an Added, which the pane adopts like any newer state of its pod. Internal so the
    /// view-model tests can deliver the events.
    /// </summary>
    internal bool ApplyWatchedPod(int generation, string container, ResourceEvent<DynamicResource> change)
    {
        if (!IsWaitingForStart(generation, container))
        {
            return false;
        }

        switch (change.Type)
        {
            case ResourceEventType.Deleted:
                AdoptPodRead(new PodRead(null));
                LogStatus = LogStreamEnd.Describe(container, null, null, podGone: true).Text;
                IsLogStatusProblem = false;
                break;
            case ResourceEventType.Added or ResourceEventType.Modified when change.Resource is { } pod:
                if (AdoptPodRead(new PodRead(pod)) is PodReadOutcome.Recreated or PodReadOutcome.Updated)
                {
                    // What the list's tick would have run. The row's PropertyChanged posts it too,
                    // and that second run finds the range already started and does nothing.
                    RefreshFromRow();
                }

                break;
        }

        return IsWaitingForStart(generation, container);
    }

    /// <summary>
    /// After a not-started refusal: the status is a wait, not a problem, and the container is
    /// followed once a watch tick shows it has started (<see cref="LogFollowRetry.HasStarted"/>).
    /// </summary>
    internal int LogGeneration => _logGeneration;

    internal void ArmFollowWhenStarted(int generation, string container, bool follow = true)
    {
        if (generation != _logGeneration || _streaming is not null)
        {
            return;
        }

        IsLogStatusProblem = false;
        _followWhenStarted = (container, follow);
    }

    /// <summary>
    /// The pod as read after a refusal: follows again when the container has started since
    /// the refused request, unless the reader or a watch tick has moved the pane on already.
    /// Internal so the view-model tests can deliver the read after the last watch tick.
    /// </summary>
    internal bool FollowIfStarted(int generation, string container, ContainerRun? atStart, ContainerRun? now)
    {
        if (generation != _logGeneration
            || _streaming is not null
            || _followWhenStarted is not { } waiting
            || waiting.Container != container
            || !LogFollowRetry.ShouldFollowAgain(atStart, now))
        {
            return false;
        }

        StartLogs(waiting.Follow);
        return true;
    }

    /// <summary>
    /// The demo cluster's stand-in for a log stream: canned lines fed one at a time
    /// through the same <see cref="Enqueue"/> the socket pump uses, so batching,
    /// trimming, filtering, the timestamp toggle, auto-scroll and every placeholder
    /// state are the real ones — only the source of the bytes differs. A stream that
    /// arrived fully-formed would demonstrate none of that.
    ///
    /// It ends with a stated reason rather than going quiet, because a demo pane that
    /// simply stops is indistinguishable from one that broke.
    /// </summary>
    private async Task ReplayDemoLogsAsync(string container, bool previous, int generation, CancellationToken token)
    {
        var lines = previous ? DemoLogs.Previous(PodName, container) : DemoLogs.For(PodName, container);
        if (lines is null)
        {
            // Exactly what the API server says when a container has never restarted —
            // Previous has to be honest about that here too, or the demo teaches the
            // wrong thing about the most important CrashLoopBackOff gesture in the app.
            await EndLogStreamAsync(
                generation,
                $"previous terminated container \"{container}\" in pod \"{PodName}\" not found",
                problem: true);
            return;
        }

        try
        {
            foreach (var line in lines)
            {
                await Task.Delay(DemoLogs.Interval, token);

                // The delay can finish and queue this continuation just before the stream is
                // restarted (container switched, Follow toggled, a range picked), which cancels
                // the token and clears the buffer; enqueued anyway, the old stream's line landed
                // in the new one's buffer. The multi-pod pane drops cancelled replays the same way.
                token.ThrowIfCancellationRequested();
                Enqueue(line);
            }
        }
        catch (OperationCanceledException)
        {
            return; // container switched, Follow turned off, or the tab closed
        }

        // A stream with no lines is a container that never ran, and it is said from the pod
        // the way a real cluster's ending is (LogStreamEnd), so the demo cannot teach a
        // different sentence for the same state (ENG-45).
        await EndLogStreamAsync(
            generation,
            previous
                ? "Previous logs loaded — this is a snapshot, not a live stream."
                : lines.Count == 0
                    ? LogStreamEnd.DescribePod(_row.Resource.Raw, container, atStart: null).Text
                    : "Demo cluster: the sample stream has finished. A real cluster would keep following.",
            problem: false);
    }

    /// <summary>Cancels whatever is running, clears the buffer and opens a new generation.</summary>
    private CancellationToken BeginLogStream(string container, bool previous, bool follow)
    {
        _logCts?.Cancel();
        _logCts?.Dispose();
        _logCts = new CancellationTokenSource();
        _logGeneration++;
        _streaming = (container, previous, follow);
        _loadingLogRange = true;
        _logHeadersReady = false;
        _clearedLines = null;
        _followWhenStarted = null;
        LogStatus = null;
        IsLogStatusProblem = false;
        ClearLogBuffer();
        StartLogFlushTimer();
        return _logCts.Token;
    }

    private void OnLogResponseReady(int generation, CancellationToken token, bool follow) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (token.IsCancellationRequested || generation != _logGeneration || _streaming is null) return;
            _logHeadersReady = true;
            // A finite snapshot has answered, but only its EOF can prove it is empty.
            if (follow) _ = ShowQuietRangeAfterResponseAsync(generation, token);
            RaiseLogPlaceholder();
        });

    private async Task ShowQuietRangeAfterResponseAsync(int generation, CancellationToken token)
    {
        try
        {
            // Wait for the opening body burst, but never start this timer before HTTP
            // headers. A slow API cannot become a false "empty range" by elapsed time.
            await Task.Delay(200, token);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (token.IsCancellationRequested || generation != _logGeneration || _allLogLines.Count > 0) return;
                _loadingLogRange = false;
                RaiseLogPlaceholder();
            });
        }
        catch (OperationCanceledException) { }
    }

    private async Task EndLogStreamAsync(int generation, string status, bool problem) =>
        await Dispatcher.UIThread.InvokeAsync(() => EndLogStream(generation, status, problem));

    private void EndLogStream(int generation, string status, bool problem, bool keepStatus = false)
    {
        if (generation != _logGeneration)
        {
            return;
        }

        FlushLogLines();
        StopLogFlushTimer();
        _streaming = null;
        _loadingLogRange = false;
        LogStatus = !keepStatus && !IsDemo && !problem && _allLogLines.Count == 0
            ? SelectedLogRange.EmptyMessage
            : status;
        IsLogStatusProblem = problem;
        SetLogFlags(following: false, previous: IsShowingPreviousLogs);
    }

    private void StopLogs(string? status = null, bool problem = false)
    {
        _logCts?.Cancel();
        _logCts?.Dispose();
        _logCts = null;
        _logGeneration++;
        _streaming = null;
        _followWhenStarted = null;
        _loadingLogRange = false;
        _logHeadersReady = false;
        StopLogFlushTimer();
        FlushLogLines();
        LogStatus = status;
        IsLogStatusProblem = problem;
        SetLogFlags(following: false, previous: false);
    }

    private void ClearLogBuffer()
    {
        _clearedEarlier = null;
        lock (_pendingLogLock)
        {
            _pendingLogLines.Clear();
        }

        _allLogLines.Clear();
        Projection.Rebuild(_allLogLines);
        TrimNotice = null;
        UpdateLogFind(newQuery: false);
        ClearLogsCommand.NotifyCanExecuteChanged();
        RaiseLogPlaceholder();
    }

    /// <summary>
    /// Empties the pane and keeps the stream (FEAT-40). "Clear, then watch what happens
    /// next" used to mean stopping and restarting the stream, which lost the follow and
    /// fetched the tail all over again — so the lines being cleared came straight back.
    /// Lines that arrived but were not drawn yet go too: they are part of "everything so
    /// far". Copy and Download then write only what arrived after the clear, which is
    /// what the pane shows.
    /// </summary>
    [RelayCommand(CanExecute = nameof(HasBufferedLogLines))]
    private void ClearLogs()
    {
        int pending;
        lock (_pendingLogLock)
        {
            pending = _pendingLogLines.Count;
        }

        var cleared = _allLogLines.Count + pending;
        ClearLogBuffer();
        _clearedLines = cleared;
        RaiseLogPlaceholder();
    }

    private bool HasBufferedLogLines => _allLogLines.Count > 0;

    // --- throughput -----------------------------------------------------------
    //
    // The pump used to await one dispatcher call per line and then remove the oldest
    // line from the bound collection with an O(n) Remove(item) — a linear scan of
    // 4000 items plus a collection-changed notification, per line. A pod logging a
    // few hundred lines a second locked the UI. Now the pump only takes a lock and
    // appends a string; folding into the view models, filtering and trimming all
    // happen once per tick on the UI thread, in bulk.

    private static readonly TimeSpan LogFlushInterval = TimeSpan.FromMilliseconds(100);

    private readonly List<string> _pendingLogLines = [];
    private readonly Lock _pendingLogLock = new();
    private DispatcherTimer? _logFlushTimer;

    // Enqueue and FlushLogLines are internal for the reason WorkloadLogsTabViewModel's
    // twins are: the view-model tests push lines through the two methods the socket pump
    // and the flush timer call, rather than through a copy of them.
    internal void Enqueue(string rawLine)
    {
        lock (_pendingLogLock)
        {
            _pendingLogLines.Add(rawLine);
        }
    }

    private void StartLogFlushTimer()
    {
        _logFlushTimer ??= CreateLogFlushTimer();
        _logFlushTimer.Start();
    }

    private void StopLogFlushTimer() => _logFlushTimer?.Stop();

    private DispatcherTimer CreateLogFlushTimer()
    {
        var timer = new DispatcherTimer { Interval = LogFlushInterval };
        timer.Tick += (_, _) => FlushLogLines();
        return timer;
    }

    internal void FlushLogLines()
    {
        string[] raw;
        lock (_pendingLogLock)
        {
            if (_pendingLogLines.Count == 0)
            {
                return;
            }

            raw = [.. _pendingLogLines];
            _pendingLogLines.Clear();
        }

        // "Everything" against a container with a long history delivers far more in one tick
        // than the buffer keeps. Only the last _maxLogLines of it can survive the trim, so the
        // rest is dropped here instead of parsed, shown and trimmed straight back out.
        var skip = Math.Max(0, raw.Length - _maxLogLines);
        var previous = skip == 0 && _allLogLines.Count > 0 ? _allLogLines[^1] : null;
        var built = new List<LogLineViewModel>(raw.Length - skip);
        for (var i = skip; i < raw.Length; i++)
        {
            var line = new LogLineViewModel(raw[i], ShowLogTimestamps, utcTimestamp: UseUtcTimestamps);
            line.InheritFrom(previous);
            built.Add(line);
            previous = line;
        }

        _loadingLogRange = false;
        _clearedEarlier = _clearedLines ?? _clearedEarlier;
        _clearedLines = null;

        // Trim before appending, so neither the buffer nor the rendered list ever holds more
        // than the cap, and the new lines reach the view as one notification.
        TrimLogBuffer(incoming: built.Count, batchTrimmed: skip > 0);
        _allLogLines.AddRange(built);
        Projection.AppendRange(built);
        UpdateLogFind(newQuery: false);
        ClearLogsCommand.NotifyCanExecuteChanged();
        RaiseLogPlaceholder();
    }

    /// <summary>
    /// Drops the oldest lines once past the cap, in one RemoveRange rather than a
    /// scan-and-remove per line. The visible collection is trimmed from the front by
    /// index for the same reason — the dropped lines are always the oldest, so their
    /// position is known and there is nothing to search for.
    /// </summary>
    private void TrimLogBuffer(int incoming, bool batchTrimmed)
    {
        var excess = Math.Min(_allLogLines.Count, _allLogLines.Count + incoming - _maxLogLines);
        if (excess <= 0 && !batchTrimmed)
        {
            return;
        }

        TrimNotice = $"Older lines were trimmed at the { _maxLogLines:N0}-line scrollback limit.";
        if (excess <= 0)
        {
            return;
        }

        var dropped = _allLogLines.GetRange(0, excess);
        _allLogLines.RemoveRange(0, excess);
        Projection.TrimFront(dropped);
    }

    private void RaiseLogPlaceholder()
    {
        OnPropertyChanged(nameof(LogPlaceholder));
        OnPropertyChanged(nameof(HasLogPlaceholder));
        OnPropertyChanged(nameof(LogStatusNotice));
        OnPropertyChanged(nameof(HasLogStatusNotice));
    }

    // The level filter always applies; the search narrows only in filter mode, where each
    // match keeps LogContextLines of context — in find mode every line stays and the
    // matches are highlighted instead. See LogProjection.
    partial void OnLogSearchTextChanged(string value) => RecompileLogQuery();

    partial void OnIsLogRegexChanged(bool value) => RecompileLogQuery();

    partial void OnIsLogMatchCaseChanged(bool value) => RecompileLogQuery();

    partial void OnLogContextLinesChanged(int value)
    {
        if (IsLogFilterMode && LogQuery is not null)
        {
            ApplyLogFilter();
        }
    }

    private void RecompileLogQuery()
    {
        var before = LogQuery;
        LogQuery = LogQuery.Create(LogSearchText, IsLogRegex, IsLogMatchCase, out var error);
        LogSearchError = error;
        if (LogSearch.ChangesShownLines(IsLogFilterMode, before, LogQuery))
        {
            ApplyLogFilter();
        }

        UpdateLogFind(newQuery: true);
        RaiseLogPlaceholder();
    }

    partial void OnIsLogFilterModeChanged(bool value)
    {
        ApplyLogFilter();
        UpdateLogFind(newQuery: true);
    }

    private void ApplyLogFilter()
    {
        Projection.Query = LogQuery;
        Projection.FilterMode = IsLogFilterMode;
        Projection.Context = LogContextLines;
        Projection.Rebuild(_allLogLines);

        UpdateLogFind(newQuery: false);
        RaiseLogPlaceholder();
    }

    /// <summary>
    /// Re-reads the search's matches after the shown lines changed. In filter mode every
    /// shown line matches already, so there is nothing to step through and the counter is
    /// a count; in find mode it is the match position.
    /// </summary>
    private void UpdateLogFind(bool newQuery)
    {
        string summary;
        if (IsLogFilterMode || LogQuery is not { HasInclude: true })
        {
            _find.Clear();
            summary = LogSearch.FilterSummary(LogSearchText, LogSearchError, LogQuery, LogLines);
        }
        else
        {
            _find.Update(LogLines, LogQuery, newQuery);
            summary = _find.Summary(LogSearchText);
        }

        LogSearchSummary = LogSearch.WithHidden(summary, Projection.Excluded);

        CurrentLogMatch = _find.Current;
        FindNextLogMatchCommand.NotifyCanExecuteChanged();
        FindPreviousLogMatchCommand.NotifyCanExecuteChanged();
        Problems.Update(LogLines);
    }

    private bool HasLogMatches => _find.Count > 0;

    /// <summary>
    /// A filtered line, double-clicked: the filter comes off and the pane lands on that line
    /// in the full log, as the current match when it is one, with the cursor on it either
    /// way — klogg's two panes and Kibana's "surrounding documents" in one gesture. The
    /// query stays, so every other match is still highlighted around it.
    /// </summary>
    public void RevealLine(LogLineViewModel line)
    {
        if (!IsLogFilterMode)
        {
            return;
        }

        IsLogFilterMode = false;
        if (_find.Select(line))
        {
            CurrentLogMatch = _find.Current;
            LogSearchSummary = LogSearch.WithHidden(_find.Summary(LogSearchText), Projection.Excluded);
        }

        Problems.Point(line);
    }

    /// <summary>The next (later) match — Enter in the search box.</summary>
    [RelayCommand(CanExecute = nameof(HasLogMatches))]
    private void FindNextLogMatch()
    {
        _find.Next();
        CurrentLogMatch = _find.Current;
        LogSearchSummary = LogSearch.WithHidden(_find.Summary(LogSearchText), Projection.Excluded);
    }

    /// <summary>The previous (earlier) match — Shift+Enter in the search box.</summary>
    [RelayCommand(CanExecute = nameof(HasLogMatches))]
    private void FindPreviousLogMatch()
    {
        _find.Previous();
        CurrentLogMatch = _find.Current;
        LogSearchSummary = LogSearch.WithHidden(_find.Summary(LogSearchText), Projection.Excluded);
    }

    /// <summary>Applies the saved display toggles without writing them straight back.</summary>
    private void RestoreDisplayPreferences()
    {
        var settings = App.LoadSettings();
        _restoringDisplayPreferences = true;
        ShowLogTimestamps = settings.LogShowTimestamps;
        WrapLogLines = settings.LogWrapLines;
        UseUtcTimestamps = settings.LogTimestampsUtc;
        _restoringDisplayPreferences = false;
    }

    partial void OnShowLogTimestampsChanged(bool value)
    {
        foreach (var line in _allLogLines)
        {
            line.ShowTimestamp = value;
        }

        if (!_restoringDisplayPreferences)
        {
            App.Update(s => s with { LogShowTimestamps = value });
        }
    }

    partial void OnWrapLogLinesChanged(bool value)
    {
        if (!_restoringDisplayPreferences)
        {
            App.Update(s => s with { LogWrapLines = value });
        }
    }

    partial void OnUseUtcTimestampsChanged(bool value)
    {
        foreach (var line in _allLogLines)
        {
            line.UtcTimestamp = value;
        }

        if (!_restoringDisplayPreferences)
        {
            App.Update(s => s with { LogTimestampsUtc = value });
        }
    }

    /// <summary>The UTC chip's tooltip, which names the local offset — see <see cref="LogLineViewModel.ZoneTooltip"/>.</summary>
    public string TimestampZoneTooltip => LogLineViewModel.ZoneTooltip;

    /// <summary>Parser/HTTP messages can run to several lines; an inline notice gets the first.</summary>
    private static string FirstLine(string message)
    {
        var end = message.IndexOfAny(['\r', '\n']);
        return end < 0 ? message : message[..end];
    }

    [RelayCommand]
    private async Task CopyLogsAsync()
    {
        var window = GetMainWindow();
        if (window?.Clipboard is not { } clipboard)
        {
            return;
        }

        await clipboard.SetTextAsync(VisibleLogText());
    }

    /// <summary>
    /// What Copy and Download write: the raw server lines, timestamps included,
    /// regardless of the display toggle. Both used to write <c>DisplayText</c>, so a
    /// log saved with timestamps switched off had none — and a log pasted into an
    /// incident ticket without timestamps is close to useless. The filter still
    /// applies, because "copy visible logs" is what the buttons say.
    /// </summary>
    private string VisibleLogText() => string.Join(Environment.NewLine, LogLines.Select(l => l.RawLine));

    [RelayCommand]
    private async Task DownloadLogsAsync()
    {
        var window = GetMainWindow();
        if (window?.StorageProvider is not { } storage)
        {
            return;
        }

        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save pod logs",
            SuggestedFileName = $"{PodName}-{SelectedContainer?.Name ?? "pod"}.log",
            FileTypeChoices = [new FilePickerFileType("Log file") { Patterns = ["*.log"] }],
        });

        if (file is null)
        {
            return;
        }

        await using var stream = await file.OpenWriteAsync();
        await using var writer = new StreamWriter(stream);
        await writer.WriteAsync(VisibleLogText());
    }

    private static Window? GetMainWindow() => MainWindowAccess.Current;

    /// <summary>
    /// Both buttons need a container. Without a CanExecute they were enabled with
    /// nothing selected and silently did nothing when pressed, which reads as the app
    /// being broken rather than as a missing selection (CLAUDE.md UI rule 9's last
    /// clause: a command that cannot run must be disabled, never a silent no-op).
    /// </summary>
    private bool HasSelectedContainer => SelectedContainer is not null;

    /// <summary>
    /// Exec and port-forward both need a real cluster behind them. Gated rather than
    /// left enabled-and-inert, so the demo cluster's container strip says what it can
    /// and cannot do before anything is clicked (UI rule 9's last clause).
    /// </summary>
    private bool CanReachContainer => SelectedContainer is not null && _client is not null;

    /// <summary>Exec opens a shell, which can change anything the container reaches, so not on a read-only cluster (#464).</summary>
    private bool CanExecContainer => CanReachContainer && !IsReadOnly;

    /// <summary>The Exec button's tooltip: why it is off on a read-only or demo cluster, what it does otherwise.</summary>
    public string ExecButtonTip => IsReadOnly
        ? ClusterTabViewModel.ReadOnlyTip
        : IsDemo
        ? "Exec isn't available in the demo cluster — there is no container to run a shell in."
        : "Exec into selected container";

    /// <inheritdoc />
    protected override void OnReadOnlyChanged()
    {
        OnPropertyChanged(nameof(ExecButtonTip));
        ExecCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanExecContainer))]
    private void Exec()
    {
        if (SelectedContainer is not { } container)
        {
            return;
        }

        _openTab(new ExecTabViewModel(_client, PodNamespace, PodName, container.Name));
    }

    [RelayCommand(CanExecute = nameof(CanReachContainer))]
    private void PortForward()
    {
        if (SelectedContainer is not { } container)
        {
            return;
        }

        // The pod's own declared ports, not a hardcoded 8080 — see PortForwardTabViewModel.
        _openTab(new PortForwardTabViewModel(_client, PodNamespace, PodName, container.Ports));
    }

    [RelayCommand]
    private Task OpenOwner(OwnerRef owner) => _openOwner(owner, PodNamespace);

    /// <summary>
    /// Opens the Secret/ConfigMap behind an <c>envFrom</c> entry. Routed through the
    /// same OwnerRef resolve-and-open path owner chips and event navigation already
    /// use — it takes a kind and a name, which is exactly what an envFrom source is.
    /// </summary>
    [RelayCommand]
    private Task OpenEnvFromSource(EnvFromSourceViewModel source) =>
        _openOwner(new OwnerRef("v1", source.Kind, source.Name, Uid: null, Controller: false), PodNamespace);

    /// <summary>
    /// Opens the Secret/ConfigMap a single <c>secretKeyRef</c>/<c>configMapKeyRef</c> row
    /// names (FEAT-45) — the same way through the <c>envFrom</c> lines already had. A
    /// Secret opens in the YAML editor, where its values stay base64 and masked behind that
    /// editor's own reveal, so opening it is not a way round the row's eye.
    /// </summary>
    [RelayCommand]
    private Task OpenEnvVarSource(EnvVarViewModel variable) =>
        variable is { SecretOrConfigMapKind: { } kind, SecretOrConfigMapName: { Length: > 0 } name }
            ? _openOwner(new OwnerRef("v1", kind, name, Uid: null, Controller: false), PodNamespace)
            : Task.CompletedTask;

    public override async Task OnClosingAsync()
    {
        _row.PropertyChanged -= OnRowChanged;
        StopLogs();
        await _metricsCts.CancelAsync();
        _metricsCts.Dispose();
    }
}

/// <summary>
/// One pod condition with its dot colour. The mapping is here rather than on
/// <see cref="PodCondition"/> because <c>ResourceHealth</c>'s vocabulary is the App
/// layer's and Core may not know it — the same split <c>NodeConditionViewModel</c> uses.
/// </summary>
public sealed class PodConditionViewModel
{
    public PodConditionViewModel(PodCondition condition, DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(condition);

        Condition = condition;
        Age = ConditionSince.Age(condition.LastTransition, now ?? AppClock.UtcNow);
        AgeTooltip = ConditionSince.Tooltip(condition.LastTransition);

        // Three outcomes, not two. A condition type this app does not classify, and one
        // whose status is Unknown, both render grey: claiming a readiness gate nobody has
        // heard of is "fine" is a false reassurance to the one person who is reading this
        // pane precisely because something is not.
        Health = condition.IsProblem switch
        {
            true => ResourceHealth.Error,
            false => ResourceHealth.Ok,
            null => ResourceHealth.Idle,
        };
    }

    public PodCondition Condition { get; }

    /// <summary>How long ago the condition last changed ("6d"; ConditionSince), empty when unknown.</summary>
    public string Age { get; }

    /// <summary>The exact instant of that change, or null when the server sent none.</summary>
    public string? AgeTooltip { get; }

    public string Type => Condition.Type;

    public string Status => Condition.Status;

    /// <summary>The reason and message together — the message alone is often empty, and the reason alone is a token.</summary>
    public string Message => Condition switch
    {
        { Message.Length: > 0, Reason.Length: > 0 } => $"{Condition.Reason} — {Condition.Message}",
        { Message.Length: > 0 } => Condition.Message,
        _ => Condition.Reason,
    };

    public string Health { get; }
}

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KubeNimbus.App.Demo;
using KubeNimbus.Core;

namespace KubeNimbus.App.ViewModels;

/// <summary>
/// Node detail: the conditions and taints the node reports about itself, the machine
/// behind it, how much of it the scheduler has already promised away (allocatable vs
/// requested), how much of it is actually in use, the pods that are on it, and what the
/// kubelet and the node controller have said about it.
/// </summary>
/// <remarks>
/// <para>
/// It tracks the same <see cref="ResourceRowViewModel"/> the live list holds, exactly as
/// <see cref="PodDetailTabViewModel"/> does, so the cordon state, the conditions and the
/// taints follow the node's own watch with no second stream. The pods on the node are a
/// watch of their own, field-selected on <c>spec.nodeName</c> (ENG-24): a pod scheduled
/// here or evicted from here appears or leaves as it happens — which is the whole point
/// of having the pane open during a drain — and the allocatable-vs-requested arithmetic
/// follows it.
/// </para>
/// <para>
/// The mutating half (cordon / uncordon / drain) is deliberately <em>not</em> here: it
/// lands on the cluster tab's shared confirm strip like every other mutating action
/// (UI rule 17), so there is one implementation of "ask first", one place a drain can be
/// running, and no new always-visible control in a pane that already has a full chrome
/// row (UI rules 1 and 10).
/// </para>
/// <para>
/// The one exception is the node shell (FEAT-27), and it is not a mutation this pane makes: it
/// hands <c>kubectl debug node/</c> to the machine's own terminal, so its control is a single
/// icon on the chrome row and its outcome an InfoBar under it while there is one to report.
/// </para>
/// </remarks>
public sealed partial class NodeDetailTabViewModel : InspectorTabViewModelBase, ILiveRowTab
{
    /// <summary>Null on the demo cluster — see <see cref="InspectorTabViewModelBase.IsDemo"/>.</summary>
    private readonly ClusterClient? _client;
    private ResourceRowViewModel _row;
    private readonly Func<OwnerRef, string?, Task>? _openPod;
    private readonly OpenNamedLogs? _openLogs;
    private readonly CancellationTokenSource _cts = new();

    public const int OverviewTabIndex = 0;

    public const int PodsTabIndex = 1;

    public const int EventsTabIndex = 2;

    public const int UsageTabIndex = 3;

    private static TimeSpan MetricsPollInterval =>
        TimeSpan.FromSeconds(App.LoadSettings().MetricsPollSeconds);

    public NodeDetailTabViewModel(
        ClusterClient? client,
        ResourceRowViewModel row,
        ResourceDescriptor? podDescriptor = null,
        Func<OwnerRef, string?, Task>? openPod = null,
        string clusterName = "",
        OpenNamedLogs? openLogs = null)
        : base(
            clusterName.Length == 0 ? $"Node/{row.Name}" : $"Node/{row.Name} · {clusterName}",
            isDemo: client is null)
    {
        ArgumentNullException.ThrowIfNull(row);

        _client = client;
        _row = row;
        _openPod = openPod;
        _openLogs = openLogs;
        NodeName = row.Name;
        ClusterName = clusterName;
        Key = KeyFor(clusterName, row.Name);

        _row.PropertyChanged += OnRowChanged;
        RefreshFromRow();
        SeedUsageFromRow();
        if (client is null)
        {
            LoadDemoPods();
        }
        else
        {
            // The catalog's own Pod descriptor when it has been read, the well-known one
            // otherwise: pods are core/v1 on every server, and the old fallback here was
            // the demo dataset, which on a real cluster is a list of pods that do not exist.
            _podsWatch = Task.Run(() => WatchPodsAsync(client, podDescriptor ?? ResourceDescriptor.Pods, _cts.Token));
        }

        _ = RefreshEventsAsync();

        if (client is null)
        {
            // The demo list has already replayed a window of polls onto this row, which
            // SeedUsageFromRow copied. A node detail opened with no such history (a
            // screenshot fixture that skipped the list) gets the same replay here, through
            // the same ApplyMetrics a real poll lands on (demo rule 4).
            if (!HasUsageSamples)
            {
                DemoUsage.SeedNode(this);
            }
        }
        else
        {
            _ = Task.Run(() => PollMetricsAsync(client, _cts.Token), _cts.Token);
        }
    }

    public static string KeyFor(string clusterName, string name) => $"node:{clusterName}/{name}";

    public override string Key { get; }

    public string NodeName { get; }

    /// <summary>Cluster this node came from in an aggregated fleet list; empty otherwise.</summary>
    public string ClusterName { get; }

    // ------------------------------------------------------------ node shell (FEAT-27)

    /// <summary>
    /// Whether the node shell is offered: on every node but a Windows one, whose host
    /// kubectl's node debugging does not reach (the pod it makes is a Linux one).
    /// </summary>
    public bool CanOfferNodeShell => ExecShells.FromNode(_row.Resource.Raw) != PodOperatingSystem.Windows;

    /// <summary>What the last node shell hand-off came to, or null when there is nothing to say.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNodeShellNotice))]
    private string? _nodeShellNotice;

    [ObservableProperty]
    private bool _nodeShellNoticeIsWarning;

    [ObservableProperty]
    private bool _nodeShellNoticeIsError;

    public bool HasNodeShellNotice => NodeShellNotice is not null;

    /// <summary>
    /// The node shell, the owner's way (2026-10-10): no privileged pod made by this app, but
    /// <c>kubectl debug node/&lt;name&gt; -it --image=…</c> handed to the machine's own terminal
    /// with this cluster pinned. kubectl creates the pod (host PID, network and IPC namespaces,
    /// the node's filesystem at <c>/host</c>), so a Pod Security or RBAC refusal is kubectl's
    /// sentence in that window. Fires on the click (UI rule 17): nothing it starts is beyond a
    /// delete, and the notice says the pod stays. The demo cluster refuses in place.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanOpenNodeShell))]
    private async Task OpenNodeShellAsync()
    {
        NodeShellNotice = "Opening your terminal…";
        NodeShellNoticeIsWarning = false;
        NodeShellNoticeIsError = false;

        var context = _client?.Context ?? ClusterContext.Demo;
        var result = await TerminalHandoff.OpenAsync(context, () => TerminalHandoff.NodeShellCommand(NodeName));
        var (message, warning, error) = TerminalHandoff.Describe(result);
        NodeShellNotice = result.Outcome == TerminalLaunchOutcome.Opened ? message + TerminalHandoff.NodeShellLeftover : message;
        NodeShellNoticeIsWarning = warning;
        NodeShellNoticeIsError = error;
    }

    /// <summary><c>kubectl debug node/</c> creates a pod, so not on a read-only cluster (#464).</summary>
    private bool CanOpenNodeShell => !IsReadOnly;

    /// <inheritdoc />
    protected override void OnReadOnlyChanged() => OpenNodeShellCommand.NotifyCanExecuteChanged();

    [RelayCommand]
    private void DismissNodeShellNotice() => NodeShellNotice = null;

    /// <summary>
    /// Overview = 0, Pods = 1, Events = 2, Usage = 3 (the constants above). Bound by both
    /// the segmented strip and the headerless TabControl; new tabs are appended so the
    /// existing indices stay what the screenshot scenarios already select.
    /// </summary>
    [ObservableProperty]
    private int _selectedTabIndex;

    // ------------------------------------------------------------------ the node itself

    /// <summary>kubectl's own status word for a node — "Ready", "Ready,SchedulingDisabled", "NotReady".</summary>
    [ObservableProperty]
    private string _statusText = "";

    [ObservableProperty]
    private string _statusHealth = ResourceHealth.Idle;

    /// <summary>True while the node is cordoned. Its own line, because it is the one node
    /// state a reader is usually looking for and it is easy to miss inside a status string.</summary>
    [ObservableProperty]
    private bool _isCordoned;

    [ObservableProperty]
    private string _roles = "";

    [ObservableProperty]
    private NodeInfo _info = new("", "", "", "", "", "");

    /// <summary>
    /// The System card, one label/value pair per line the node actually reported — a node
    /// that has no ExternalIP or no provider ID has no such row, rather than a label beside
    /// an empty value that reads as "this field is broken".
    /// </summary>
    [ObservableProperty]
    private IReadOnlyList<NodeSystemRow> _systemRows = [];

    public ObservableCollection<NodeConditionViewModel> Conditions { get; } = [];

    public ObservableCollection<NodeTaint> Taints { get; } = [];

    /// <summary>True when the node reports no taints at all — its own visual, not a blank list (UI rule 9).</summary>
    public bool HasNoTaints => Taints.Count == 0;

    // --------------------------------------------------------- allocatable vs requested

    public ObservableCollection<NodeResourceLineViewModel> ResourceLines { get; } = [];

    /// <summary>
    /// True once the pods on the node have been read. Until then the requested figures
    /// would all be zero, which reads as an empty node rather than as an unanswered
    /// question — so the pane says it is still counting instead.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResourceSummary))]
    private bool _hasCountedPods;

    public bool HasResourceSummary => HasCountedPods;

    // ---------------------------------------------------------------- pods on this node

    public ObservableCollection<NodePodViewModel> Pods { get; } = [];

    /// <summary>
    /// The Pods grid's header sort. Its default order is namespace/name, the order the list
    /// always had; CPU req and Mem req compare the requests themselves, so "who asked for the
    /// most of this node" is two clicks, and Age, as everywhere, puts the youngest first.
    /// </summary>
    public GridSort<NodePodViewModel> PodSort => _podSort ??= new GridSort<NodePodViewModel>(
        Pods, NodePodComparer.ByKey, (column, descending) => new NodePodComparer(column, descending),
        () => SelectedPod, pod => SelectedPod = pod);

    private GridSort<NodePodViewModel>? _podSort;

    /// <summary>
    /// True from the moment the pane opens until the watch's initial list has landed —
    /// "no pods here" is a verdict, and it is not one this pane has until then (UI rule 18).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PodsCaption))]
    private bool _isLoadingPods = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPodsError))]
    private string? _podsError;

    public bool HasPodsError => !string.IsNullOrEmpty(PodsError);

    /// <summary>
    /// Loading / empty / counted — three states, never a blank rectangle (UI rule 9). The
    /// count is every pod bound to the node; when some have finished it also says how many
    /// are active, the figure the Overview's "Active pods" line counts against the node's
    /// pod limit (#320: "39 pods on this node" beside an unlabelled "Pods 28 / 110" read as
    /// a contradiction).
    /// </summary>
    public string PodsCaption
    {
        get
        {
            if (IsLoadingPods)
            {
                return "Reading the pods on this node…";
            }

            var count = Pods.Count;
            var all = count switch
            {
                0 => "No pods are scheduled on this node.",
                1 => "1 pod on this node",
                var n => $"{n} pods on this node",
            };
            return _summary is { PodCount: var active } && count > 0 && active < count
                ? $"{all}, {active} active"
                : all;
        }
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ResourceRowViewModel.Resource) or nameof(ResourceRowViewModel.Status))
        {
            RefreshFromRow();
        }
    }

    /// <summary>
    /// The node is gone: the Nodes list said Deleted, or listed the nodes again without it.
    /// What the pane shows is its last state, and an InfoBar above every tab says so, as the
    /// Service pane does (#264). Cleared when the list delivers the node again.
    /// </summary>
    [ObservableProperty]
    private bool _isDeleted;

    public const string DeletedHeadline = "This node was deleted";

    public string DeletedDetail =>
        $"{NodeName} was removed from the cluster while this pane was open. What it shows is the node as it was last seen.";

    ResourceRowViewModel ILiveRowTab.Row => _row;

    bool ILiveRowTab.IsOf(ResourceDescriptor descriptor) => NodeActions.IsNodeKind(descriptor);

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

    /// <summary>
    /// Re-reads everything the node object itself carries. Cheap and idempotent, so it
    /// runs on every watch tick rather than trying to work out what changed — a node
    /// object is a few kilobytes and a tick is seconds apart at worst.
    /// </summary>
    private void RefreshFromRow()
    {
        var node = _row.Resource;
        StatusText = _row.Status;
        StatusHealth = _row.StatusHealth;
        IsCordoned = NodeActions.IsCordoned(node);
        Roles = _row.Details;
        Info = NodeResources.Info(node);

        // Rebuilt only when something in it changed: the rows are SelectableTextBlocks,
        // and replacing the list on every watch tick would drop a selection someone is
        // in the middle of copying an IP out of.
        var systemRows = BuildSystemRows(Info, AppClock.UtcNow);
        if (!systemRows.SequenceEqual(SystemRows))
        {
            SystemRows = systemRows;
        }

        Conditions.Clear();
        foreach (var condition in NodeResources.Conditions(node))
        {
            Conditions.Add(new NodeConditionViewModel(condition));
        }

        Taints.Clear();
        foreach (var taint in NodeResources.Taints(node))
        {
            Taints.Add(taint);
        }

        OnPropertyChanged(nameof(HasNoTaints));
        RecomputeResources();
    }

    /// <summary>
    /// The System card's lines, in the order someone reads a machine: what it runs, where
    /// it is, how it is addressed, when it joined. Anything the node did not report is
    /// left out rather than shown blank.
    /// </summary>
    internal static IReadOnlyList<NodeSystemRow> BuildSystemRows(NodeInfo info, DateTimeOffset now)
    {
        var rows = new List<NodeSystemRow>();

        void Add(string label, string value)
        {
            if (value.Length > 0)
            {
                rows.Add(new NodeSystemRow(label, value));
            }
        }

        Add("Kubelet", info.KubeletVersion);
        Add("OS image", info.OsImage);
        Add("Platform", (info.OperatingSystem, info.Architecture) switch
        {
            ({ Length: > 0 } os, { Length: > 0 } arch) => $"{os}/{arch}",
            ({ Length: > 0 } os, _) => os,
            (_, var arch) => arch,
        });
        Add("Kernel", info.KernelVersion);
        Add("Runtime", info.ContainerRuntime);

        // Every address, labelled with the node's own type name: InternalIP, ExternalIP,
        // Hostname, InternalDNS… A node can report several of one type (dual-stack gives
        // two InternalIPs), and those read as one line rather than two with the same label.
        foreach (var group in info.Addresses.GroupBy(a => a.Type, StringComparer.Ordinal))
        {
            Add(group.Key, string.Join(", ", group.Select(a => a.Address)));
        }

        Add(info.PodCidrs.Count > 1 ? "Pod CIDRs" : "Pod CIDR", string.Join(", ", info.PodCidrs));
        Add("Zone", info.Region.Length > 0 && info.Zone.Length > 0 ? $"{info.Zone} ({info.Region})" : info.Zone);
        if (info.Zone.Length == 0)
        {
            Add("Region", info.Region);
        }

        Add("Instance type", info.InstanceType);
        Add("Provider ID", info.ProviderId);
        Add("Created", info.Created is { } created
            ? $"{created.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC · {RelativeTime.Compact(now - created)} ago"
            : "");

        return rows;
    }

    // ----------------------------------------------------------------------- events

    public ObservableCollection<EventRowViewModel> Events { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EventsCaption))]
    private bool _isLoadingEvents;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEventsError))]
    [NotifyPropertyChangedFor(nameof(EventsCaption))]
    private string? _eventsError;

    public bool HasEventsError => !string.IsNullOrEmpty(EventsError);

    /// <summary>
    /// True when the node has no recorded events — its own sentence, not an empty list
    /// (UI rule 9). Events expire (an hour by default), so a quiet node is the normal case
    /// and needs saying so rather than looking like a fetch that never returned.
    /// </summary>
    public bool HasNoEvents => !IsLoadingEvents && !HasEventsError && Events.Count == 0;

    public string EventsCaption => IsLoadingEvents
        ? "Reading events…"
        : HasEventsError
            ? "Could not read events"
            : Events.Count switch
            {
                0 => "No recent events",
                1 => "1 event",
                var n => $"{n} events",
            };

    /// <summary>
    /// Reads the events about this node. A one-shot with an explicit Refresh, like the
    /// Pods tab and pod detail's Events: a node's events arrive minutes apart, and a
    /// second watch per open pane is the wrong trade for them.
    /// </summary>
    [RelayCommand]
    private async Task RefreshEventsAsync()
    {
        IsLoadingEvents = true;
        EventsError = null;
        try
        {
            var events = _client is { } client
                ? await client.GetEventsForAsync(_row.Resource, _cts.Token)
                : DemoEvents();

            Events.Clear();
            foreach (var evt in events)
            {
                Events.Add(new EventRowViewModel(evt));
            }
        }
        catch (OperationCanceledException)
        {
            // Tab closed while the list was in flight.
        }
        catch (Exception ex)
        {
            // Listing events across namespaces is a permission plenty of roles lack; the
            // server's own sentence names the verb and the subject.
            EventsError = ex.Message;
        }
        finally
        {
            IsLoadingEvents = false;
            OnPropertyChanged(nameof(EventsCaption));
            OnPropertyChanged(nameof(HasNoEvents));
        }
    }

    /// <summary>The same kind-and-name match the API server makes, over the shipped dataset.</summary>
    private IReadOnlyList<DynamicResource> DemoEvents() =>
        [.. DemoData.Events
            .Where(e => e.InvolvedObject() is { Kind: "Node" } involved
                && string.Equals(involved.Name, NodeName, StringComparison.Ordinal))
            .OrderByDescending(e => e.LastTimestamp() ?? DateTimeOffset.MinValue)];

    // ------------------------------------------------------------------------ usage

    /// <summary>
    /// This node's measured usage over time. Its own ring rather than the list row's,
    /// because the row stops being polled the moment the list moves to another kind and
    /// this pane has to keep going; it starts as a copy of the row's so a node that has
    /// been on screen for ten minutes opens with ten minutes of chart.
    /// </summary>
    public UsageHistory History { get; } = new();

    [ObservableProperty]
    private IReadOnlyList<double?> _cpuSeries = [];

    [ObservableProperty]
    private IReadOnlyList<double?> _memorySeries = [];

    [ObservableProperty]
    private string _cpuText = "—";

    [ObservableProperty]
    private string _memoryText = "—";

    [ObservableProperty]
    private string _peakCpuText = "—";

    [ObservableProperty]
    private string _peakMemoryText = "—";

    /// <summary>
    /// " (31% of allocatable)" — measured usage against what the scheduler may hand out,
    /// with its own leading space and parentheses so a node that reported no allocatable
    /// renders nothing rather than an empty "()".
    /// </summary>
    [ObservableProperty]
    private string _cpuShareText = "";

    [ObservableProperty]
    private string _memoryShareText = "";

    [ObservableProperty]
    private string _cpuTooltip = "";

    [ObservableProperty]
    private string _memoryTooltip = "";

    [ObservableProperty]
    private string _usageWindowCaption = "collecting…";

    /// <summary>True once at least one sample has landed; until then the tab says it is collecting.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCollectingUsage))]
    private bool _hasUsageSamples;

    /// <summary>
    /// No usable metrics.k8s.io here. Kept apart from "nothing has arrived yet", which
    /// looks the same and has the opposite next step (install metrics-server vs wait).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCollectingUsage))]
    private bool _isMetricsUnavailable;

    public bool IsCollectingUsage => !HasUsageSamples && !IsMetricsUnavailable;

    public string UsagePollHint =>
        $"metrics.k8s.io has no watch endpoint, so usage is polled every {MetricsPollInterval.TotalSeconds:0}s. "
        + "History is kept for this session only — kubeNimbus is a viewer, not a time-series store.";

    partial void OnIsMetricsUnavailableChanged(bool value)
    {
        if (value)
        {
            UsageWindowCaption = "";
        }
    }

    private void SeedUsageFromRow()
    {
        for (var i = 0; i < _row.History.Count; i++)
        {
            History.Add(_row.History[i]);
        }

        if (History.Latest is { } latest && (latest.CpuNanocores is not null || latest.MemoryBytes is not null))
        {
            HasUsageSamples = true;
        }

        PublishUsage();
    }

    /// <summary>
    /// Records one poll of this node's usage — or a gap, when both are null. The entry
    /// point a real poll and the demo replay share, which is why it takes a timestamp.
    /// </summary>
    public void ApplyMetrics(long? cpuNanocores, long? memoryBytes, DateTimeOffset? at = null)
    {
        History.Add(cpuNanocores, memoryBytes, at);
        if (cpuNanocores is not null || memoryBytes is not null)
        {
            HasUsageSamples = true;
        }

        PublishUsage();
    }

    private void PublishUsage()
    {
        var latest = History.Latest;
        CpuSeries = History.CpuSeries();
        MemorySeries = History.MemorySeries();
        CpuText = Quantity.FormatCpu(latest?.CpuNanocores);
        MemoryText = Quantity.FormatMemory(latest?.MemoryBytes);
        PeakCpuText = Quantity.FormatCpu(History.PeakCpuNanocores);
        PeakMemoryText = Quantity.FormatMemory(History.PeakMemoryBytes);
        UpdateUsageShares();
        CpuTooltip = UsageFormat.Tooltip("Node CPU", CpuText, PeakCpuText, History);
        MemoryTooltip = UsageFormat.Tooltip("Node Mem", MemoryText, PeakMemoryText, History);
        if (!IsMetricsUnavailable)
        {
            UsageWindowCaption = UsageFormat.WindowCaption(History);
        }
    }

    /// <summary>
    /// Usage as a share of allocatable, the same denominator the requested bars use — so
    /// "requested 80%, used 12%" on the two tabs are figures of one node, comparable
    /// directly. Re-run when the node object changes as well as when a poll lands.
    /// </summary>
    private void UpdateUsageShares()
    {
        var latest = History.Latest;
        CpuShareText = Share(latest?.CpuNanocores / 1_000_000_000d, _summary?.Cpu.Allocatable);
        MemoryShareText = Share(latest?.MemoryBytes, _summary?.Memory.Allocatable);
    }

    internal static string Share(double? used, double? allocatable) =>
        used is { } u && allocatable is { } a && a > 0
            ? string.Create(CultureInfo.InvariantCulture, $" ({u * 100d / a:0}% of allocatable)")
            : "";

    /// <summary>
    /// Polls this one node's usage. Scoped to the pane's own token, so closing the tab
    /// ends it — the second documented poll pattern after the list's, and for the same
    /// reason: metrics.k8s.io has no watch.
    /// </summary>
    private async Task PollMetricsAsync(ClusterClient client, CancellationToken token)
    {
        try
        {
            using var timer = new PeriodicTimer(MetricsPollInterval);
            do
            {
                try
                {
                    var metrics = await client.GetNodeMetricsAsync(NodeName, token);
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (metrics is not null)
                        {
                            ApplyMetrics(metrics.CpuNanocores, metrics.MemoryBytes);
                        }
                        else if (HasUsageSamples)
                        {
                            // Not scraped this round: a gap in the line, never a zero.
                            ApplyMetrics(null, null);
                        }
                    });
                }
                catch (MetricsUnavailableException)
                {
                    await Dispatcher.UIThread.InvokeAsync(() => IsMetricsUnavailable = true);
                    return;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception)
                {
                    // A transient failure (a dropped connection, a slow aggregated API)
                    // skips this tick; the next one tries again.
                }
            }
            while (await timer.WaitForNextTickAsync(token));
        }
        catch (OperationCanceledException)
        {
            // Pane closed.
        }
    }

    /// <summary>
    /// Watches the pods scheduled here: server-side <c>fieldSelector</c> on both the list
    /// and the watch, so this is one small stream rather than every pod in the cluster
    /// filtered locally. Frames are applied on the UI thread through
    /// <see cref="ApplyPodEvent"/>, the entry point the tests and the demo share.
    /// </summary>
    private async Task WatchPodsAsync(ClusterClient client, ResourceDescriptor podDescriptor, CancellationToken token)
    {
        try
        {
            await foreach (var evt in client.WatchPodsOnNodeAsync(
                podDescriptor,
                NodeName,
                connectionLost: ex => Dispatcher.UIThread.Post(() =>
                {
                    // A lost connection: the pane says so rather than showing an empty node,
                    // the watch keeps retrying, and the next frame clears it. An RBAC 403 is
                    // not one of these: it ends the watch (#354) and lands in the catch below
                    // with the server's sentence, which names the subject and the verb.
                    if (!token.IsCancellationRequested)
                    {
                        PodsError = (ex.InnerException as KubernetesApiException)?.ServerMessage ?? ex.Message;
                        IsLoadingPods = false;
                        OnPropertyChanged(nameof(PodsCaption));
                    }
                }),
                cancellationToken: token).ConfigureAwait(false))
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (!token.IsCancellationRequested)
                    {
                        ApplyPodEvent(evt);
                    }
                });
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Tab closed.
        }
        catch (Exception ex)
        {
            // Every wait ends, including the ones that end badly (UI rule 18).
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!token.IsCancellationRequested)
                {
                    PodsError = ex.Message;
                    IsLoadingPods = false;
                    OnPropertyChanged(nameof(PodsCaption));
                }
            });
        }
    }

    private readonly Task _podsWatch = Task.CompletedTask;

    /// <summary>
    /// One frame of the pods-on-node watch. Rows are updated in place and kept in
    /// namespace/name order, so a Modified never costs the reader their selection; the
    /// requested figures follow every change once the initial list is complete, and are
    /// withheld while the first list is still arriving — a half-read node would print as a
    /// half-empty one. A relist after a 410 is a diff with no Reset, so it never is.
    /// </summary>
    internal void ApplyPodEvent(ResourceEvent<DynamicResource> evt)
    {
        switch (evt.Type)
        {
            case ResourceEventType.Reset:
                _podsByKey.Clear();
                Pods.Clear();
                SelectedPod = null;
                LogsNotice = null;
                IsLoadingPods = true;
                HasCountedPods = false;
                break;

            case ResourceEventType.Synced:
                PodsError = null;
                IsLoadingPods = false;
                HasCountedPods = true;
                RecomputeResources();
                break;

            case ResourceEventType.Deleted when evt.Resource is { } gone:
                var goneKey = PodKey(gone);
                if (_podsByKey.Remove(goneKey) && Pods.FirstOrDefault(p => p.Key == goneKey) is { } row)
                {
                    if (ReferenceEquals(SelectedPod, row))
                    {
                        SelectedPod = null;
                    }

                    Pods.Remove(row);
                }

                PodsChanged();
                break;

            case ResourceEventType.Added or ResourceEventType.Modified when evt.Resource is { } pod:
                var key = PodKey(pod);
                _podsByKey[key] = pod;
                if (Pods.FirstOrDefault(p => p.Key == key) is { } existing)
                {
                    // The sort is maintained: a pod whose status changed moves.
                    existing.Update(pod);
                    PodSort.Reposition(existing);
                }
                else
                {
                    PodSort.Insert(new NodePodViewModel(pod));
                }

                PodsError = null;
                PodsChanged();
                break;
        }

        OnPropertyChanged(nameof(PodsCaption));
    }

    private void PodsChanged()
    {
        if (!IsLoadingPods)
        {
            RecomputeResources();
        }
    }

    private static string PodKey(DynamicResource pod) => $"{pod.Namespace}/{pod.Name}";

    private readonly Dictionary<string, DynamicResource> _podsByKey = new(StringComparer.Ordinal);

    /// <summary>
    /// The demo cluster's stand-in for the field-selected watch: the same
    /// <c>spec.nodeName</c> match the API server would make, over the shipped dataset,
    /// replayed as the frames a real initial list produces. Everything downstream of it —
    /// the arithmetic, the bars, the pod rows — is the production code path (demo rule 4).
    /// </summary>
    private void LoadDemoPods()
    {
        ApplyPodEvent(ResourceEvent<DynamicResource>.Reset);
        foreach (var pod in DemoData.Pods.Where(p =>
                     string.Equals(NodeActions.NodeNameOf(p), NodeName, StringComparison.Ordinal)))
        {
            ApplyPodEvent(new ResourceEvent<DynamicResource>(ResourceEventType.Added, pod));
        }

        ApplyPodEvent(ResourceEvent<DynamicResource>.Synced);
    }

    private NodeResourceSummary? _summary;

    private void RecomputeResources()
    {
        var summary = NodeResources.Summarize(_row.Resource, [.. _podsByKey.Values]);
        _summary = summary;
        var lines = new[]
        {
            new NodeResourceLineViewModel("CPU", summary.Cpu, FormatCores),
            new NodeResourceLineViewModel("Memory", summary.Memory, FormatBytes),
            // "Active": finished pods hold no slot and are not counted here, while the Pods
            // tab lists every pod on the node, so the two figures say what each counts (#320).
            new NodeResourceLineViewModel("Active pods", summary.Pods, static v => v.ToString("0", CultureInfo.InvariantCulture)),
        };

        ResourceLines.Clear();
        foreach (var line in lines)
        {
            ResourceLines.Add(line);
        }

        UpdateUsageShares();
        OnPropertyChanged(nameof(PodsCaption));
    }

    /// <summary>
    /// The arithmetic is in base units (cores, bytes) and the app's formatters take the
    /// integer units metrics.k8s.io reports in (nanocores, bytes), so the conversion
    /// happens here, once, rather than inside a formatter that would then have two
    /// meanings.
    /// </summary>
    internal static string FormatCores(double cores) =>
        Quantity.FormatCpu((long)Math.Round(cores * 1_000_000_000d));

    internal static string FormatBytes(double bytes) => Quantity.FormatMemory((long)Math.Round(bytes));

    /// <summary>
    /// Opens one of the pods on this node — double-click, Enter and the menu's "Open pod",
    /// the default action every other list has (UI rule 2) — through the same resolver
    /// owner chips use.
    /// </summary>
    [RelayCommand]
    private async Task OpenPodAsync(NodePodViewModel? pod)
    {
        if (pod is null || _openPod is null)
        {
            return;
        }

        await _openPod(new OwnerRef("v1", "Pod", pod.Name, pod.Uid, false), pod.Namespace);
    }

    /// <summary>The pod row the Pods tab has selected — what L and the context menu act on.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PodLogsCommand))]
    [NotifyCanExecuteChangedFor(nameof(PodLogsMaximizedCommand))]
    private NodePodViewModel? _selectedPod;

    /// <summary>
    /// Why the last L / logs-icon open did not open anything. The pod list is one read,
    /// not a watch, so a pod rescheduled elsewhere since it was listed is the expected
    /// case, and it is said above the list ("no longer exists") rather than by a click
    /// that does nothing. Cleared by the next open that works and by a refresh.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLogsNotice))]
    private string? _logsNotice;

    public bool HasLogsNotice => !string.IsNullOrEmpty(LogsNotice);

    private bool CanOpenPodLogs => SelectedPod is not null && _openLogs is not null;

    /// <summary>
    /// L and the context menu's Logs: the selected pod's logs, through the cluster tab's one
    /// open-logs path (<see cref="OpenNamedLogs"/>), so the pane, the tab reuse and the
    /// "Open logs maximized" preference are the resource list's own.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanOpenPodLogs))]
    private Task PodLogsAsync() => OpenPodLogsAsync(SelectedPod, maximized: false);

    /// <summary>Shift+L: the same logs, full-size.</summary>
    [RelayCommand(CanExecute = nameof(CanOpenPodLogs))]
    private Task PodLogsMaximizedAsync() => OpenPodLogsAsync(SelectedPod, maximized: true);

    /// <summary>One pod's logs — the row's logs icon, or L. Selects the row first.</summary>
    public async Task OpenPodLogsAsync(NodePodViewModel? pod, bool maximized)
    {
        if (pod is null || _openLogs is null)
        {
            return;
        }

        SelectedPod = pod;
        LogsNotice = await _openLogs(
            new OwnerRef("v1", "Pod", pod.Name, pod.Uid, false), pod.Namespace, maximized, _cts.Token);
    }

    public override async Task OnClosingAsync()
    {
        _row.PropertyChanged -= OnRowChanged;
        await _cts.CancelAsync();
        try
        {
            await _podsWatch;
        }
        catch (OperationCanceledException)
        {
            // Closed while the watch was starting.
        }

        _cts.Dispose();
    }
}

/// <summary>
/// One resource's allocatable-vs-requested line, formatted. The formatter is passed in
/// rather than switched on inside, because CPU and memory read in units this app already
/// formats one way everywhere (<see cref="Quantity.FormatCpu"/> /
/// <see cref="Quantity.FormatMemory"/>) and pod count reads as a plain number.
/// </summary>
public sealed class NodeResourceLineViewModel
{
    public NodeResourceLineViewModel(string label, NodeResourceLine line, Func<double, string> format)
    {
        Label = label;
        Line = line;
        AllocatableText = line.Allocatable is null ? "—" : Format(line.Allocatable, format);
        RequestedText = Format(line.Requested, format);
        LimitText = Format(line.Limit, format);
        FreeText = line.Free is null ? "—" : Format(line.Free, format);
        RequestedPercentText = line.RequestedPercent is { } percent ? $"{percent:0}%" : "—";
        LimitPercentText = line.LimitPercent is { } limit ? $"{limit:0}%" : "";

        // Clamped at 100 even when the requests oversubscribe, which is legitimate: the
        // bar cannot say "112%" and the number printed beside it already does.
        RequestedPercentValue = Math.Clamp(line.RequestedPercent ?? 0, 0, 100);

        // The whole limits half of the row in one string, so a resource with no limit to
        // report (the pods line, always) renders nothing rather than a caption over an
        // empty figure or a dangling separator between two blanks.
        LimitSummaryText = HasLimit
            ? LimitPercentText.Length > 0
                ? $"limits {LimitText} ({LimitPercentText})"
                : $"limits {LimitText}"
            : "";

        Tooltip = line.Allocatable is null
            ? $"{label}: this node did not report an allocatable {line.Resource}."
            : $"{label}\nallocatable {AllocatableText} (capacity {Format(line.Capacity, format)})\n"
              + $"requested {RequestedText} · free {FreeText}"
              + (HasLimit ? $"\nlimits {LimitText} ({LimitPercentText} of allocatable)" : "");
    }

    public string Label { get; }

    public NodeResourceLine Line { get; }

    public string AllocatableText { get; }

    public string RequestedText { get; }

    public string LimitText { get; }

    public string FreeText { get; }

    public string RequestedPercentText { get; }

    public string LimitPercentText { get; }

    public bool HasLimit => LimitText.Length > 0;

    /// <summary>
    /// The limits half of the row, or the empty string when this resource has none — the
    /// pods line, where <c>Limit: null</c> is the normal case rather than missing data.
    /// </summary>
    public string LimitSummaryText { get; }

    /// <summary>0–100, for the bar. The unclamped figure is <see cref="RequestedPercentText"/>.</summary>
    public double RequestedPercentValue { get; }

    /// <summary>
    /// Where the limit marker goes, as a percentage of allocatable, or null for a
    /// resource with no limit. Deliberately <em>unclamped</em>: the meter needs to know
    /// the limit is past the track's end so it can say so, and a value clamped here
    /// would make an oversubscribed node render as exactly full.
    /// </summary>
    public double? LimitPercentValue => HasLimit ? Line.LimitPercent : null;

    public string Tooltip { get; }

    /// <summary>
    /// Over 90% of allocatable requested is the state worth colouring: the scheduler is
    /// nearly out of room, which is both why a node fills up and why a drain of its
    /// neighbour may have nowhere to put things.
    /// </summary>
    public bool IsTight => Line.RequestedPercent is > 90;

    /// <summary>
    /// The limits declared on this node add up to more than the node has. That is
    /// ordinary overcommit rather than a fault — it is how most clusters are run, and it
    /// is one of the things people open this card to find out — so it is warn-coloured on
    /// the limits figure alone and never on the row: colouring the whole line would say
    /// the node is in trouble, which it is not until the pods actually use what they are
    /// allowed to.
    /// </summary>
    public bool IsOvercommitted => Line.LimitPercent is > 100;

    private static string Format(double? value, Func<double, string> format) =>
        value is { } number ? format(number) : "";
}

/// <summary>One line of node detail's System card.</summary>
public sealed record NodeSystemRow(string Label, string Value);

/// <summary>
/// One pod on the node, as the Pods tab lists it. Updated in place by the pods-on-node
/// watch rather than replaced, so a status change never costs the reader their selection.
/// </summary>
public sealed partial class NodePodViewModel : ObservableObject
{
    public NodePodViewModel(DynamicResource pod)
    {
        ArgumentNullException.ThrowIfNull(pod);

        Namespace = pod.Namespace ?? "";
        Name = pod.Name;
        Update(pod);
    }

    public string Namespace { get; }

    public string Name { get; }

    /// <summary>
    /// What UI Automation names this row by (#236, accessible-names rule 11): identity only,
    /// because the grid reads it when the row is bound and a status in it would go stale.
    /// </summary>
    public override string ToString() => RowAutomationName.Of(Name, Namespace);

    /// <summary>namespace/name — the watch's key for this row.</summary>
    public string Key => $"{Namespace}/{Name}";

    /// <summary>
    /// The pod's UID as last seen. By the time L is pressed the name may belong to a pod
    /// recreated in its place (a StatefulSet does exactly that, and the watch may not have
    /// said so yet); the logs opener compares this against the pod it reads back.
    /// </summary>
    [ObservableProperty]
    private string? _uid;

    [ObservableProperty]
    private string _status = "";

    [ObservableProperty]
    private string _statusHealth = ResourceHealth.Idle;

    [ObservableProperty]
    private string _cpuRequestText = "";

    [ObservableProperty]
    private string _memoryRequestText = "";

    [ObservableProperty]
    private string _ageText = "";

    /// <summary>The values behind the request and age texts, which is what the grid sorts by: "250m" and "1.5" do not compare as text.</summary>
    public double CpuRequest { get; private set; }

    public double MemoryRequest { get; private set; }

    public DateTimeOffset? CreatedAt { get; private set; }

    internal void Update(DynamicResource pod)
    {
        Uid = pod.Uid;

        var summary = ResourceStatusSummary.Summarize(pod);
        Status = summary.Status;
        StatusHealth = summary.Health;

        CpuRequest = NodeResources.EffectiveRequest(pod, NodeResources.Cpu, "requests");
        MemoryRequest = NodeResources.EffectiveRequest(pod, NodeResources.Memory, "requests");
        CpuRequestText = NodeDetailTabViewModel.FormatCores(CpuRequest);
        MemoryRequestText = NodeDetailTabViewModel.FormatBytes(MemoryRequest);
        CreatedAt = pod.CreationTimestamp;
        AgeText = pod.CreationTimestamp is { } created
            ? RelativeTime.Compact(AppClock.UtcNow - created)
            : "";
    }
}

/// <summary>
/// One node condition, with the health word the status dot is styled on. A view model
/// rather than the Core record straight from <see cref="NodeResources.Conditions"/>,
/// because <c>ResourceHealth</c>'s vocabulary is the App layer's and Core may not know
/// about it (hard rule 1).
/// </summary>
public sealed class NodeConditionViewModel
{
    public NodeConditionViewModel(NodeCondition condition, DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(condition);

        Condition = condition;
        Age = ConditionSince.Age(condition.LastTransition, now ?? AppClock.UtcNow);
        AgeTooltip = ConditionSince.Tooltip(condition.LastTransition);
        Health = condition switch
        {
            { IsUnknown: true } => ResourceHealth.Warn,
            { IsProblem: true } => ResourceHealth.Error,
            _ => ResourceHealth.Ok,
        };
    }

    public NodeCondition Condition { get; }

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

/// <summary>
/// The order of node detail's Pods grid: each column by what it means — the requests as
/// numbers, Age as an instant (ascending is the youngest first), names as text — with the
/// row key as a tie-break that is not reversed with the direction (resource-grid-resize-sort.md).
/// </summary>
public sealed class NodePodComparer(string column, bool descending) : IComparer<NodePodViewModel>
{
    public const string Namespace = "namespace";
    public const string Name = "name";
    public const string Status = "status";
    public const string CpuRequest = "cpu-request";
    public const string MemoryRequest = "memory-request";
    public const string Age = "age";

    /// <summary>namespace/name, the order the grid opens in.</summary>
    public static IComparer<NodePodViewModel> ByKey { get; } =
        Comparer<NodePodViewModel>.Create((x, y) => string.CompareOrdinal(x.Key, y.Key));

    public int Compare(NodePodViewModel? x, NodePodViewModel? y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }

        if (x is null || y is null)
        {
            return x is null ? 1 : -1;
        }

        var result = column switch
        {
            Namespace => string.Compare(x.Namespace, y.Namespace, StringComparison.OrdinalIgnoreCase),
            Name => string.Compare(x.Name, y.Name, StringComparison.OrdinalIgnoreCase),
            Status => string.Compare(x.Status, y.Status, StringComparison.OrdinalIgnoreCase),
            CpuRequest => x.CpuRequest.CompareTo(y.CpuRequest),
            MemoryRequest => x.MemoryRequest.CompareTo(y.MemoryRequest),
            Age => Youngest(x.CreatedAt, y.CreatedAt),
            _ => 0,
        };

        if (descending)
        {
            result = -result;
        }

        return result != 0 ? result : string.CompareOrdinal(x.Key, y.Key);
    }

    // A pod with no creation time has no age, and sorts after the ones that do.
    private static int Youngest(DateTimeOffset? x, DateTimeOffset? y) =>
        x is null || y is null
            ? x is null && y is null ? 0 : x is null ? 1 : -1
            : y.Value.CompareTo(x.Value);
}

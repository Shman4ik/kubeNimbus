using CommunityToolkit.Mvvm.ComponentModel;
using KubeNimbus.Core;

namespace KubeNimbus.App.ViewModels;

// The read-only switch (#464, docs/engineering/read-only-contexts.md): the UI half. Every
// action that writes to the API server is disabled, with a tooltip that says why (UI rule 9);
// ClusterClient.IsReadOnly is the second half, refusing the request if a command forgets.
public sealed partial class ClusterTabViewModel
{
    /// <summary>The tooltip every disabled changing action shows on a read-only cluster.</summary>
    public const string ReadOnlyTip =
        "This cluster is read-only in kubeNimbus. Allow changes from its tab's right-click menu or the palette.";

    /// <summary>
    /// Whether this tab's context is read-only. Set by <see cref="MainWindowViewModel"/>, which
    /// owns <c>AppSettings.ReadOnlyContexts</c>, when the tab enters the strip and whenever the
    /// switch is flipped; off by default for every context, production included.
    /// </summary>
    [ObservableProperty]
    private bool _isReadOnly;

    partial void OnIsReadOnlyChanged(bool value)
    {
        // The backstop follows the switch on the live connection, so a write that slipped
        // past a disabled command is refused by the client too.
        if (Client is { } client)
        {
            client.IsReadOnly = value;
        }

        // Panes already open on this cluster follow it: an editor's Apply, an exec pane's debug
        // container, a node's shell. A fleet row's pane belongs to its own cluster's switch.
        foreach (var tab in InspectorTabs)
        {
            if (ClusterNameOf(tab).Length == 0)
            {
                tab.IsReadOnly = value;
            }
        }

        // A sync or restart armed on the strip before the switch went on is dropped rather than
        // left one click from running; a running one (a drain) is left to its own Stop.
        if (value && PendingRowAction is { IsWorking: false, IsDone: false })
        {
            PendingRowAction = null;
        }

        NotifyWriteActions();
        Applications?.NotifyReadOnlyChanged();
    }

    /// <summary>
    /// Whether the cluster a row came from is read-only: this tab's own switch, or in a fleet
    /// list the member cluster's, read off that cluster's client (which its own tab keeps in
    /// step with its switch).
    /// </summary>
    internal bool IsReadOnlyFor(string clusterName) =>
        clusterName.Length == 0
            ? IsReadOnly
            : ClientForCluster(clusterName)?.IsReadOnly ?? IsReadOnly;

    /// <summary>
    /// Whether the rows a changing action would act on all belong to writable clusters: the
    /// whole selection when several rows are selected (a bulk delete across a fleet list must
    /// not reach a read-only member), the current row otherwise.
    /// </summary>
    internal bool SelectionIsWritable =>
        HasMultipleSelection
            ? _selectedRows.All(r => !IsReadOnlyFor(r.ClusterName))
            : ActionRow is not { } row || !IsReadOnlyFor(row.ClusterName);

    /// <summary>
    /// The tooltip of a changing row action: the read-only sentence when that is why it is
    /// disabled, otherwise <see cref="SingleRowActionTip"/> (null, so the item keeps its own).
    /// </summary>
    public string? WriteActionTip => SelectionIsWritable ? SingleRowActionTip : ReadOnlyTip;

    /// <summary>
    /// The tooltip of a changing action that is not about a resource row (the Argo CD
    /// dashboard's menu): the read-only sentence, or null so the item keeps its own.
    /// </summary>
    public string? TabWriteActionTip => IsReadOnly ? ReadOnlyTip : null;

    /// <summary>The row menu's Delete tooltip.</summary>
    public string DeleteRowActionTip => SelectionIsWritable
        ? "Asks to confirm, naming the object or, with several rows selected, how many — for a controller-owned pod, deleting it is how it gets recreated"
        : ReadOnlyTip;

    /// <summary>
    /// The cluster an inspector pane belongs to: a fleet member's name, or "" for this tab's
    /// own cluster. Panes that cannot be opened on a fleet row have no name of their own.
    /// </summary>
    private static string ClusterNameOf(InspectorTabViewModelBase tab) => tab switch
    {
        YamlEditorTabViewModel editor => editor.ClusterName,
        PodDetailTabViewModel pod => pod.ClusterName,
        NodeDetailTabViewModel node => node.ClusterName,
        ServiceDetailTabViewModel service => service.ClusterName,
        WorkloadLogsTabViewModel logs => logs.ClusterName,
        _ => "",
    };

    /// <summary>Re-asks every changing action, its tooltip and the panes' copies of the switch.</summary>
    private void NotifyWriteActions()
    {
        OnPropertyChanged(nameof(WriteActionTip));
        OnPropertyChanged(nameof(TabWriteActionTip));
        OnPropertyChanged(nameof(DeleteRowActionTip));
        OnPropertyChanged(nameof(RestartRowActionTip));
        OnPropertyChanged(nameof(CanCreateFromYaml));
        OnPropertyChanged(nameof(CanDeleteSelectedRow));
        OnPropertyChanged(nameof(CanExecIntoSelected));
        NewYamlCommand.NotifyCanExecuteChanged();
        OpenYamlFileCommand.NotifyCanExecuteChanged();
        DeleteSelectedCommand.NotifyCanExecuteChanged();
        NotifySingleRowActions();
    }
}

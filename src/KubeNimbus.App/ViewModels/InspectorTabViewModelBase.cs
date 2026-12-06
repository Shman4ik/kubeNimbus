using CommunityToolkit.Mvvm.ComponentModel;

namespace KubeNimbus.App.ViewModels;

/// <summary>
/// One tab in a cluster tab's inspector strip (pod detail / YAML editor / exec
/// / port-forward). <see cref="IsPreview"/> tabs are VS Code-style "quick peek"
/// tabs — Space replaces the current preview tab in place, while double-click
/// (or editing) promotes a tab to permanent, matching the UI rules in
/// CLAUDE.md ("Space = quick-peek" + "opening a resource never overwrites an
/// active editor tab" — the latter only ever applies to promoted tabs).
/// </summary>
public abstract partial class InspectorTabViewModelBase : ObservableObject
{
    protected InspectorTabViewModelBase(string title, bool isDemo = false)
    {
        _title = title;
        IsDemo = isDemo;
    }

    /// <summary>
    /// True when this tab belongs to the built-in demo cluster, which has no
    /// <c>ClusterClient</c> behind it at all — every derived tab derives this from
    /// <c>client is null</c>, which is what makes "a demo tab never touches the
    /// network" an invariant the compiler helps hold rather than a rule to remember.
    ///
    /// Panes whose whole function needs a live cluster (exec, port-forward, apply,
    /// delete) use it to render an explicit "not available in the demo cluster" state
    /// and to disable their commands. Never a spinner that hangs, never a blank pane,
    /// never a silent no-op (UI rule 9).
    /// </summary>
    public bool IsDemo { get; }

    [ObservableProperty]
    private string _title;

    [ObservableProperty]
    private bool _isPreview;

    /// <summary>True while this tab is the one shown in the dock — drives the active-tab
    /// highlight in the dock header. Kept in sync by <c>ClusterTabViewModel</c> whenever
    /// <c>SelectedInspectorTab</c> changes.</summary>
    [ObservableProperty]
    private bool _isActive;

    /// <summary>
    /// True while this pane's cluster is read-only (#464). Stamped by the owning
    /// <c>ClusterTabViewModel</c> when the pane enters the dock and whenever the switch moves;
    /// a pane with a changing action (Apply, Delete, a debug container, a shell) disables it
    /// and says why. The client refuses the request as well, so this is the visible half.
    /// </summary>
    [ObservableProperty]
    private bool _isReadOnly;

    partial void OnIsReadOnlyChanged(bool value)
    {
        OnPropertyChanged(nameof(WriteActionTip));
        OnReadOnlyChanged();
    }

    /// <summary>Re-asks the pane's changing commands when <see cref="IsReadOnly"/> moves.</summary>
    protected virtual void OnReadOnlyChanged()
    {
    }

    /// <summary>The tooltip of a pane's changing action: the read-only sentence, or null to keep the control's own.</summary>
    public string? WriteActionTip => IsReadOnly ? ClusterTabViewModel.ReadOnlyTip : null;

    /// <summary>Stable identity used to find-and-reuse an already-open tab for the same object.</summary>
    public abstract string Key { get; }

    /// <summary>Cancels watches/sessions this tab owns (log follow, exec, port-forward). Called on close.</summary>
    public virtual Task OnClosingAsync() => Task.CompletedTask;

    /// <summary>
    /// The dock tab's accessible name: a list item names itself through its content's
    /// <c>ToString()</c> (docs/engineering/accessible-names.md, rule 3), and without this a
    /// screen reader read every dock tab as its view model's type name.
    /// </summary>
    public override string ToString() => Title;
}

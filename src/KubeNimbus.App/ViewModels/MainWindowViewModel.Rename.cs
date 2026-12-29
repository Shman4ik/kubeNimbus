using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KubeNimbus.Core;

namespace KubeNimbus.App.ViewModels;

/// <summary>
/// Renaming a cluster: a name of the user's own for a kubeconfig context, shown wherever the
/// app names the cluster (the tab, the switcher, the palette, a confirm, the failure page),
/// while the context keeps its own name everywhere else. Managed clusters hand out names like
/// <c>arn:aws:eks:eu-west-1:481516234298:cluster/payments-prod</c> or
/// <c>gke_acme-platform_europe-west1_payments</c>; the tab strip cuts them at 170px, and what
/// the reader wants there is "payments prod". See cluster-switcher.md, "Renaming a cluster".
/// </summary>
/// <remarks>
/// <para>
/// <b>The kubeconfig is never written.</b> Renaming the context in the file would be
/// <c>kubectl config rename-context</c>: it changes what kubectl, scripts and every other
/// tool call it, and it is an edit to a file that is the user's single source of truth (hard
/// rule 4). A name in <c>workspace.json</c>, keyed by the context name like the environment
/// override beside it, changes what this app prints and nothing else.
/// </para>
/// <para>
/// <b>Everything that identifies a context stays on its name</b>: pins, recents, the
/// environment override, the read-only switch, the saved tabs, the namespace and kind history.
/// So a rename never loses any of them, and clearing it gives back exactly what was there.
/// </para>
/// </remarks>
public sealed partial class MainWindowViewModel
{
    /// <summary>The longest name the app keeps; a tab draws about 25 characters before it trims.</summary>
    public const int MaxAliasLength = 64;

    /// <summary>Context name → the user's own name for it. Persisted in <c>workspace.json</c>.</summary>
    private readonly Dictionary<string, string> _aliases = new(StringComparer.Ordinal);

    /// <summary>Whether the rename panel is open. The panel's only wiring (UI rule 16b).</summary>
    [ObservableProperty]
    private bool _isRenameOpen;

    /// <summary>What the rename panel's box holds.</summary>
    [ObservableProperty]
    private string _renameText = "";

    /// <summary>The context the rename panel is about, or null while it is closed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RenameContextName))]
    [NotifyPropertyChangedFor(nameof(RenameNote))]
    [NotifyPropertyChangedFor(nameof(RenameHasAlias))]
    [NotifyCanExecuteChangedFor(nameof(SaveRenameCommand))]
    [NotifyCanExecuteChangedFor(nameof(ResetRenameCommand))]
    private ClusterContext? _renameTarget;

    /// <summary>The context's own name: the box's placeholder, so an empty box reads as "back to this".</summary>
    public string RenameContextName => RenameTarget?.Name ?? "";

    /// <summary>
    /// What a rename does and does not touch, said in the panel because it is the first thing
    /// anyone renaming a kubeconfig context will wonder.
    /// </summary>
    public string RenameNote => RenameTarget is { } target
        ? $"Shown on the tab, in the switcher and wherever kubeNimbus names this cluster. The kubeconfig is not changed: kubectl and other tools still call it {target.Name}."
        : "";

    /// <summary>True when the panel's context has a name of its own, so going back to the context's name does something.</summary>
    public bool RenameHasAlias => RenameTarget is { } target && _aliases.ContainsKey(target.Name);

    /// <summary>The user's own name for a context, or null when it has none.</summary>
    public string? AliasFor(ClusterContext context) =>
        _aliases.TryGetValue(context.Name, out var alias) ? alias : null;

    /// <summary>
    /// Gives a context a name of its own, or with null, blank or the context's own name, takes
    /// it away. Applied at once to every open tab on that context, persisted, and the switcher
    /// rebuilt, as <see cref="SetEnvironment"/> does.
    /// </summary>
    public void SetAlias(ClusterContext context, string? alias)
    {
        var name = NormalizeAlias(context, alias);
        if (name is null)
        {
            _aliases.Remove(context.Name);
        }
        else
        {
            _aliases[context.Name] = name;
        }

        foreach (var tab in Tabs.Where(t => t.Context.Name == context.Name))
        {
            tab.Alias = name;
        }

        // A fleet row finds its own cluster by the member's name, which is the tab's Header. Rows
        // read under the old name would lose their cluster, or, once another tab takes that name,
        // find the wrong one, so an open fleet list is read again under the new names.
        RefreshFleetMembership();

        SaveWorkspace();
        Switcher.Refresh();
        OnPropertyChanged(nameof(RenameHasAlias));
        ResetRenameCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// The name to keep for <paramref name="alias"/>: trimmed, one line, capped; null when there
    /// is nothing left or it is the context's own name, which is no rename at all.
    /// </summary>
    internal static string? NormalizeAlias(ClusterContext context, string? alias)
    {
        if (alias is null)
        {
            return null;
        }

        // One line: a pasted name with a newline in it would draw as two in a one-line tab.
        var trimmed = string.Join(' ', alias.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        if (trimmed.Length > MaxAliasLength)
        {
            trimmed = trimmed[..MaxAliasLength].TrimEnd();
        }

        return trimmed.Length == 0 || string.Equals(trimmed, context.Name, StringComparison.Ordinal) ? null : trimmed;
    }

    /// <summary>Opens the rename panel on a context, its box holding the name shown now.</summary>
    public void BeginRename(ClusterContext context)
    {
        RenameTarget = context;
        RenameText = AliasFor(context) ?? context.Name;
        IsRenameOpen = true;
    }

    partial void OnIsRenameOpenChanged(bool value)
    {
        if (!value)
        {
            RenameTarget = null;
        }
    }

    [RelayCommand(CanExecute = nameof(CanSaveRename))]
    private void SaveRename()
    {
        if (RenameTarget is { } target)
        {
            SetAlias(target, RenameText);
        }

        IsRenameOpen = false;
    }

    private bool CanSaveRename() => RenameTarget is not null;

    [RelayCommand(CanExecute = nameof(CanResetRename))]
    private void ResetRename()
    {
        if (RenameTarget is { } target)
        {
            SetAlias(target, null);
        }

        IsRenameOpen = false;
    }

    private bool CanResetRename() => RenameHasAlias;

    /// <summary>Reads the saved names; called from <see cref="LoadPreferences"/>.</summary>
    private void LoadAliases(Dictionary<string, string>? saved)
    {
        _aliases.Clear();
        foreach (var (contextName, alias) in saved ?? [])
        {
            // A hand-edited file can hold anything: keep what would have been kept if typed.
            var context = new ClusterContext(contextName, "", null, null, "");
            if (!string.IsNullOrEmpty(contextName) && NormalizeAlias(context, alias) is { } name)
            {
                _aliases[contextName] = name;
            }
        }
    }
}

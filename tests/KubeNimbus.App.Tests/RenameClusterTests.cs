using KubeNimbus.App.ViewModels;
using KubeNimbus.Core;
using KubeNimbus.Core.Commands;

namespace KubeNimbus.App.Tests;

/// <summary>
/// Renaming a cluster: a name of the user's own for a kubeconfig context, kept in
/// <c>workspace.json</c> by context name, shown on the tab, in the switcher and the palette,
/// and nowhere written back to the kubeconfig. <c>[NotInParallel]</c> because the name is
/// written to the workspace and read back.
/// </summary>
[NotInParallel]
public class RenameClusterTests
{
    private static readonly ClusterContext Arn = new(
        "arn:aws:eks:eu-west-1:481516234298:cluster/payments-prod",
        "arn:aws:eks:eu-west-1:481516234298:cluster/payments-prod", "payments", "sso", "/home/me/.kube/config");

    [Before(Test)]
    public void Redirect() => TestObjects.RedirectStores();

    [Test]
    public async Task A_name_reaches_every_open_tab_on_the_context_and_survives_a_restart()
    {
        var shell = new MainWindowViewModel();
        var tab = new ClusterTabViewModel(Arn);
        shell.Tabs.Add(tab);

        await Assert.That(tab.Header).IsEqualTo(Arn.Name);
        await Assert.That(tab.Alias).IsNull();

        shell.SetAlias(Arn, "  payments prod  ");

        await Assert.That(tab.Header).IsEqualTo("payments prod");
        await Assert.That(tab.HeaderTip.Contains(Arn.Name, StringComparison.Ordinal)).IsTrue();
        await Assert.That(WorkspaceStore.Load().ContextAliases!.ContainsKey(Arn.Name)).IsTrue();

        // Keyed by the context's own name, so the next launch stamps it on the tab again.
        var nextShell = new MainWindowViewModel();
        var nextTab = new ClusterTabViewModel(Arn);
        nextShell.Tabs.Add(nextTab);
        await Assert.That(nextTab.Header).IsEqualTo("payments prod");

        // Taking it away gives the context's name back, and leaves nothing saved.
        nextShell.SetAlias(Arn, null);
        await Assert.That(nextTab.Header).IsEqualTo(Arn.Name);
        await Assert.That(nextTab.HeaderTip).IsEqualTo(Arn.Name);
        await Assert.That(WorkspaceStore.Load().ContextAliases!.Count).IsEqualTo(0);
    }

    [Test]
    public async Task Blank_the_context_name_and_a_pasted_newline_are_no_rename()
    {
        await Assert.That(MainWindowViewModel.NormalizeAlias(Arn, "")).IsNull();
        await Assert.That(MainWindowViewModel.NormalizeAlias(Arn, "   ")).IsNull();
        await Assert.That(MainWindowViewModel.NormalizeAlias(Arn, Arn.Name)).IsNull();
        await Assert.That(MainWindowViewModel.NormalizeAlias(Arn, "payments\r\nprod")).IsEqualTo("payments prod");
        await Assert.That(MainWindowViewModel.NormalizeAlias(Arn, new string('x', 200))!.Length)
            .IsEqualTo(MainWindowViewModel.MaxAliasLength);
    }

    [Test]
    public async Task A_rename_moves_no_pin_override_or_saved_tab_off_the_context_name()
    {
        var shell = new MainWindowViewModel();
        var tab = new ClusterTabViewModel(Arn);
        shell.Tabs.Add(tab);
        shell.SetPinned(Arn.Name, true);
        shell.SetEnvironment(Arn, ClusterEnvironment.Staging);

        shell.SetAlias(Arn, "payments prod");

        var saved = WorkspaceStore.Load();
        await Assert.That(saved.PinnedContexts!.Contains(Arn.Name)).IsTrue();
        await Assert.That(saved.EnvironmentOverrides!.ContainsKey(Arn.Name)).IsTrue();
        await Assert.That(saved.Tabs.Any(t => t.ContextName == Arn.Name)).IsTrue();
        await Assert.That(tab.Environment).IsEqualTo(ClusterEnvironment.Staging);
    }

    [Test]
    public async Task The_panel_opens_on_the_shown_name_saves_on_rename_and_leaves_it_on_dismiss()
    {
        var shell = new MainWindowViewModel();
        var tab = new ClusterTabViewModel(Arn);
        shell.Tabs.Add(tab);

        shell.BeginRename(Arn);
        await Assert.That(shell.IsRenameOpen).IsTrue();
        await Assert.That(shell.RenameText).IsEqualTo(Arn.Name);
        await Assert.That(shell.RenameContextName).IsEqualTo(Arn.Name);
        await Assert.That(shell.ResetRenameCommand.CanExecute(null)).IsFalse();

        shell.RenameText = "payments prod";
        shell.SaveRenameCommand.Execute(null);
        await Assert.That(shell.IsRenameOpen).IsFalse();
        await Assert.That(tab.Header).IsEqualTo("payments prod");

        // Esc, the backdrop and ✕ only close the panel: what was typed is not kept.
        shell.BeginRename(Arn);
        await Assert.That(shell.RenameText).IsEqualTo("payments prod");
        await Assert.That(shell.ResetRenameCommand.CanExecute(null)).IsTrue();
        shell.RenameText = "something else";
        shell.IsRenameOpen = false;
        await Assert.That(tab.Header).IsEqualTo("payments prod");

        shell.BeginRename(Arn);
        shell.ResetRenameCommand.Execute(null);
        await Assert.That(tab.Header).IsEqualTo(Arn.Name);
    }

    [Test]
    public async Task The_switcher_shows_the_name_and_still_finds_the_context_by_its_own()
    {
        var row = new ClusterSwitcherItemViewModel(
            Arn, ClusterSwitcherGroup.All, ClusterEnvironment.Production, openTab: null, isPinned: false,
            isCurrent: false, alias: "payments prod");

        await Assert.That(row.Name).IsEqualTo("payments prod");
        await Assert.That(row.Subtitle.StartsWith(Arn.Name, StringComparison.Ordinal)).IsTrue();

        // The user's name, a prefix: the top rank.
        await Assert.That(row.Score("pay")).IsEqualTo(1000);

        // The context's own name, the one in every kubectl command, on the same terms.
        await Assert.That(row.Score("arn:aws")).IsEqualTo(1000);
        await Assert.That(row.Score("zzz")).IsEqualTo(-1);
    }

    [Test]
    public async Task The_palette_offers_a_rename_for_the_cluster_in_front()
    {
        var shell = new MainWindowViewModel();
        var tab = new ClusterTabViewModel(Arn);
        shell.Tabs.Add(tab);
        shell.SelectedTab = tab;

        shell.Palette.Open();
        var title = CommandCatalog.Get(CommandId.RenameCluster).Title;
        var item = shell.Palette.FilteredItems.FirstOrDefault(i => i.Title == title);
        shell.Palette.Close();

        await Assert.That(item).IsNotNull();
    }
}

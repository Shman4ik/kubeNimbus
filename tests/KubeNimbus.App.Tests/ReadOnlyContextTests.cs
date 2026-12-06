using KubeNimbus.App.ViewModels;
using KubeNimbus.Core;
using KubeNimbus.Core.Commands;
using KubeNimbus.Core.Settings;

namespace KubeNimbus.App.Tests;

/// <summary>
/// #464: a per-context read-only switch. It is a preference keyed by the kubeconfig context
/// name, off by default; the cluster tab's menu and the palette flip it; while it is on, every
/// action that writes to the API server is disabled with a tooltip that says why, and the tab's
/// client refuses the write as well. Reading, logs and port-forward stay.
/// <c>[NotInParallel]</c> because the switch is written to <c>settings.json</c> and read back.
/// </summary>
[NotInParallel]
public class ReadOnlyContextTests
{
    [Before(Test)]
    public void Redirect() => TestObjects.RedirectStores();

    private static ClusterTabViewModel PodTab()
    {
        var tab = new ClusterTabViewModel(TestObjects.Context)
        {
            SelectedKind = new SidebarKindViewModel(TestObjects.PodDescriptor, "workload"),
        };
        tab.Apply(TestObjects.Added(TestObjects.Pod("payments", "checkout-a")));
        tab.Client = TestObjects.OfflineClient();
        tab.SelectedRow = tab.Rows[0];
        tab.SetSelectedRows([tab.Rows[0]]);
        return tab;
    }

    private static List<PaletteItem> PaletteItems(MainWindowViewModel shell)
    {
        shell.Palette.Open();
        var items = shell.Palette.FilteredItems.ToList();
        shell.Palette.Close();
        return items;
    }

    [Test]
    public async Task The_setting_is_off_by_default_and_round_trips_by_context_name()
    {
        await Assert.That(App.LoadSettings().ReadOnlyContexts).IsEmpty();

        App.Update(s => s with { ReadOnlyContexts = ["prod-eu", "", "prod-eu", "  ", "staging"] });

        // Blanks and repeats are not contexts; the names themselves are kept exactly.
        await Assert.That(App.LoadSettings().ReadOnlyContexts).IsEquivalentTo(["prod-eu", "staging"]);
    }

    [Test]
    public async Task The_shell_switch_persists_and_reaches_every_open_tab_on_the_context()
    {
        var shell = new MainWindowViewModel();
        var tab = PodTab();
        shell.Tabs.Add(tab);
        shell.SelectedTab = tab;

        // Off by default — the test context's name ("test-cluster") would not be guessed as
        // production, but the switch is never a guess either way.
        await Assert.That(tab.IsReadOnly).IsFalse();

        shell.SetReadOnly(tab.Context, true);

        await Assert.That(tab.IsReadOnly).IsTrue();
        await Assert.That(tab.Client!.IsReadOnly).IsTrue();
        await Assert.That(App.LoadSettings().ReadOnlyContexts).IsEquivalentTo([TestObjects.Context.Name]);

        // A later session stamps the tab from the saved preference.
        var nextShell = new MainWindowViewModel();
        var nextTab = new ClusterTabViewModel(TestObjects.Context);
        nextShell.Tabs.Add(nextTab);
        await Assert.That(nextTab.IsReadOnly).IsTrue();

        shell.SetReadOnly(tab.Context, false);

        await Assert.That(tab.IsReadOnly).IsFalse();
        await Assert.That(tab.Client!.IsReadOnly).IsFalse();
        await Assert.That(App.LoadSettings().ReadOnlyContexts).IsEmpty();
    }

    [Test]
    public async Task A_read_only_tab_disables_every_changing_row_action_and_keeps_the_reading_ones()
    {
        var tab = PodTab();
        await Assert.That(tab.DeleteSelectedCommand.CanExecute(null)).IsTrue();
        await Assert.That(tab.ExecIntoSelectedCommand.CanExecute(null)).IsTrue();
        await Assert.That(tab.ExecInMyTerminalCommand.CanExecute(null)).IsTrue();
        await Assert.That(tab.NewYamlCommand.CanExecute(null)).IsTrue();
        await Assert.That(tab.WriteActionTip).IsNull();

        tab.IsReadOnly = true;

        // Disabled, never a silent no-op (UI rule 9), and the tooltip says why.
        await Assert.That(tab.DeleteSelectedCommand.CanExecute(null)).IsFalse();
        await Assert.That(tab.ExecIntoSelectedCommand.CanExecute(null)).IsFalse();
        await Assert.That(tab.ExecInMyTerminalCommand.CanExecute(null)).IsFalse();
        await Assert.That(tab.NewYamlCommand.CanExecute(null)).IsFalse();
        await Assert.That(tab.OpenYamlFileCommand.CanExecute(null)).IsFalse();
        await Assert.That(tab.WriteActionTip).IsEqualTo(ClusterTabViewModel.ReadOnlyTip);
        await Assert.That(tab.DeleteRowActionTip).IsEqualTo(ClusterTabViewModel.ReadOnlyTip);
        await Assert.That(tab.RestartRowActionTip).IsEqualTo(ClusterTabViewModel.ReadOnlyTip);

        // Reading stays: logs, the YAML view, port-forward.
        await Assert.That(tab.OpenLogsCommand.CanExecute(null)).IsTrue();
        await Assert.That(tab.EditSelectedYamlCommand.CanExecute(null)).IsTrue();
        await Assert.That(tab.PortForwardSelectedCommand.CanExecute(null)).IsTrue();

        // And the client is the backstop: the same switch, on the connection.
        await Assert.That(tab.Client!.IsReadOnly).IsTrue();

        tab.IsReadOnly = false;
        await Assert.That(tab.DeleteSelectedCommand.CanExecute(null)).IsTrue();
        await Assert.That(tab.ExecIntoSelectedCommand.CanExecute(null)).IsTrue();
    }

    [Test]
    public async Task A_delete_reached_some_other_way_arms_nothing_on_a_read_only_tab()
    {
        var tab = PodTab();
        tab.IsReadOnly = true;

        // RelayCommand.Execute does not consult CanExecute, so this is the path a caller that
        // skipped the check would take: nothing is armed, nothing can be confirmed.
        tab.DeleteSelectedCommand.Execute(null);

        await Assert.That(tab.PendingRowAction).IsNull();
    }

    [Test]
    public async Task An_action_armed_before_the_switch_goes_on_is_dropped()
    {
        App.Update(s => s with { ConfirmDeletes = true });
        var tab = PodTab();
        tab.DeleteSelectedCommand.Execute(null);
        await Assert.That(tab.PendingRowAction).IsNotNull();

        tab.IsReadOnly = true;

        await Assert.That(tab.PendingRowAction).IsNull();
    }

    [Test]
    public async Task The_yaml_editor_opens_to_read_and_cannot_apply_or_delete()
    {
        var tab = PodTab();
        tab.IsReadOnly = true;

        tab.EditSelectedYamlCommand.Execute(null);
        var editor = (YamlEditorTabViewModel)tab.SelectedInspectorTab!;

        await Assert.That(editor.IsReadOnly).IsTrue();
        await Assert.That(editor.ApplyCommand.CanExecute(null)).IsFalse();
        await Assert.That(editor.RequestDeleteCommand.CanExecute(null)).IsFalse();
        await Assert.That(editor.ApplyButtonTip).IsEqualTo(ClusterTabViewModel.ReadOnlyTip);
        await Assert.That(editor.ReloadCommand.CanExecute(null)).IsTrue();

        // The pane follows the switch while it is open.
        tab.IsReadOnly = false;
        await Assert.That(editor.IsReadOnly).IsFalse();
        await Assert.That(editor.ApplyCommand.CanExecute(null)).IsTrue();
        await Assert.That(editor.RequestDeleteCommand.CanExecute(null)).IsTrue();
    }

    [Test]
    public async Task The_applications_mode_disables_sync_and_restart_on_a_read_only_cluster()
    {
        var shell = new MainWindowViewModel();
        var tab = new ClusterTabViewModel(ClusterContext.Demo);
        tab.ConnectCommand.Execute(null);
        shell.Tabs.Add(tab);
        shell.SelectedTab = tab;
        shell.Mode = ShellMode.Applications;
        var list = tab.Applications;
        list.SelectedRow = list.Rows.First(r => r.Entry.Argo?.Name == "checkout");
        await Assert.That(list.SyncSelectedCommand.CanExecute(null)).IsTrue();
        await Assert.That(list.RestartSelectedCommand.CanExecute(null)).IsTrue();

        // The demo cluster takes the switch too; it only disables more.
        shell.SetReadOnly(tab.Context, true);

        await Assert.That(list.SyncSelectedCommand.CanExecute(null)).IsFalse();
        await Assert.That(list.SyncSelectedWithPruneCommand.CanExecute(null)).IsFalse();
        await Assert.That(list.RefreshSelectedCommand.CanExecute(null)).IsFalse();
        await Assert.That(list.RestartSelectedCommand.CanExecute(null)).IsFalse();
        await Assert.That(list.WriteActionTip).IsEqualTo(ClusterTabViewModel.ReadOnlyTip);
        await Assert.That(tab.CanSyncSelectedArgoApplication).IsFalse();

        // Reading stays.
        await Assert.That(list.ShowSelectedInResourcesCommand.CanExecute(null)).IsTrue();
    }

    [Test]
    public async Task The_palette_offers_the_switch_for_the_cluster_in_front_and_it_toggles()
    {
        var shell = new MainWindowViewModel();
        var tab = PodTab();
        shell.Tabs.Add(tab);
        shell.SelectedTab = tab;
        shell.Mode = ShellMode.Resources;
        var make = CommandCatalog.Get(CommandId.MakeReadOnly).Title;
        var allow = CommandCatalog.Get(CommandId.AllowChanges).Title;

        var before = PaletteItems(shell);
        await Assert.That(before.Select(i => i.Title)).Contains(make);
        await Assert.That(before.Select(i => i.Title)).DoesNotContain(allow);
        await Assert.That(before.Select(i => i.Title)).Contains(CommandCatalog.Get(CommandId.Exec).Title);

        before.Single(i => i.Title == make).Execute!();

        await Assert.That(tab.IsReadOnly).IsTrue();
        var after = PaletteItems(shell);
        await Assert.That(after.Select(i => i.Title)).Contains(allow);
        await Assert.That(after.Select(i => i.Title)).DoesNotContain(make);

        // A palette row that would refuse is not offered (Exec on a read-only cluster).
        await Assert.That(after.Select(i => i.Title)).DoesNotContain(CommandCatalog.Get(CommandId.Exec).Title);

        after.Single(i => i.Title == allow).Execute!();
        await Assert.That(tab.IsReadOnly).IsFalse();
    }
}

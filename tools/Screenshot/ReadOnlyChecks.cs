using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KubeNimbus.App.ViewModels;
using KubeNimbus.App.Views;

namespace KubeNimbus.Screenshot;

/// <summary>
/// #464, the read-only tab: the lock on the cluster tab is the one mark that says so, and every
/// changing action is disabled with the sentence that says why while the reading ones stay
/// enabled. Checked on the real views, because a binding that resolves to nothing renders an
/// enabled menu item as convincingly as a correct one.
/// </summary>
internal static class ReadOnlyChecks
{
    private static readonly string[] Disabled = ["Exec", "Exec in my terminal", "Delete…"];
    private static readonly string[] Enabled = ["Logs", "Port-forward", "Edit YAML"];

    internal static void Tab(Window window)
    {
        var tabView = window.GetVisualDescendants().OfType<ClusterTabView>().First(v => v.IsEffectivelyVisible);
        var tab = (ClusterTabViewModel)tabView.DataContext!;
        if (!tab.IsReadOnly)
            throw new InvalidOperationException("The read-only scenario's tab is not read-only.");

        // Exactly one mark, on the tab strip (UI rule 20).
        var marks = window.GetVisualDescendants().OfType<PathIcon>()
            .Where(p => p.Name == "ReadOnlyMark" && p.IsEffectivelyVisible).ToList();
        if (marks.Count != 1)
            throw new InvalidOperationException($"A read-only tab should draw one lock on the tab strip, not {marks.Count}.");

        // The editor in the dock: open to read, Apply and Delete off and saying why.
        var editor = window.GetVisualDescendants().OfType<YamlEditorView>().First(v => v.IsEffectivelyVisible);
        var buttons = editor.GetVisualDescendants().OfType<Button>().Where(b => b.IsVisible).ToList();
        var apply = buttons.First(b => b.Command == ((YamlEditorTabViewModel)editor.DataContext!).ApplyCommand);
        var delete = buttons.First(b => b.Command == ((YamlEditorTabViewModel)editor.DataContext!).RequestDeleteCommand);
        foreach (var button in new[] { apply, delete })
        {
            if (button.IsEffectivelyEnabled)
                throw new InvalidOperationException($"The editor's {button.Content ?? "Delete"} is enabled on a read-only cluster.");
            if (ToolTip.GetTip(button) as string != ClusterTabViewModel.ReadOnlyTip || !ToolTip.GetShowOnDisabled(button))
                throw new InvalidOperationException("A disabled editor action on a read-only cluster should say why, and show it while disabled.");
        }

        // The row menu, opened over the selected pod row.
        var grid = tabView.GetVisualDescendants().OfType<DataGrid>().First(g => g.Name == "ResourceGrid");
        tab.SelectedRow = tab.VisibleRows.First();
        tab.SetSelectedRows([tab.SelectedRow!]);
        Dispatcher.UIThread.RunJobs();
        var flyout = (MenuFlyout)grid.ContextFlyout!;
        flyout.ShowAt(grid);
        Dispatcher.UIThread.RunJobs();
        try
        {
            var items = flyout.Items.OfType<MenuItem>().ToList();
            MenuItem Item(string header) => items.FirstOrDefault(i => (i.Header as string) == header)
                ?? throw new InvalidOperationException($"The row menu has no {header} item.");

            foreach (var header in Disabled)
            {
                var item = Item(header);
                if (item.IsEffectivelyEnabled)
                    throw new InvalidOperationException($"{header} is enabled on a read-only cluster.");
                if (ToolTip.GetTip(item) as string != ClusterTabViewModel.ReadOnlyTip)
                    throw new InvalidOperationException($"{header} is disabled on a read-only cluster without saying why.");
            }

            foreach (var header in Enabled)
            {
                if (!Item(header).IsEffectivelyEnabled)
                    throw new InvalidOperationException($"{header} reads the cluster and should stay enabled when it is read-only.");
            }
        }
        finally
        {
            flyout.Hide();
            Dispatcher.UIThread.RunJobs();
        }

        Console.WriteLine("Read-only tab passed (one lock on the tab, Apply/Delete/Exec off with the reason, Logs/Port-forward/Edit YAML on).");
    }
}

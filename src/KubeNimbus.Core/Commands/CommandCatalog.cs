namespace KubeNimbus.Core.Commands;

/// <summary>
/// The single source of truth for every command and documented keyboard gesture in
/// kubeNimbus. The window's key bindings, the Ctrl/Cmd+K palette, the F1 cheat sheet
/// and the published shortcut reference are all projections of this list — adding a
/// shortcut is one entry here, not four hand-kept copies.
///
/// <para>
/// The bar for an entry is unchanged from the hand-written list this replaced: every
/// row is a real gesture or interaction handled somewhere in the app, never
/// aspirational documentation. A cheat sheet that lists a key which does nothing is
/// worse than one that omits it.
/// </para>
///
/// <para>
/// The palette is a partial projection, deliberately. Its context-dependent rows —
/// the selected pod's logs/exec/port-forward, the open cluster tabs, the fleet toggle
/// — are built in the App layer because they only exist when they apply, and a palette
/// entry that matches a search and then refuses to run is worse than no match. What
/// comes from here is their identity, title and shortcut text, so those cannot drift
/// from the sheet.
/// </para>
/// </summary>
public static class CommandCatalog
{
    private const ChordModifiers Cmd = ChordModifiers.Command;
    private const ChordModifiers LiteralCtrl = ChordModifiers.Control;

    private const CommandSurface Everywhere =
        CommandSurface.WindowBinding | CommandSurface.Palette | CommandSurface.CheatSheet;

    /// <summary>
    /// Handled by a pane's own key handler (or by a mouse gesture), so no window
    /// binding is emitted — but still a documented shortcut.
    /// </summary>
    private const CommandSurface SheetOnly = CommandSurface.CheatSheet;

    private const CommandSurface PaletteAndSheet = CommandSurface.Palette | CommandSurface.CheatSheet;

    /// <summary>
    /// Reachable by name from the palette, and nowhere in the cheat sheet. This is the
    /// right home for an action with no gesture at all: F1 is a *keyboard* reference,
    /// and a row reading "Edit YAML — —" tells the reader nothing while pushing the
    /// rows that do carry a key further down the page. The palette's own hint (and the
    /// sheet's Ctrl/Cmd+K row) is how these are found.
    /// </summary>
    private const CommandSurface PaletteOnly = CommandSurface.Palette;

    /// <summary>Every descriptor, in the order the cheat sheet and docs list them.</summary>
    public static IReadOnlyList<CommandDescriptor> All { get; } =
    [
        // ------------------------------------------------------------- Clusters
        new()
        {
            Id = CommandId.ClusterSwitcher,
            Title = "Switch cluster…",
            CheatTitle = "Switch or open a cluster",
            Category = CommandCategory.Clusters,
            IconKey = "SwapHorizontalIconGeometry",
            // Its own gesture rather than a palette entry: switching cluster is the
            // most frequent navigation in a multi-cluster session, and every
            // comparable tool gives it one (k9s `:ctx`, kubectx).
            Chord = new(CommandKey.P, Cmd),
            Surfaces = Everywhere,
        },
        new()
        {
            Id = CommandId.GoToTabByNumber,
            Title = "Jump to cluster tab 1–9",
            Category = CommandCategory.Clusters,
            IconKey = "LayersIconGeometry",
            // A range, not a chord: nine bindings registered in a loop from the
            // resolved modifier (UI rule 4 — never nine XAML KeyBindings).
            GestureNote = "{cmd}+1 … {cmd}+9",
            Surfaces = SheetOnly,
        },
        new()
        {
            Id = CommandId.NewClusterTab,
            Title = "New cluster tab",
            Category = CommandCategory.Clusters,
            IconKey = "PlusIconGeometry",
            // Cmd+T on macOS, Ctrl+T elsewhere: every tabbed app's new-tab chord. It opens
            // the switcher, which is where a new tab's cluster is picked. In the exec
            // terminal Ctrl+T is the shell's (transpose), and the window binding yields
            // there (CommandBindings.ShellOwns); Cmd+T is not a shell key. Not a palette row:
            // the palette's "Switch cluster…" is the same switcher.
            Chord = new(CommandKey.T, Cmd),
            Surfaces = CommandSurface.WindowBinding | CommandSurface.CheatSheet,
        },
        new()
        {
            Id = CommandId.CloseClusterTab,
            Title = "Close cluster tab",
            Category = CommandCategory.Clusters,
            IconKey = "CloseIconGeometry",
            // Cmd+W / Ctrl+W, the close-tab chord of every tabbed app. It closes the cluster
            // tab in front, as its × does (port-forwards through it stop with it), and on the
            // last tab it leaves the empty shell rather than closing the window: this app
            // has one window, and closing it would quit. Ctrl+W in the exec terminal is the
            // shell's (delete word) and the binding yields there, as Ctrl+T's does.
            Chord = new(CommandKey.W, Cmd),
            Surfaces = Everywhere,
        },
        new()
        {
            Id = CommandId.OpenDemoCluster,
            Title = "Explore the demo cluster",
            CheatTitle = "Open the demo cluster",
            Category = CommandCategory.Clusters,
            IconKey = "LayersIconGeometry",
            Surfaces = PaletteOnly,
        },
        new()
        {
            Id = CommandId.OpenKubeconfigFile,
            Title = "Open kubeconfig file…",
            Category = CommandCategory.Clusters,
            IconKey = "OpenInNewIconGeometry",
            Surfaces = PaletteOnly,
        },
        new()
        {
            Id = CommandId.RescanKubeconfig,
            Title = "Rescan kubeconfig",
            Category = CommandCategory.Clusters,
            IconKey = "RefreshIconGeometry",
            Surfaces = PaletteOnly,
        },
        new()
        {
            Id = CommandId.AddKubeconfigFolder,
            Title = "Add kubeconfig folder…",
            Category = CommandCategory.Clusters,
            IconKey = "OpenInNewIconGeometry",
            Surfaces = PaletteOnly,
        },
        new()
        {
            Id = CommandId.ReconnectCluster,
            Title = "Reconnect",
            CheatTitle = "Re-read the kubeconfig and reconnect the cluster tab",
            Category = CommandCategory.Clusters,
            IconKey = "RefreshIconGeometry",
            // No chord: it is the answer to an expired session, reached from the warning
            // or the failure page that says so, or by name here.
            Surfaces = PaletteOnly,
        },
        new()
        {
            Id = CommandId.OpenTerminal,
            Title = "Open a terminal on this cluster",
            Category = CommandCategory.Clusters,
            IconKey = "ConsoleIconGeometry",
            // No chord, deliberately. It is a deliberate errand rather than a
            // navigation gesture, and the free chords left in this app are worth more
            // to things reached dozens of times a session.
            Surfaces = PaletteOnly,
        },
        new()
        {
            Id = CommandId.SetEnvironment,
            Title = "Set the cluster's environment",
            CheatTitle = "Correct a cluster's environment colour",
            Category = CommandCategory.Clusters,
            IconKey = "TagIconGeometry",
            GestureNote = "Right-click a cluster tab",
            Surfaces = SheetOnly,
        },
        new()
        {
            // A name of the user's own for a context, display only: the kubeconfig is never
            // written (cluster-switcher.md, "Renaming a cluster"). Offered for the cluster in
            // front; the cluster tab's right-click menu carries it too.
            Id = CommandId.RenameCluster,
            Title = "Rename this cluster…",
            CheatTitle = "Give a cluster a short name of your own",
            Category = CommandCategory.Clusters,
            IconKey = "PencilIconGeometry",
            GestureNote = "Right-click a cluster tab",
            Surfaces = CommandSurface.Palette | CommandSurface.CheatSheet,
        },
        new()
        {
            // #464: the read-only switch, per kubeconfig context. Offered for the cluster in
            // front, whichever way it is set; the cluster tab's right-click menu carries it too.
            Id = CommandId.MakeReadOnly,
            Title = "Make this cluster read-only",
            CheatTitle = "Make a cluster read-only, or allow changes again",
            Category = CommandCategory.Clusters,
            IconKey = "LockIconGeometry",
            // The sheet's row covers both directions: the tab's menu item is one check.
            GestureNote = "Right-click a cluster tab",
            Surfaces = CommandSurface.Palette | CommandSurface.CheatSheet,
        },
        new()
        {
            Id = CommandId.AllowChanges,
            Title = "Allow changes on this cluster",
            CheatTitle = "Turn a cluster's read-only switch off",
            Category = CommandCategory.Clusters,
            IconKey = "PencilIconGeometry",
            Surfaces = PaletteOnly,
        },
        new()
        {
            Id = CommandId.ToggleFleetView,
            Title = "Fleet view: aggregate across all clusters",
            CheatTitle = "Aggregate one kind across every connected cluster",
            Category = CommandCategory.Clusters,
            IconKey = "LayersIconGeometry",
            Surfaces = PaletteOnly,
        },

        // ------------------------------------------------------------ Resources
        new()
        {
            Id = CommandId.NamespacePicker,
            Title = "Choose namespace",
            Category = CommandCategory.Resources,
            Chord = new(CommandKey.N, Cmd | ChordModifiers.Shift),
            Surfaces = SheetOnly,
        },
        new()
        {
            Id = CommandId.FilterList,
            Title = "Search the resource list by name",
            Category = CommandCategory.Resources,
            IconKey = "MagnifyIconGeometry",
            // The find-in-list every application binds to this chord, and typing a pod
            // name is the fastest way through a 200-row namespace.
            Chord = new(CommandKey.F, Cmd),
            Surfaces = Everywhere,
        },
        new()
        {
            Id = CommandId.FilterSidebar,
            Title = "Filter the sidebar's resource kinds",
            Category = CommandCategory.Resources,
            IconKey = "MagnifyIconGeometry",
            GestureNote = "Type in the filter box",
            Surfaces = SheetOnly,
        },
        new()
        {
            Id = CommandId.OpenResource,
            Title = "Open the selected resource",
            Category = CommandCategory.Resources,
            Scope = CommandScope.List,
            IconKey = "OpenInNewIconGeometry",
            Chord = new(CommandKey.Enter),
            Surfaces = SheetOnly,
        },
        new()
        {
            Id = CommandId.QuickPeek,
            Title = "Quick-peek the selected resource",
            Category = CommandCategory.Resources,
            Scope = CommandScope.List,
            IconKey = "EyeIconGeometry",
            Chord = new(CommandKey.Space),
            Surfaces = SheetOnly,
        },
        new()
        {
            Id = CommandId.DefaultAction,
            Title = "Default action (pod → logs, resource → YAML, …)",
            Category = CommandCategory.Resources,
            Scope = CommandScope.List,
            IconKey = "PlayIconGeometry",
            GestureNote = "Double-click",
            Surfaces = SheetOnly,
        },
        new()
        {
            Id = CommandId.RowContextMenu,
            Title = "Logs, exec, port-forward, YAML, delete",
            Category = CommandCategory.Resources,
            Scope = CommandScope.List,
            IconKey = "MenuIconGeometry",
            GestureNote = "Right-click a row",
            Surfaces = SheetOnly,
        },
        new()
        {
            Id = CommandId.EditYaml,
            Title = "Edit YAML",
            Category = CommandCategory.Resources,
            Scope = CommandScope.List,
            IconKey = "CodeBracesIconGeometry",
            // The row keys below are single letters, the way k9s has always done it —
            // which is where most people choosing a Kubernetes GUI are coming from.
            // Every one of them used to be a right-click and a menu read away, and the
            // things they reach are what the app is opened for dozens of times a day.
            // Unmodified letters are safe here because the list's own key handler owns
            // them (CommandScope.List): the grid is read-only, so a letter typed into it
            // had nowhere else to go.
            Chord = new(CommandKey.E),
            Surfaces = PaletteAndSheet,
        },
        new()
        {
            Id = CommandId.DeleteResource,
            Title = "Delete resource",
            CheatTitle = "Delete the selected resource (asks to confirm)",
            Category = CommandCategory.Resources,
            Scope = CommandScope.List,
            IconKey = "DeleteIconGeometry",
            // Safe on a bare key only because it arms the confirm strip (UI rule 17) —
            // nothing is deleted by this keystroke. A Mac keyboard has no Delete key (it is
            // fn+⌫), so ⌘⌫ is the gesture there, Finder's and Mail's, and is listed first. It
            // is a list key like Delete, so a text box never sees it as one: ⌘⌫ there is
            // "delete to the line's start" (MacTextKeys).
            Chord = new(CommandKey.Delete),
            MoreChords = [new(new(CommandKey.Backspace, Cmd), ChordScheme.Cmd, Primary: true)],
            Surfaces = PaletteAndSheet,
        },
        new()
        {
            Id = CommandId.RolloutRestart,
            Title = "Rollout restart",
            CheatTitle = "Rollout restart the selected workload (asks to confirm)",
            Category = CommandCategory.Resources,
            Scope = CommandScope.List,
            IconKey = "RestartIconGeometry",
            Chord = new(CommandKey.R),
            Surfaces = PaletteAndSheet,
        },
        new()
        {
            Id = CommandId.FilterListFromRows,
            Title = "Search the list from the rows",
            Category = CommandCategory.Resources,
            Scope = CommandScope.List,
            IconKey = "MagnifyIconGeometry",
            // k9s's and vim's search key, as a second way into the same box Ctrl/Cmd+F
            // reaches. List-scoped rather than an AltChord on FilterList because that one
            // is a window binding, and a window binding on "/" would fire while typing a
            // path into any text box in the app.
            Chord = new(CommandKey.Slash),
            Surfaces = SheetOnly,
        },
        new()
        {
            Id = CommandId.ToggleUnhealthyOnly,
            Title = "Show only unhealthy rows",
            CheatTitle = "Show only what is unhealthy (warnings and errors), with the rows focused; in a text box Ctrl+Z is Undo",
            Category = CommandCategory.Resources,
            Scope = CommandScope.List,
            IconKey = "AlertCircleIconGeometry",
            // k9s's "toggle faults" key, which is where most people choosing a
            // Kubernetes GUI are coming from. List-scoped rather than a window binding
            // because Ctrl+Z anywhere with a text box in it is Undo, and the YAML editor
            // is one keystroke away; the read-only grid has nothing to undo. Literal Ctrl
            // rather than the primary modifier for the same reason on macOS, where
            // Cmd+Z is Undo in every application and Ctrl+Z is exactly k9s's key.
            Chord = new(CommandKey.Z, LiteralCtrl),
            Surfaces = PaletteAndSheet,
        },

        // ----------------------------------------------------------------- Pods
        new()
        {
            Id = CommandId.PodLogs,
            Title = "Logs",
            CheatTitle = "Logs — a pod's, a workload's, or an event's pod; also in detail panes",
            Category = CommandCategory.Pods,
            Scope = CommandScope.List,
            // List-scoped in every list that names pods, not only the resource list:
            // workload detail's and node detail's pod lists match this same row (and
            // PodLogsMaximized's) through RowLogsGesture.MatchLogsKey, and the Events
            // list's L opens the involved pod's logs. Still never a window binding — each
            // of those lists is a read-only grid that owns the bare letter.
            IconKey = "LogsIconGeometry",
            Chord = new(CommandKey.L),
            Surfaces = PaletteAndSheet,
        },
        new()
        {
            Id = CommandId.PodLogsMaximized,
            Title = "Logs, maximized",
            CheatTitle = "Logs, opened full-size over the list (Esc returns to split)",
            Category = CommandCategory.Pods,
            Scope = CommandScope.List,
            IconKey = "FullscreenIconGeometry",
            // The same logs L opens, with the inspector already maximized: a log is read
            // on long lines and far back, and the ~300px dock was one more click away from
            // that every time. Shift rather than a new letter so the pair reads as one
            // gesture, and the row's logs icon takes the same modifier on a click. The
            // "Open logs maximized" preference makes plain L do this too.
            Chord = new(CommandKey.L, ChordModifiers.Shift),
            GestureNote = "Shift+click a row's logs icon",
            Surfaces = PaletteAndSheet,
        },
        new()
        {
            Id = CommandId.LogsPalette,
            Title = "Logs: find a pod or workload…",
            CheatTitle = "Logs of any pod or workload",
            Category = CommandCategory.Pods,
            IconKey = "LogsIconGeometry",
            // The palette, opened already narrowed to the tab's pods and workloads. A
            // window binding, not a list key like L: it has to work with focus in the
            // sidebar, the inspector or nowhere. Not inside the exec terminal, whose shell
            // owns Ctrl+Shift+L (#222), so the sheet no longer says "from anywhere". Shift because Cmd+L is the address bar in every browser and
            // Ctrl+L clears a terminal; nothing else in the app is on Ctrl/Cmd+Shift+L.
            Chord = new(CommandKey.L, Cmd | ChordModifiers.Shift),
            Surfaces = Everywhere,
        },
        new()
        {
            Id = CommandId.PreviousLogs,
            Title = "Previous logs (crashed container)",
            Category = CommandCategory.Pods,
            Scope = CommandScope.List,
            IconKey = "LogsIconGeometry",
            Chord = new(CommandKey.P),
            Surfaces = PaletteAndSheet,
        },
        new()
        {
            Id = CommandId.Exec,
            Title = "Exec into a container",
            CheatTitle = "Shell into the pod — or scale a Deployment/StatefulSet",
            Category = CommandCategory.Pods,
            Scope = CommandScope.List,
            IconKey = "ConsoleIconGeometry",
            // One key, two meanings by kind, exactly as in k9s: a pod has no replica
            // count and a Deployment has no shell, so the key is never ambiguous about
            // the row it is pressed on.
            Chord = new(CommandKey.S),
            Surfaces = PaletteAndSheet,
        },
        new()
        {
            Id = CommandId.PortForward,
            Title = "Port-forward",
            Category = CommandCategory.Pods,
            Scope = CommandScope.List,
            IconKey = "SwapHorizontalIconGeometry",
            Chord = new(CommandKey.F),
            Surfaces = PaletteAndSheet,
        },
        new()
        {
            // Every running forward, whichever tab started it — offered only while one runs.
            Id = CommandId.PortForwards,
            Title = "Port-forwards",
            Category = CommandCategory.Pods,
            IconKey = "SwapHorizontalIconGeometry",
            Surfaces = PaletteOnly,
        },

        new()
        {
            Id = CommandId.ExecInterrupt,
            Title = "Interrupt a command in the exec pane",
            Category = CommandCategory.Pods,
            Scope = CommandScope.Exec,
            IconKey = "ConsoleIconGeometry",
            // Literal Ctrl, NOT the primary modifier — the one place the platform rule
            // is deliberately not applied. ^C is a terminal control character, and an
            // interrupt is Control on macOS too; Cmd+C there is Copy, which is what the
            // exec pane leaves it as.
            Chord = new(CommandKey.C, LiteralCtrl),
            Surfaces = SheetOnly,
        },
        new()
        {
            Id = CommandId.ExecEndInput,
            Title = "End input / exit the shell",
            Category = CommandCategory.Pods,
            Scope = CommandScope.Exec,
            IconKey = "ConsoleIconGeometry",
            Chord = new(CommandKey.D, LiteralCtrl),
            Surfaces = SheetOnly,
        },
        new()
        {
            Id = CommandId.ExecComplete,
            Title = "Complete a command in the exec pane",
            Category = CommandCategory.Pods,
            Scope = CommandScope.Exec,
            IconKey = "ConsoleIconGeometry",
            Chord = new(CommandKey.Tab),
            Surfaces = SheetOnly,
        },
        new()
        {
            // Shift, and literal Ctrl again, for the same reason as the interrupt above:
            // the terminal owns plain Ctrl+C, so the clipboard pair moves up one
            // modifier exactly as it does in every terminal emulator. Nothing else in
            // the app is on Ctrl+Shift, and these are handled in the exec pane only.
            Id = CommandId.ExecCopy,
            Title = "Copy the terminal selection",
            Category = CommandCategory.Pods,
            Scope = CommandScope.Exec,
            IconKey = "ConsoleIconGeometry",
            Chord = new(CommandKey.C, LiteralCtrl | ChordModifiers.Shift),
            Surfaces = SheetOnly,
        },
        new()
        {
            Id = CommandId.ExecPaste,
            Title = "Paste into the terminal",
            Category = CommandCategory.Pods,
            Scope = CommandScope.Exec,
            IconKey = "ConsoleIconGeometry",
            Chord = new(CommandKey.V, LiteralCtrl | ChordModifiers.Shift),
            Surfaces = SheetOnly,
        },

        // ---------------------------------------------------------------- Tools
        new()
        {
            Id = CommandId.HelmReleases,
            Title = "Helm releases",
            Category = CommandCategory.Tools,
            IconKey = "CubeOutlineIconGeometry",
            Surfaces = PaletteOnly,
        },
        new()
        {
            Id = CommandId.AccessReview,
            Title = "Access review — my permissions",
            Category = CommandCategory.Tools,
            IconKey = "AccountMultipleIconGeometry",
            Surfaces = PaletteOnly,
        },
        new()
        {
            Id = CommandId.WhoCan,
            Title = "Access review — who can do X?",
            Category = CommandCategory.Tools,
            IconKey = "AccountMultipleIconGeometry",
            Surfaces = PaletteOnly,
        },

        // ----------------------------------------------------------------- View
        new()
        {
            Id = CommandId.ShowApplications,
            Title = "Applications mode",
            CheatTitle = "Show the Applications list: every app's health and why",
            Category = CommandCategory.View,
            IconKey = "ApplicationsIconGeometry",
            Chord = new(CommandKey.A, Cmd | ChordModifiers.Shift),
            Surfaces = Everywhere,
        },
        new()
        {
            Id = CommandId.ShowResources,
            Title = "Resources mode",
            CheatTitle = "Show the Resources explorer: kinds, lists and the inspector",
            Category = CommandCategory.View,
            IconKey = "LayersIconGeometry",
            Chord = new(CommandKey.R, Cmd | ChordModifiers.Shift),
            Surfaces = Everywhere,
        },
        new()
        {
            // The page's own key handler, like the list keys: Esc from anywhere on the page but
            // a text box, whose Esc is its own. ⌘[ on the Cmd scheme too, every Mac app's back
            // gesture (Safari, Finder, Xcode); it is no text key, so it goes back from the log
            // filter as well. No ⌘]: the page has no forward history to go to.
            Id = CommandId.BackToApplications,
            Title = "Back to the Applications list",
            CheatTitle = "Back from an application's page to the list",
            Category = CommandCategory.View,
            Scope = CommandScope.Page,
            IconKey = "ApplicationsIconGeometry",
            Chord = new(CommandKey.Escape),
            MoreChords = [new(new(CommandKey.OpenBracket, Cmd), ChordScheme.Cmd)],
            Surfaces = SheetOnly,
        },
        new()
        {
            Id = CommandId.CommandPalette,
            Title = "Open the command palette",
            Category = CommandCategory.View,
            IconKey = "MagnifyIconGeometry",
            Chord = new(CommandKey.K, Cmd),
            Surfaces = CommandSurface.WindowBinding | CommandSurface.CheatSheet,
        },
        new()
        {
            Id = CommandId.ToggleAdvancedView,
            Title = "Advanced view",
            CheatTitle = "Show every resource kind in the sidebar, or only the everyday ones",
            Category = CommandCategory.View,
            IconKey = "EyePlusIconGeometry",
            GestureNote = "The eye-plus icon, top of the sidebar",
            Surfaces = PaletteAndSheet,
        },
        new()
        {
            Id = CommandId.ToggleSidebar,
            Title = "Show or hide the resource sidebar",
            Category = CommandCategory.View,
            IconKey = "SidebarToggleIconGeometry",
            Chord = new(CommandKey.B, Cmd),
            Surfaces = Everywhere,
        },
        new()
        {
            Id = CommandId.MaximizeInspector,
            Title = "Maximize the inspector over the list",
            Category = CommandCategory.View,
            IconKey = "FullscreenIconGeometry",
            GestureNote = "The inspector's expand icon; Esc restores",
            Surfaces = SheetOnly,
        },
        new()
        {
            // A tab's close button is a pointer target and not a Tab stop (it made each tab
            // two stops one way and one the other), so the keyboard closes the tab that has
            // focus instead (#236). Handled by the two strips' own key handlers, so a bare
            // Delete anywhere else keeps its meaning (the list's Delete arms a confirm).
            // A Mac keyboard has no Delete key (⌦ is fn+⌫), so the Cmd scheme also takes a
            // bare ⌫ on a focused tab, listed first; a strip is no text control, so it never
            // reaches one as "delete a character".
            Id = CommandId.CloseFocusedTab,
            Title = "Close the focused tab",
            CheatTitle = "Close the focused cluster tab or dock tab",
            Category = CommandCategory.View,
            IconKey = "CloseIconGeometry",
            Chord = new(CommandKey.Delete),
            MoreChords = [new(new(CommandKey.Backspace), ChordScheme.Cmd, Primary: true)],
            Surfaces = SheetOnly,
        },
        new()
        {
            // The YAML editor indents on Tab and the exec terminal sends Tab to the shell
            // (completion), so Tab can never leave either, and a keyboard-only user had no
            // way out of them (ENG-4). Ctrl+Tab is the convention for leaving a control
            // that takes Tab, and neither the editor nor a shell gives it a meaning. Literal
            // Ctrl, for the exec pane's reason: Cmd+Tab on macOS is the app switcher.
            Id = CommandId.LeaveEditor,
            Title = "Move focus out of the YAML editor or the terminal",
            Category = CommandCategory.View,
            Scope = CommandScope.Editor,
            IconKey = "ConsoleIconGeometry",
            Chord = new(CommandKey.Tab, LiteralCtrl),
            AltChord = new(CommandKey.Tab, LiteralCtrl | ChordModifiers.Shift),
            Surfaces = SheetOnly,
        },
        new()
        {
            Id = CommandId.ToggleTheme,
            Title = "Toggle light/dark theme",
            Category = CommandCategory.View,
            IconKey = "WeatherNightIconGeometry",
            Surfaces = PaletteOnly,
        },
        new()
        {
            Id = CommandId.Preferences,
            Title = "Preferences…",
            Category = CommandCategory.View,
            IconKey = "CogIconGeometry",
            // The standard gesture on every platform, and the one macOS puts under
            // Cmd+, by convention.
            Chord = new(CommandKey.Comma, Cmd),
            Surfaces = Everywhere,
        },
        new()
        {
            Id = CommandId.ShortcutsWindow,
            Title = "Keyboard shortcuts",
            CheatTitle = "Show this cheat sheet",
            Category = CommandCategory.View,
            IconKey = "HelpCircleIconGeometry",
            Chord = new(CommandKey.F1),
            Surfaces = Everywhere,
        },
        new()
        {
            Id = CommandId.About,
            Title = "About kubeNimbus",
            Category = CommandCategory.View,
            IconKey = "HelpCircleIconGeometry",
            Surfaces = PaletteOnly,
        },
        new()
        {
            Id = CommandId.RefreshList,
            Title = "Refresh the list",
            Category = CommandCategory.Resources,
            IconKey = "RefreshIconGeometry",
            Chord = new(CommandKey.R, Cmd),
            Surfaces = Everywhere,
        },
        new()
        {
            // FEAT-12: an empty YAML editor, applied through the same preview as any edit.
            // The ☰ menu carries it too (UI rule 15); it has no gesture of its own.
            Id = CommandId.NewYaml,
            Title = "New resource from YAML…",
            Category = CommandCategory.Resources,
            IconKey = "CodeBracesIconGeometry",
            Surfaces = PaletteOnly,
        },
        new()
        {
            // #301 (FEAT-12): New YAML…, filled from a local file the user picks. The ☰ menu
            // carries it beside New YAML…; no gesture of its own.
            Id = CommandId.OpenYamlFile,
            Title = "Open a YAML file…",
            Category = CommandCategory.Resources,
            IconKey = "CodeBracesIconGeometry",
            Surfaces = PaletteOnly,
        },
        new()
        {
            // #301: the column chooser from the keyboard. A right click on a column header
            // opens it too, but a header is not a keyboard stop.
            Id = CommandId.ChooseListColumns,
            Title = "Choose the list's columns…",
            Category = CommandCategory.Resources,
            IconKey = "EyeIconGeometry",
            Surfaces = PaletteOnly,
        },
        new()
        {
            // FEAT-13: the column chooser's way back, for the list on screen. The chooser
            // itself is a right click on a column header.
            Id = CommandId.ResetListColumns,
            Title = "Reset the list's columns",
            Category = CommandCategory.Resources,
            IconKey = "RefreshIconGeometry",
            Surfaces = PaletteOnly,
        },
        new()
        {
            Id = CommandId.ApplyYaml,
            // The editor's button reads "Review…" while "Preview before applying" is on (the
            // default) and "Apply" when it is off (FEAT-69); the key is that button either way.
            Title = "Review, then apply, the edited YAML",
            Category = CommandCategory.Resources,
            Scope = CommandScope.Editor,
            IconKey = "ContentSaveIconGeometry",
            Chord = new(CommandKey.S, Cmd),
            Surfaces = SheetOnly,
        },
        new()
        {
            Id = CommandId.FollowLogs,
            Title = "Follow the log stream",
            Category = CommandCategory.Pods,
            IconKey = "PlayIconGeometry",
            GestureNote = "The Follow toggle, above the log pane",
            Surfaces = SheetOnly,
        },
        new()
        {
            Id = CommandId.LogSearchStep,
            Title = "Next / previous log search match",
            CheatTitle = "Step through a log search's matches (the funnel filters instead)",
            Category = CommandCategory.Pods,
            IconKey = "MagnifyIconGeometry",
            // Keys of the log panes' search box, not window or list chords: Enter belongs to
            // that box only while it has focus, which is why this is a note rather than a
            // Chord the window would bind. Esc there empties the box.
            GestureNote = "{key:Enter} / {key:Shift+Enter} in a log pane's search box",
            Surfaces = SheetOnly,
        },
        new()
        {
            Id = CommandId.LogSearchOptions,
            Title = "Log search: regular expression / match case / pin",
            CheatTitle = "Search a log with a regular expression or matching case, or pin the search as a highlight (!word hides lines)",
            Category = CommandCategory.Pods,
            IconKey = "MagnifyIconGeometry",
            // VS Code's find-widget keys, and like Enter above they belong to the box.
            GestureNote = "{key:Alt+R} / {key:Alt+C} / {key:Alt+P} in a log pane's search box",
            Surfaces = SheetOnly,
        },
        new()
        {
            Id = CommandId.LogProblemStep,
            Title = "Previous / next error in a log",
            CheatTitle = "Jump to the latest error in a log, then the ones before it",
            Category = CommandCategory.Pods,
            IconKey = "AlertCircleIconGeometry",
            // A pane key, not a window chord: Alt+arrows mean nothing to the rest of the window
            // and belong to whichever log pane has focus.
            GestureNote = "{key:Alt+Up} / {key:Alt+Down} in a log pane, or click its error count",
            Surfaces = SheetOnly,
        },
        new()
        {
            // A log pane is one Tab stop, the list (ENG-4), so a keyboard user reached the lines
            // and no further: selecting one and opening a JSON line were pointer gestures
            // (#236). Keys of the focused log list, not window chords: the arrows scroll and
            // Enter means something else everywhere else.
            Id = CommandId.LogLineKeys,
            Title = "Move to a log line / open a JSON line",
            CheatTitle = "Move to a line in a focused log pane, and open or close a JSON line's fields",
            Category = CommandCategory.Pods,
            IconKey = "LogsIconGeometry",
            GestureNote = "{key:Up} / {key:Down}, {key:Home} / {key:End} in a focused log pane; {key:Enter} opens a JSON line",
            Surfaces = SheetOnly,
        },
        new()
        {
            // The line the keys are on; a text selection made with the pointer still copies
            // through the line's own Copy. A list key like the one above, so a text box keeps
            // its own Copy.
            Id = CommandId.CopyLogLine,
            Title = "Copy the log line the keys are on",
            Category = CommandCategory.Pods,
            IconKey = "ContentCopyIconGeometry",
            Chord = new(CommandKey.C, Cmd),
            Surfaces = SheetOnly,
        },
        new()
        {
            Id = CommandId.ReorderTabs,
            Title = "Reorder cluster tabs",
            Category = CommandCategory.Clusters,
            IconKey = "SwapHorizontalIconGeometry",
            GestureNote = "Drag tab",
            Surfaces = SheetOnly,
        },
    ];

    /// <summary>Looks a descriptor up by id. Throws when it is missing — the id is a compile-time enum.</summary>
    public static CommandDescriptor Get(CommandId id) =>
        All.FirstOrDefault(d => d.Id == id)
        ?? throw new KeyNotFoundException($"No command descriptor for {id}.");

    /// <summary>Every descriptor that appears on a given surface, in catalog order.</summary>
    public static IEnumerable<CommandDescriptor> On(CommandSurface surface) =>
        All.Where(d => d.In(surface));

    /// <summary>A command's primary chord on a scheme, or null when it has none (palette-only actions).</summary>
    public static Chord? ChordFor(CommandId id, ChordScheme scheme) => Get(id).PrimaryChordFor(scheme);

    /// <summary>A command's palette/menu title, so no call site retypes it.</summary>
    public static string TitleFor(CommandId id) => Get(id).Title;

    /// <summary>
    /// The cheat sheet's sections, in catalog order, each with the rows filed under it.
    /// Empty categories are dropped rather than rendered as a heading over nothing.
    /// </summary>
    public static IEnumerable<(CommandCategory Category, IReadOnlyList<CommandDescriptor> Rows)> CheatSheetSections()
    {
        foreach (var category in Enum.GetValues<CommandCategory>())
        {
            var rows = All
                .Where(d => d.Category == category && d.In(CommandSurface.CheatSheet))
                .ToList();

            if (rows.Count > 0)
            {
                yield return (category, rows);
            }
        }
    }

    /// <summary>The heading a category is printed under.</summary>
    public static string Label(CommandCategory category) => category switch
    {
        CommandCategory.Clusters => "CLUSTERS",
        CommandCategory.Resources => "RESOURCES",
        CommandCategory.Pods => "PODS",
        CommandCategory.Tools => "CLUSTER TOOLS",
        CommandCategory.View => "VIEW & APP",
        _ => category.ToString().ToUpperInvariant(),
    };
}

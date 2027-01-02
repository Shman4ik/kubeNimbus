# Changelog

All notable changes to kubeNimbus are documented here.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

The release workflow reads the section matching a tag out of this file and uses
it as the GitHub Release body, so headings must match tags exactly
(`## [0.1.0] - …` ↔ `v0.1.0`).

## [Unreleased]

## [1.3.0] - 2027-01-02

Give clusters names you recognise, and make room for the text you are reading.

### Added

- **Rename a cluster.** Right-click a cluster tab and choose Rename…, or use "Rename this
  cluster…" in the command palette, to give a context a short name of your own, such as
  "payments prod" for `arn:aws:eks:…:cluster/payments-prod`. The name is shown on the tab, in
  the cluster switcher and wherever kubeNimbus names the cluster; the switcher still finds the
  context by its own name. Your kubeconfig is not changed, so kubectl and other tools see the
  context as before.
- **Resize the left side of an application's page.** Drag the gap between What's wrong and the
  logs to give the findings more room, or the logs. The width is kept for every application
  and cluster, and after a restart.

### Security

- YamlDotNet is 18.1.2, which fixes a crash on specially crafted YAML
  ([GHSA-r5w3-c3gf-w53h](https://github.com/advisories/GHSA-r5w3-c3gf-w53h)).

### Changed

- **Retry is on screen when a connection fails.** Retry and "Open a terminal on this cluster"
  now sit right under the cause and the advice, above the details, and a long error text
  scrolls inside its own box instead of pushing the buttons below the bottom of the window.
- The YAML editor no longer applies text nested more than 99 levels deep, and names the line
  where it goes too deep. Such an object still opens, and `kubectl apply` still sends it.
- Avalonia 12.2.2 and SvcSystems.UI.Terminal 2.3.9.

## [1.2.1] - 2026-12-14

A cluster on the other side of the world opens in seconds rather than half a minute.

### Changed

- **Distant clusters open much faster.** kubeNimbus now asks the API server for compressed
  answers, as kubectl does. It also sends the first screen's lists together with its first
  request, reads long lists in fewer pages, and opens the connection while a sign-in command
  such as `aws eks get-token` is still running. On a test cluster with 1,500 pods, 300 ms away
  over a 20 Mbit/s link, the Applications list is complete in about 5 seconds instead of 36.
  `disable-compression: true` on a kubeconfig cluster entry is honoured, as in kubectl.
- The list of resource types is checked with the server on every connect instead of being
  downloaded again every six hours, so a newly installed CRD shows up on the next connect.

### Fixed

- **The Applications list fills in as it loads on large clusters.** Where working out the health
  of every application took longer than a fifth of a second, the list could stay empty until the
  last page had arrived.
- **A workload's logs no longer freeze the window while a long history loads.** Opening
  "Everything" on busy pods held the window while every line was counted one at a time. Each
  pod's lines are now counted once per update.

## [1.2.0] - 2026-12-10

A cluster can be made read-only, so a stray click cannot change it. The list no longer blanks
after a sleep or a VPN drop, a pod's log range survives the pod being recreated, and the app now
runs on .NET 11.

### Added

- **Read-only contexts.** Right-click a cluster's tab (or use the command palette) to make that
  cluster read-only, and every action that would change it is disabled with a tooltip that says
  why: delete, scale, rollout restart, apply, cordon, drain, CronJob actions, Argo CD sync, exec,
  debug containers and the hand-offs that start `kubectl exec` in your own terminal. Logs, events,
  metrics, the YAML view, copy and port-forward keep working. kubeNimbus also refuses the request
  itself before anything reaches the cluster, and a small lock after the cluster's name on its
  tab shows the state. The switch is off for every cluster until you turn it on, and it is
  remembered by context name (#464).

### Changed

- .NET 11 (SDK 11.0.100), Avalonia 12.2.1, TUnit 1.90.6, SvcSystems.UI.Terminal 2.3.5 and
  KubernetesClient.Aot 21.0.41.

### Fixed

- **A log range picked after a pod was recreated no longer says "No lines" for good.** When a pod
  was deleted and recreated under the same name while its pane stayed open, picking a range such
  as "Last 5 minutes" showed "No lines in the last 5 minutes." for ever. The pane now checks the
  pod the cluster has: it waits for the new pod to start and then loads the range, or says that
  the pod is gone (#441).
- **A cluster that serves no discovery no longer leaves a stray error behind.** The read of the
  core API's resource list could fail with nobody waiting for it, which a debugger showed as an
  unhandled task error. Nothing was visible in the app (#446).
- **The list no longer blanks after a laptop sleep or a VPN drop.** When the watch had been away
  longer than the cluster keeps its history, the list emptied, showed the spinner and lost the
  selected row before filling in again. It now stays on screen and only the objects that
  changed, appeared or went away are updated.
- **Refresh keeps the selected row selected**, and an open pod or node pane keeps following the
  object after a Refresh or a namespace change instead of freezing on its last state.
- **A pod or node pane says when its object has been deleted**, as the Service pane already did.
- **A watch the cluster keeps rejecting no longer reads the whole list in a tight loop.** It
  now waits longer between attempts, up to 30 seconds.
- **A running drain or bulk delete keeps its strip.** Refreshing the list or switching to another
  kind or namespace while a node was draining, or while several rows were being deleted, removed
  the strip that reports it, so the work went on with nothing on screen and no Stop, and closing
  the tab did not stop it either. The strip now stays until the work ends.
- **A list no longer shows rows from the one you just left.** Switching kind or namespace while a
  large list was still arriving could put a few of the old kind's rows into the new list, or show
  the old list's "connection lost" over it.
- **Kinds that cannot be watched open and stay quiet.** PodMetrics and NodeMetrics (and any kind
  whose API serves `list` but not `watch`) showed "Watch connection lost … retrying" for ever.
  They are now read once; Refresh reads them again.
- **Kubeconfig files that use YAML merge keys are read as kubectl reads them.** An entry that
  took its `server`, `certificate-authority-data` or `exec` from a shared block through
  `<<: *name` lost those fields.
- **A corrupt, deeply nested kubeconfig is reported as unreadable** instead of ending the app.

## [1.1.0] - 2026-11-09

Connecting takes about half as long over a slow link, and three fixes: the Events tabs, the logs
of a pod that is just starting, and buttons that moved on an application's page.

### Added

- **A startup trace for a slow launch.** Set `KUBENIMBUS_STARTUP_TRACE` to a file path (or to
  `stderr`) and kubeNimbus writes one line per step of its start, from the process starting to
  the first rows of each list: reading the kubeconfig, the credential plugin, the server's
  version, the namespaces, the resource types and each list, each with its time in
  milliseconds. Nothing is written unless the variable is set.

### Changed

- **Connecting takes about half as long over a slow link.**
  - kubeNimbus now talks to the API server over HTTP/2, as kubectl does, so a connect and all of
    its watches share one connection instead of opening nine.
  - The Applications list starts reading workloads as soon as the cluster answers, instead of
    first reading which resource types the cluster serves.
  - The namespace list and the Helm check go out together with the first request, so the
    namespace picker is filled when the cluster answers.
  - Against the test cluster, the Applications list is read in 0.76 s instead of 1.43 s with a
    150 ms round trip, and in 0.35 s instead of 0.64 s with 50 ms.
  - A server or proxy that does not offer HTTP/2 still gets HTTP/1.1, and setting
    `DISABLE_HTTP2` (the variable kubectl reads too) goes back to HTTP/1.1 everywhere.
- **A connection that stops answering is noticed.** While watches are open, a connection with
  no traffic for 30 seconds is pinged, and one that does not answer within 15 seconds is dropped
  and its watches reconnect, with the usual notice. Before, a connection lost without a word (a
  VPN changing networks) could leave a list waiting until the system gave up on it.
- **The logs of several pods put each message right after the pod's name.** The pod column was
  a fixed 150 px, so a short name left a gap before the time; it is now as wide as the longest
  name shown, up to 150 px (#425).
- **A sync with prune says so first.** Its question reads "Sync and prune Application checkout in
  argocd on prod-eu", the words on its button; before, the prune came after the cluster's name
  and read as pruning the cluster. In the demo cluster, the notice that an action is turned off
  is one line that names that action (#426).
- Avalonia 12.1.5 (#433).

### Fixed

- **The Events tab of a pod, node, Service or Ingress counts and dates an event as the Events
  list does.** An event that had happened many times read "×0", and its time was printed in
  UTC. The tab now shows the same count as the list and the time in local time with its offset.
- **Logs of a pod opened as it starts wait for it.** On a busy cluster, a log request for a
  container that is just starting can be answered with "the server could not find the requested
  resource". Both log panes showed that as a failure beside a running pod. They now wait for
  the container, as they already did for "waiting to start".
- **The buttons on an application's page stay where they are.** "Open in Argo CD" appears once
  kubeNimbus has read Argo CD's address, which can be a few seconds after the page opens, and it
  pushed Restart…, Sync and Edit YAML… to the left, so a click meant for Sync could land on
  another button. The link now sits left of the buttons, and later pages in the same tab show
  it at once (#440).

## [1.0.0] - 2026-10-25

The first 1.0 release. It covers everything since 0.8.0: right-click menus on more lists, opening a
YAML file, rollout restart of several workloads at once, a keyboard walk of every list and overlay,
and the fixes the last desktop pass found.

### Added

- **A right-click menu on the Applications list.** Each row offers Open, Restart…, Show in
  Resources and Copy name, and an app Argo CD tracks also offers Sync, Sync with prune…,
  Refresh from Git and Terminate sync…, without opening the app's page first. The result shows
  on the list itself, and the palette's Argo CD items report there too while the list is showing.
- **Right-click menus on three more lists.** A card in the port-forwards list offers Show
  pane, Copy URL, Open in browser and Stop. A Helm release offers Open and Refresh. A resource
  on an Argo CD Application's Resources tab offers Open, and Logs where the row has logs. Each
  menu is about the row it opened over, and a right-click on empty space opens none.
- **Open a YAML file.** "Open a YAML file…" in the ☰ menu and the palette opens a local file in
  the YAML editor, and Review and server-side apply work as for New resource from YAML…. A file
  with several documents opens on its first one, and the editor says how many were left out.
- **Rollout restart of several workloads at once.** Select several Deployments, StatefulSets or
  DaemonSets and press R. One confirm names the count and the cluster, and each object's result
  is listed, a refusal included.
- **A line for a saved tab that was not reopened.** When a saved cluster tab's context is in no
  kubeconfig file the launch read, the status bar says so, and its tooltip names the file. The tab
  stays saved and comes back once a kubeconfig has its context again.
- **A log line from the keyboard.** With a log pane's lines focused, the arrow keys, Page Up and
  Page Down, Home and End move to a line, Ctrl+C (⌘C) copies it, and Enter opens or closes a JSON
  line's fields.

### Changed

- **Windows: install from the Microsoft Store or with winget.** `winget install --id 9MZ3C28M65PB
  --source msstore` installs the same Store package, which Microsoft signs and the Store keeps up
  to date. The portable zip published up to 0.8 is no longer built. The macOS and Linux downloads
  are unchanged.

- **A sync or refresh says so in one line.** "Sync of checkout in argocd on prod-eu requested."
  replaces the two-sentence paragraph that followed every Sync, and it no longer sits in a box
  of its own; what the request means is the line's tooltip. Cordon, uncordon and suspend
  results look the same, and scale, run now and terminate sync results are one line too.
- **The scale question reads on one line of type.** "to" and the replica box stand on the
  sentence's baseline instead of floating above it, and every number box's up and down
  buttons are two quiet chevrons inside the box rather than two bordered squares beside it.
- **Buttons are the height of the fields beside them.** Every button with words on it is 32px,
  the height of a text box, so the YAML toolbar's Delete no longer sits 6px shorter than
  Review…, and Restart… and the port-forward Stop no longer stand 2px taller than Sync and the
  port fields.

### Fixed

- **The palette in the Applications mode acts on what is on screen.** It no longer offers the
  Fleet view toggle, which changed the hidden Resources list. Picking a kind ("Pods",
  "Deployments", …) from the palette there now switches to Resources and shows that kind.
- **A cluster's retry line in the All clusters list goes when that cluster is back.** Its
  "connection lost" line clears when its watch resumes, and another cluster still retrying keeps
  its own line.
- **A selected log range of a pod that has not started waits instead of saying "No lines".** A pod the
  scheduler has not placed answers a range read with nothing, and the pane used to keep saying so
  after the pod ran. It now says the container has not started and loads the range once it does, in
  the pod's pane and in the multi-pod pane.
- **A following log pane stays on its last line after Shift+L and Esc.** Going back from the
  maximized pane to the split used to leave it about a minute behind, and the follow stopped.
- **A saved cluster tab survives a launch that cannot find its context.** One launch without the
  kubeconfig that names it, such as a launch from the Dock that does not see `$KUBECONFIG`, used
  to drop the tab from the workspace for good. It now comes back on the next launch that finds it.
- **macOS: the row menu's Delete shows ⌘⌫**, not a Delete key the Mac keyboard does not have.
- **A selection of several rows survives a re-sort.** A metrics poll or a watch update that moved
  a selected row on a sorted list used to cut the selection to one row.
- **The palette, the cluster switcher and the preferences keep Tab inside them.** Tab used to
  leave each for the command bar under the scrim. Esc now closes the palette and the switcher from
  any of their rows, and closing either gives focus back to where it was. Shift+Tab out of the
  preferences' first section no longer sticks on "Add file…", and the shortcut-modifier drop-down
  shows its focus ring.
- **An application's page is quicker to cross with Tab.** Its lines of evidence are no longer each
  a stop, the pods list is entered on the selected pod from either direction, and screen readers
  tell the linked resources apart by name.
- **Screen readers read the rows of the node detail, Helm and Argo CD lists by name**, as they
  already read the resource list's.
- **macOS: ⌫ closes the focused cluster tab or dock tab**, and the shortcut sheet shows it, rather
  than a ⌦ key the Mac keyboard does not have.

## [0.8.0] - 2026-10-19

### Added

- **Cluster tabs are real tabs.** The cluster tabs in the command bar are one Tab stop: the
  arrow keys, Home and End switch cluster, screen readers read them as tabs, and Delete closes
  the focused cluster tab or dock tab. Screen readers also hear whether a sidebar section is open,
  can tick the namespace pickers' boxes, read which grid rows are selected and by name, and hear
  menu items by their labels (#236).
- **"Exec in my terminal" and "Node shell in my terminal" in the resource list's right-click
  menu**, beside the ones in the exec pane and node detail, so a pod or a node can be handed to
  your own terminal without opening it first (#198).
- **ResourceQuota rows say whether a namespace is out of room.** "Full: pods" or "Almost full:
  limits.memory 98%" shows in the Status column, and kubectl's used/hard figures in Details. It
  works with only the `view` role in the namespace (#308).
- **"Choose the list's columns…" in the command palette** opens the column chooser from the
  keyboard. Focus starts on the first column you can hide and returns to the list when the menu
  closes (#301).
- **kubeNimbus now behaves like a Mac app on macOS** (#396, #398). The app menu is ours from the
  first frame (About kubeNimbus, Settings… on ⌘,, Hide Others on ⌥⌘H, Quit kubeNimbus), with Edit
  and Window menus whose Undo, Redo, Cut, Copy, Paste, Select All and Find go to the focused
  control, including the exec terminal. ⌘T opens a cluster tab and ⌘W closes one (Ctrl+T and
  Ctrl+W on Windows and Linux stay with the exec terminal's shell); ⌘W on the last tab leaves the
  empty shell instead of closing the window. The Cocoa text keys work in the YAML editor and in
  text boxes (⌘←/→ and ⌘↑/↓ to the line and document ends, ⌥⌫, ⌘⌫, ⌃A/⌃E/⌃K and the rest), each
  edit one undo step. ⌘⌫ deletes the selected row and ⌘[ goes back from an application's page.
  Every shortcut label, in the palette, the F1 sheet, tooltips and hints, is spelled the Mac way
  (⇧⌘N, ⌥R) on macOS and as Ctrl+Shift+N on the other platforms.

### Changed

- **The sidebar toggle is gone from the Applications mode**, which has no sidebar for it to
  show or hide. It used to sit there disabled; now it is not drawn at all, and its place is
  kept so the Applications/Resources switch beside it never moves under the pointer.
- **The Linux AppImage has a new name and updates itself.** It is now
  `kubeNimbus-<version>-x86_64.AppImage` or `kubeNimbus-<version>-aarch64.AppImage` (it was
  `-linux-x64.AppImage` and `-linux-arm64.AppImage`), the naming the AppImage catalog asks for;
  the `.deb` and `.tar.gz` keep their names. The AppImage now carries update information, and its
  `.zsync` file is published beside it, so AppImageUpdate and AppImage managers can bring it to
  the latest release. A script or bookmark that downloads the AppImage by name needs the new one.
- **One namespace choice per cluster tab, kept across restarts.** The Applications and
  Resources pickers now share the tab's choice: namespaces chosen in one mode are the ones
  the other shows, and the next launch opens on them again. A tab with nothing saved opens on
  all namespaces (or on the kubeconfig context's namespace where listing namespaces is refused).
- **Lists open faster.** Each collection is listed and watched once per connection and shared
  by both modes, so the Resources list of Pods, Deployments and the other kinds the
  Applications mode reads appears at once, and the last five kinds you left stay live: going
  back to one shows current rows with no new list. Refresh still reads the cluster again.
- **With several rows selected, actions that act on one object are disabled**, and their tooltip
  says why. Delete acts on all of the selected rows and always asks first, whatever "Confirm
  before deleting" says, and a refused bulk delete's reason wraps instead of being cut (#305).
- **The Argo CD dashboard is live.** A sync started from `kubectl` or Argo's own UI, a health
  change or a new Application shows without a reload, on one cluster and in the "All clusters"
  list alike (#303, #336).
- **Inspector panes have one grouping device per group.** Pod, node, Service, NetworkPolicy and
  AppProject detail draw headed sections instead of a bordered card per group, the log, terminal,
  YAML, Helm and Env panes no longer sit in a box inside the dock, and the apply preview is set off
  from the pane's toolbar by a single rule (#215).
- **The exec terminal keeps more keys for the shell.** With focus in it, F1 to F12 go to the shell
  (htop's F5, mc's F1, vim mappings) instead of opening the cheat sheet, and F11 and F12 now reach
  the shell at all; F1 opens the cheat sheet everywhere else. Ctrl+Shift+L is the shell's (`^L`)
  and no longer opens the logs palette, and Ctrl+K, Ctrl+P and Ctrl+Shift+N reach the shell too:
  press Ctrl+Tab to leave the terminal first (#337, #222).
- **A row action's question no longer starts with a button-like icon.** The verb's glyph is drawn
  bare, level with the sentence, because on an Argo sync's result line it looked like a refresh
  button although it has no command (#329).
- Avalonia 12.1.4, SvcSystems.UI.Terminal 2.3.0 and KubernetesClient.Aot 21.0.8 (#344, #400, #401).
- **The command palette ranks a title match above a subtitle match.** Typing "Nodes" or "Services"
  puts that kind first; before, "Advanced view: show only everyday kinds", whose subtitle lists
  them, came first and Enter turned the Advanced view off (#398).
- **One-line text boxes centre their text** on Fluent's padding, the shell box and the
  port-forward fields having sat 2px high (#396).

### Fixed

- **The demo cluster's pod logs no longer pick up a line from the stream they replaced.** Switching
  container, toggling Follow or picking a range just as a line was due could carry that line into
  the new stream.

- **The Linux packages are built for Ubuntu 22.04, Debian 12 and RHEL 9.** They were built on
  Ubuntu 24.04, and a NativeAOT binary asks for the glibc version of the machine it was built on,
  so an older distribution could refuse to start it with a "GLIBC_2.38 not found" error. They are
  now built on Ubuntu 22.04, and the release fails if a binary needs a glibc newer than 2.35.
- **A log pane opened on a pod that was not running yet starts streaming once the container
  runs.** A pod held by a scheduling gate, or still creating its container, used to keep
  "container … is not available (400 Bad Request)" or "waiting to start" beside a running pod.
  This applies to pod detail and the multi-pod pane (#184, #309), and with Follow off a container
  that comes up after being refused is no longer followed on its own: a range load comes back as
  a range, and a pod a rollout adds is loaded, not followed (#331).
- **A log pane says what it is showing while it holds lines.** A snapshot, the previous run, a
  stopped or ended stream and cleared lines are named in a bar above the lines; these messages
  used to show only while the pane was empty (#319).
- **A pod deleted mid-rollout ends as "deleted" with its lines kept** in the multi-pod pane and in
  pod detail's log pane, instead of "failed" with "the server could not find the requested
  resource" (#332, #341).
- **An account that may not read metrics (403) gets no empty CPU and Memory columns.** The
  list hides them, gives the reason in the status bar and stops asking; they used to show dashes
  indefinitely (#310).
- **A list this account may not read no longer spins behind "Watch connection lost … retrying".**
  The Resources list and the Argo CD dashboard say the account may not list it, in the API
  server's words, and the Resources list suggests a namespace when it asked the whole cluster
  (#339). A list of several namespaces, or a fleet list, that every namespace or cluster refuses
  says so with the server's reasons instead of "No … found", and a refusal from only some of them
  stays on the warning line. The watches behind a workload's, a Service's and a node's pods, a
  logs pane's pods and the debug container stop at a 403 and say why (#354).
- **A relist of the Argo CD dashboard no longer shows a growing subset of the Applications.** The
  list swaps once the relist is complete (#339).
- **The YAML editor refuses a second pasted document** instead of applying only the first, and
  after New YAML creates an object, E on it focuses that editor instead of opening a second one
  (#300).
- **The apply preview is readable at the dock's default height.** The diff takes the editor's
  place and shows a readable run of lines, and a Review that ends in a field-manager conflict
  shows what a force apply would change beside the conflict (#316).
- **`workspace.json` stores a column layout once.** Hidden columns and widths are no longer
  written twice, and a stale `IsAdvancedView` is no longer written (#318). Hiding the column a
  list is sorted by clears the sort instead of leaving the list in an order no header shows
  (#301).
- **A ConfigMap value containing a carriage return survives the YAML editor**, and the Helm and
  Argo views start no reads behind a failed reconnect (#311). A successful Argo fleet reload no
  longer clears an unrelated warning (#306). Closing a New YAML editor while its first apply reads
  the cluster's kinds stops that read (#342).
- **In the exec terminal, Alt+B and Alt+F reach the shell as Meta-b and Meta-f** (ESC and the
  lower-case letter), so readline word motion works and no stray letter is typed (#315).
- **Condition rows in pod and node Overview line up with their section header**, the status dot
  sitting in the margin (#237). The arrow keys along a pane's tab strip (pod detail's
  Overview/Logs/…, the diff's views, the mode switch, the preferences tabs) keep the focus ring on
  the tab they reach (#297).
- **A vertical mouse wheel over the dock's tab strip and the cluster tabs scrolls it sideways**
  (#313). A kind listed in Recent and in its own section is drawn selected once, in the row on
  screen (#317).
- **Smaller pane text fixes.** Node detail says what each pod count counts ("Active pods", "N pods
  on this node, M active"); exact times on tooltips carry their UTC offset; the pod Usage tab
  shows the first container at the default dock height and prints small shares of a limit as a
  figure; a cut column header ends in an ellipsis with the full name on a tooltip; a drag that
  starts on a column header no longer sorts (#320). The managed-fields chip no longer stays pressed
  when a UI Automation toggle is refused (#236).
- **In the Applications mode, the command palette acts on what is on screen.** Its Argo CD
  actions (sync, sync with prune, refresh, terminate) name and act on the Application that is
  open, or else the selected row, instead of the one last selected in Resources, and their
  confirm or result appears on that Application's page; an application Argo CD does not track
  offers none (#364). The palette no longer offers logs, exec, port-forward, Edit YAML, delete or
  the other actions on the Resources list's selected row, which that mode hides; with an
  application's page open it offers that page's Edit YAML and Rollout restart (#373). "Show only
  unhealthy rows", "Show every row, healthy ones too" and "Reset the list's columns" are not
  offered either, because they changed a list that is not on screen (#380).
- **A pane opened for another cluster's Argo CD Application, ApplicationSet or AppProject ends
  its title in that cluster's name**, for example from Events across all clusters, like every other
  pane (#365).
- **Screen readers and UI Automation name the cluster switcher's rows after the cluster each row
  shows once the filter changes.** A recycled row used to keep its first name, so a click at the
  position reported for one cluster could open another. The fix covers every list whose rows are
  named from their text (#367).
- **A regular-expression log filter no longer hides a matching line when the match is slow.** The
  match timeout counted as "no match"; the linear-time engine already bounds every match, so there
  is no timeout now (#377).
- **A CRD column widened by dragging keeps its width** when you switch to another kind and back
  (#362).
- **After a dropped watch connection comes back, panes clear their "Watch connection lost …
  retrying" line on their own**, even when nothing in the list changes. The watch resumes where it
  stopped without listing again, so the rows and the selection stay while the connection is down
  (#363).
- **On macOS the app no longer crashes when it quits.** The process ends with `_exit`, because
  `exit()` aborted in libAvaloniaNative's static destructors and turned any exit code into a
  SIGABRT (#396).
- **A CA bundle with a block that does not parse names its kubeconfig field on macOS too.** The
  connect used to fail with a raw Apple crypto exception instead of "Reading the kubeconfig"
  (#393).
- **The demo cluster's pod detail replay no longer enqueues a log line from a cancelled stream**
  (#399).

### Development

These changes touch the build, the tests and the repository's tooling, not the app.

- **In a Debug build, Avalonia's developer tools open on Pause instead of F12**, because F12 in
  the exec terminal reaches the shell and also opened them. Release builds do not include them
  (#369).
- **QA tooling after the 2026-10-13 VM run** (#370). `scripts/qa-ui.ps1` refuses a `select` that
  leaves its popup list open, reaches the Edit box and the buttons inside a file dialog, prints
  every pattern state in `dump`, has a `collapse` command and clicks a drop-down's items. The
  dock's content area is named "Inspector content" with the AutomationId `DockContent`, so a
  check can crop the open pane. `sandbox-up.ps1 -Wsl` and the new `argo-sandbox-up.ps1 -Wsl` keep
  WSL from stopping the sandbox when idle, and `qa-preflight.ps1` checks that and the sandbox
  containers' state. The desktop checks' text is corrected and batch G2's `kubectl` allow rule
  for the VM is documented.
- **`sandbox-down.ps1 -Wsl` stops the WSL keep-alive** and deletes `wsl-keepalive.json` once no
  `kubenimbus*` container is left (#376).
- **`sandbox-down` no longer deletes another sandbox's kubeconfig.** Without `-Kubeconfig`, tearing
  down the Argo sandbox takes the file the up scripts write for that name, and a kubeconfig is
  deleted only when its current context is the sandbox being torn down (#379).
- **The screenshot harness repaints the whole window before each capture** and turns control
  transitions and the caret blink off, so the interaction scenarios render the same from run to
  run. `--twice` renders every `ux-*` scenario twice and fails when the two PNGs differ; it runs
  nightly on `main` in `.github/workflows/nightly-determinism.yml`, not on a PR (#360). The flaky
  `ArgoDashboardRefreshTests` asserts at least one more list after the press instead of an exact
  total (#357).
- **A `nimbusUi drift` job fails a PR when `shared/nimbusUi` differs from nimbusUi's `main`**
  (#343; paired with pgNimbus's own check).
- **The XAML smoke test runs as five parallel shards plus a separate stress job**, behind one
  `XAML smoke test` summary check. A PR's run took 15 min 51 s before and 3 min 31 s after, with
  every scenario still rendered in both themes (#347).
- **The screenshot harness stops the clock**, so two runs of one commit render the same ages
  (#350). The Windows-only `EditorChecks.HelmReleaseLinks` failure was the Helm fixture racing a
  two-second refused connect, not the editor, and is fixed (#349).
- **`AVALONIA_TELEMETRY_OPTOUT` is set in every building workflow and the test scripts** (#353).
- **`scripts/qa-ui.ps1` reads pattern actions back, gets `resize` and `move` handles from UI
  Automation and drives a file dialog with `-Dialog`**, and `docs/qa/desktop-checks.md` has
  the checks for this release's changes.
- **The screenshot harness releases each captured window and `--jobs` renders in parallel.** A
  full run on an eight-core Mac took 732 s and now takes 150–181 s in one process and about 55 s
  with `--jobs`, the output unchanged apart from one dock tooltip that no longer opens (#399).
- **The first macOS pass is recorded** in `docs/research/2026-10-17-macos-pre-1.0-pass.md`, and
  the sandbox scripts work on macOS: the context rename, `docker exec -i` for the Helm seeding and
  the executable bit (#392, #397).

## [0.7.0] - 2026-10-11

### Added

- **Several namespaces at once, in both lists.** In either namespace picker a click still
  chooses one namespace; a row's box, Ctrl/Cmd+click or Space adds another and keeps the picker
  open. The Resources list then reads each chosen namespace with a watch of its own, so it works
  where you may read those namespaces and not the whole cluster, and a restart reopens the tab
  on the same namespaces. The Helm browser and the palette's log rows follow the choice.
- **A namespace picker on the Applications list.** It sits beside the title, as the Resources
  list's does, and opens with Ctrl/Cmd+Shift+N. It lists the namespaces applications run in,
  with how many each has. The list, the chips' counts and
  the empty states follow the choice. It opens on All namespaces whatever the Resources mode
  shows, and choosing a kube-* namespace shows its applications.
- **The Applications list sorts by any column.** A header click sorts ascending, a second one
  descending, a third returns to the list's own order with its Needs attention group. Pods
  sort by the Ready fraction, Restarts as a count and Last deploy by time, and the sort holds
  as the cluster changes.
- **Workload and node detail's pod lists sort by any column.** Sort a workload's pods by
  restarts or status, or a node's by CPU or memory request to see what has claimed the node.
  The sort holds as pods come, go and change.
- **The Helm release browser and the Argo CD dashboard sort by any column.** Helm releases by
  revision, status or update time; Argo applications by sync or health, worst first. The Helm
  browser now opens in namespace and name order.
- **Port-forwards outlive their dock tab.** A running forward keeps listening when its dock
  tab is closed; the status bar counts running forwards, and a Port-forwards list (from the
  status bar or the palette) reopens or stops each one. Closing a cluster tab stops that cluster's forwards
  and says so.
- **Port-forward a Service.** From the Service pane or the palette, to a ready pod behind it that
  the pane names; when that pod goes, the next connection moves to another ready pod and the pane
  says so.
- **Open an exec session in your own terminal.** The exec pane's new icon and an "Exec in my
  terminal" palette row run `kubectl exec -it` there, with the cluster pinned. If kubectl cannot
  be found, nothing opens and the app says why.
- **Node shell in your terminal.** Node detail's console icon and a "Node shell in my terminal"
  palette row run `kubectl debug node/<name>` in your own terminal. kubeNimbus never creates the
  privileged pod itself.
- **A "Terminal" preference** (Preferences → General) for an emulator kubeNimbus does not know.
  On macOS, kubeNimbus now tries iTerm2 and Ghostty before Terminal.
- **Who am I on this cluster.** The access review's "Signed in as" line shows your username and
  groups as the cluster sees them (what `kubectl auth whoami` asks); a server that cannot say,
  such as one before Kubernetes 1.27, gets a sentence saying so.
- **Keyboard: Ctrl+Tab and Ctrl+Shift+Tab** move focus out of the YAML editor and the exec
  terminal, which keep Tab for indenting and shell completion.
- **Delete several resources at once.** Select rows in the resource list (Shift+click,
  Ctrl+click or Cmd+click on macOS, Shift+arrows) and delete them with one confirm that names
  the count and the cluster. Each object is deleted by its own request, a Stop button ends the
  run, and an object the server refuses is listed with the server's reason while the rest are
  deleted.
- **Choose the resource list's columns.** Right-click a column header to hide or show columns
  for that kind, or to reset them. The choice is remembered per kind.
- **New resource from YAML.** "New resource from YAML…" in the ☰ menu and the palette opens an
  empty editor: paste or type a manifest and apply it through the same preview as any edit. The
  namespace defaults to the list's.
- **A capacity strip above the Nodes list**: how many nodes there are and how many are ready,
  and CPU and memory used (from metrics-server) and requested, each against what the nodes can
  allocate. It needs no Prometheus, and a part the cluster does not let you read says so in
  place instead of showing zero.
- **Terminate a running Argo CD sync** from the places a sync starts: the arrow beside Sync on
  the Applications page, the Argo CD row menus and the palette. It asks first.
- **ApplicationSet and AppProject panes.** An ApplicationSet shows its generators, its template
  and the Applications it generated, with their live sync and health. An AppProject shows its
  allowed repositories, destinations and kinds, its sync windows and roles, and says what an
  empty list means. An Argo CD Application on the ordinary resource list now opens its Argo CD
  pane on double-click.
- **The Argo CD dashboard across the fleet.** "All clusters" merges every connected cluster's
  Applications into one list with a Cluster column, and sums the counts.
- **F and the row menu's Port-forward work on a Service row**, as the Service pane's button
  does.
- **Conditions say how long they have held.** Pod, node and workload conditions show an age
  (`6d`), with the exact time on hover.
- **The list search finds an Ingress by any host its rules serve.**

### Changed

- The inspector dock's tabs can be reached with the keyboard (Tab lands on the front tab,
  Left/Right switch) and are read as tabs by screen readers.
- The sidebar is one Tab stop: the arrow keys move through its kinds and section headers, Enter
  or Space opens a kind or folds a section, and the focused row shows a focus ring. A log pane is
  one Tab stop too, instead of one per line.
- The Helm release list's Updated column shows an age ("3d") with the exact time on its tooltip;
  it used to print a timestamp that was cut off.
- The Namespace column (resource list and Helm releases) shows only when it tells rows apart:
  with several namespaces or all of them chosen.
- The YAML editor's toolbar button reads "Review…" while "Preview before applying" is on, so it
  no longer shares the word Apply with the preview's own "Apply changes".
- In a narrow window the log panes' toolbars move Range, Levels, the filter's context chip and
  Copy into the ⋯ menu, then narrow the search box, instead of running off the pane.
- **Actions that can be taken back no longer ask first.** Argo CD's Sync and Refresh, Cordon,
  Uncordon and Suspend now act on the click, and the strip above the list shows what was sent,
  the result or the server's refusal. Sync used to open a strip with a second Sync button in it.
  Actions that delete, disrupt or cannot be undone still ask: Delete, Drain, Restart, a
  CronJob's Run now and Resume, and Argo CD's new **Sync with prune…**, which replaces the
  prune checkbox. On the Applications page it is on the arrow beside Sync.
- **The confirm strip reads as one sentence with its answer beside it**: the action's glyph,
  "Scale Deployment checkout-worker in payments on prod-eu from 4 replicas (1 running) to 6",
  the consequence under it, and the buttons right after the text instead of at the window's
  edge. Delete, drain and sync with prune get a red glyph and a red confirm button.
- The cluster switcher draws a row's pin only on hover, on the selected row and on a pinned
  row. Its environment dot is gone (the PROD and STAGING pills stay), and so is the exec pane's
  status dot beside "Connected to …".
- The sidebar's sections no longer draw a kind icon before each name. Only the Recent section,
  which mixes sections, keeps them.
- The YAML editor hides `metadata.managedFields`, as `kubectl get -o yaml` does; a "Managed
  fields" chip shows them. Applying is unaffected.
- A kubeconfig `tokenFile` is re-read about once a minute while connected, as client-go does,
  so a rotated token is picked up before the server refuses the old one.

### Fixed

- A double-click on a column header of workload detail's pod list, the Helm browser or the
  Argo CD dashboard no longer opens the selected row.
- Connecting to a slow cluster (an EKS cluster signed in through AWS SSO, for one) no longer
  draws "Connecting to …", "No applications found" and "Reading …" over each other on the
  Applications page. While the cluster's resource types are read, the page says only that.
- In the light theme, a selected row's text is readable again once you have clicked it. The
  Applications list, an application's pods, the cluster switcher and every tab strip (the
  Applications | Resources switch among them) drew it white on their pale selection colour.
- The last line of a log is no longer half hidden under the horizontal scroll bar. Both log
  panes now always leave a gap below the end of the log, which is where Follow keeps you.
- A kubeconfig user that names a `tokenFile` now signs in with it. The file is re-read on every
  connect and reconnect, a relative path is read from the kubeconfig's folder, and a missing file
  is reported by name. Before, such a context connected with no credential.
- A `certificate-authority` bundle with several roots trusts all of them, as kubectl does. Before,
  only the first was trusted, so a cluster mid-way through a CA rotation could be refused.
- Workload logs and workload detail no longer widen a pod selector they cannot fully read (an
  unknown `matchExpressions` operator, an `In` with no values); such a selector is refused, and
  the pane says the workload has no usable pod selector.
- The Service pane no longer keeps judging a Service that was deleted while it was open; it says
  the Service was deleted and withdraws its verdict.
- Event messages in the detail panes' Events tabs no longer end with a blank line after a
  probe's output.
- The demo cluster's merged log panes read in the same order every time.
- The port-forward pane's Start and Stop buttons have accessible names.
- A kubeconfig user signed in through a credential plugin (`aws eks get-token`,
  `gke-gcloud-auth-plugin`, `kubelogin`) ran the plugin twice on every connect; it now runs
  once.
- A context whose user entry is empty (`user: {}`) connects without a credential, as kubectl
  does, instead of failing.
- A Reconnect that fails on a connected tab shows the connection failure view (the step, the
  cause and the facts) in place of the old list, instead of a line in the status bar. The
  Applications mode's watches stop with it, and changing kind or namespace behind the failure
  view no longer starts a watch against the failed connection.
- A row added after the first metrics poll shows its CPU and memory right away, instead of a
  dash for up to 15 seconds.
- Argo CD syncs started from kubeNimbus now carry the Application's own sync options (such as
  `CreateNamespace=true` or `ServerSideApply=true`) and retry policy, as Argo CD's own UI does.
  They used to be left out, and Argo CD applies them only when the sync operation names them.
- The log panes' ⋯ menu Copy, Clear and Save work. Copy used to put nothing on the clipboard.
- Ctrl+Shift+C in the exec pane copies the selection when typed on a real keyboard; pressing
  Ctrl and Shift used to clear the selection first. Copying from the exec terminal no longer
  pads every line with spaces to the terminal's width or adds the empty rows under the prompt.
- When the preferred terminal is refused or missing and another one opens instead, the app
  names the preferred terminal it passed over and says why.
- The log Range tooltip no longer mentions the demo on a real cluster.
- The inspector dock's tab strip stays on one row however many tabs are open, and scrolls
  sideways instead of wrapping. Moving along its tabs with the arrow keys keeps the focus ring
  on the tab reached, and dragging the dock's splitter no longer takes keyboard focus away from
  the exec terminal.
- The YAML editor and the apply preview's diff use LF line ends on Windows too.

### Security

- A cluster whose server is a plain `http://` URL keeps a notice in the status bar while
  connected ("Not encrypted"), and the connection report says so: its traffic, credential
  included, is sent in the clear.
- The API server's certificate is now verified the way kubectl verifies it, on every request,
  exec and port-forward included: against the kubeconfig's certificate-authority only, and for
  the server's host name or the cluster's `tls-server-name`. Previously a
  certificate signed by the cluster's CA was accepted for any host name.
- Kubeconfig impersonation (`as`, `as-uid`, `as-groups`, `as-user-extra`) is now sent with
  every request, so the app acts as the identity the context names, as kubectl does. An entry
  with more than one group or extra value is refused with an explanation, because it cannot
  be sent exactly.
- A cluster with `insecure-skip-tls-verify` now says so in the status bar for as long as it is
  connected, and in the connection report.
- A credential plugin that cannot be found is no longer looked up in the current directory,
  and relative `PATH` entries are ignored.
- On Linux and macOS the app's settings, workspace, terminal overlays and discovery cache are
  readable by your user only; settings, workspace and overlays are written atomically.
- A decoded Secret value copied from the YAML editor is kept out of Windows clipboard history
  and cloud clipboard sync, and is cleared from the clipboard after a minute if it is still
  there.
- Tokens in a credential plugin's error output are redacted before they are shown.
- A name or namespace taken from another object (an owner reference, an Event's object, an
  env var's ConfigMap, an Argo Application's status) can no longer rewrite the request path:
  `..`, `.`, empty names and names with `/` or `%` are refused, and what a lookup returns
  must match the reference it came from.
- One Argo CD Application (or any object) nested more than 64 levels deep no longer empties
  the Applications mode and retries for ever; objects up to 256 levels are read, and one that
  cannot be read is skipped and named.
- A Helm release record that decompresses past 32 MiB is listed as "unreadable" with the
  reason instead of being decoded into memory.
- "Open in Argo CD" reads Argo's address from Argo's own namespace, never from one an
  Application's author chose; its tooltip names the host.
- Pasting into the exec terminal drops control characters, uses bracketed paste when the
  shell asks for it, and asks before sending several lines to a shell that does not.
- Bidi-override and zero-width characters in logs, Events, CRD columns, Argo messages and the
  YAML editor are shown as `⟨U+202E⟩` markers.
- A log line over 1 MiB is cut with a marker, and a watch frame over 32 MiB restarts the
  watch, instead of either being held in memory without limit.
- An Argo Application's tracking label claims workloads only in the namespaces it deploys to.
- A delete on a production cluster always asks. "Confirm before deleting" turned off used to
  reach production clusters too; it still skips the confirm elsewhere. In the multi-cluster
  list, each row follows its own cluster.
- Every confirm names its cluster: the action strip and the YAML editor's delete confirm say
  which cluster they act on, and say "(production)" with a red border on a production cluster.
- Scale says "from 3 to 5", and warns when the new count stops every pod or is ten times the
  current one.
- The debug container's default image is pinned: `docker.io/library/busybox:1.37` by its
  digest, so a moved tag or another registry cannot change what runs with ptrace rights in
  your pod.
- Argo CD syncs record who asked: the operation's initiator is your username as the cluster
  reports it, followed by "(kubeNimbus)".
- "Open a terminal on this cluster" no longer finds its shell or terminal in the current
  directory: Windows' own shells are started from the system folder and everything else is
  found on `PATH`. A copy of `cmd.exe` or `pwsh.exe` in the folder kubeNimbus was started from
  could previously have been run instead.
- A context in a kubeconfig folder added in Preferences is no longer opened on its own, at the
  first launch, on a rescan or when the folder is added. Anyone who could write to that folder
  could previously choose a context, and with it the credential program kubeNimbus ran without
  a click. The contexts are still listed and open on a click.
- When no home folder can be found, settings now go to a new private folder with a random
  name, not a fixed folder in the shared temporary directory that another local user could
  create first.
- Release builds are now attested: every file on a release page carries a build-provenance
  attestation naming the workflow run and commit that built it. Check one with
  `gh attestation verify <file> --repo Shman4ik/kubeNimbus`, and that it is the file the
  release was published with using `gh release verify-asset <tag> <file> --repo
  Shman4ik/kubeNimbus` (README, "Verifying the download").
- The Linux packages are built with a pinned, hash-checked appimagetool (1.9.1) and AppImage
  runtime (type2-runtime 20251108) instead of upstream's moving `continuous` builds.
- Builds restore packages from nuget.org only (a repository `nuget.config`), whatever feeds the
  machine's own NuGet configuration lists.
- The security policy is written for 1.0: only the latest release receives security fixes (from
  1.0 on, the latest 1.x release), and it states that data from a cluster is untrusted input,
  what the app does about it, and which writes ask first.

## [0.6.0] - 2026-10-04

### Added

- **A debug container for an image with no shell.** Exec into a distroless or .NET chiseled
  image used to end on "No usable shell". The exec pane now says the image has no shell and
  offers **Start debug container**, which does what `kubectl debug -it <pod> --image=busybox:1.37
  --target=<container>` does: it adds an ephemeral container that shares the container's
  processes and network, waits for it to start, and opens a shell in it. The container's
  files are under `/proc/1/root`. The image can be changed (an air-gapped cluster needs its
  own mirror), a debug container already running for that container is reused rather than
  adding another, and the pane says that it stays in the pod until the pod is recreated.
  Neither Lens nor FreeLens can add one.
- **Exec on Windows nodes.** A pod on a Windows node is offered `powershell`, then `cmd`,
  instead of `/bin/bash`, `/bin/sh` and `/bin/ash`, which it never has. The node is read from
  the pod's `spec.os`, its `kubernetes.io/os` node selector or the node's label.

### Changed

- **The Windows download is the portable zip only.** The MSI is gone: across 0.3.2 to 0.5.0
  it was downloaded once, and the Microsoft Store already installs and updates kubeNimbus.
  Unzip anywhere and run `kubeNimbus.exe`; settings stay in `%AppData%\kubeNimbus`. If you
  installed an earlier MSI, uninstall it from Settings → Apps.
- **Preferences is four tabs.** General (kubeconfig files and folders, opening applications with one click, shortcut modifier),
  Appearance, Logs and metrics, and Changes (confirm before deleting, preview before applying),
  the same strip pgNimbus's settings page uses. The page keeps one height on every tab and opens
  on the tab it was last left on.
- **One click opens an application.** A click on a row of the Applications list opens its page;
  it used to take a double-click. "Open applications with one click" on the General tab of the preferences page
  turns the double-click back on. The resource list still opens on double-click.
- **Applications in the command bar goes back to the list.** On an application page, clicking
  the already selected Applications mode (or Ctrl+Shift+A, Cmd+Shift+A on macOS) returns to
  the list, as the page's "‹ Applications" link does. It used to do nothing.
- **The interface is drawn in your system's font, and code in JetBrains Mono.** kubeNimbus used
  Inter on every platform; it now uses San Francisco on macOS, Segoe UI on Windows and your
  desktop's font on Linux, the same as pgNimbus. Logs, YAML, the terminal and every other place
  that shows code use the bundled JetBrains Mono, so a Mac no longer falls back to Menlo.
  Preferences has two new choices under Appearance: **Interface font** (System or Inter) and
  **Code font** (the built-in one or any monospace font installed on the computer).
- **A denser, quieter look, shared with pgNimbus.** Body text is 13px and list rows about
  24px, as in native apps. The list or tree the keyboard is in shows its selected row in the
  accent colour, and other lists in grey. Keyboard focus is a soft rounded accent ring
  instead of a black box. Switches are the small macOS kind, and the icon buttons in the
  title bar now light up on hover.

### Fixed

- **An exec that fails says why.** When every shell was refused, the pane printed the reason
  the last one gave, so a missing permission read as a missing `/bin/ash`. It now says "has no
  shell" only when the image really has none, and otherwise gives the first other reason.

- **Apply works on an object opened in the YAML editor.** Opening a ConfigMap, Deployment or
  custom resource, changing a value and pressing Apply was refused with "metadata.managedFields
  must be nil", both in the preview and in the apply itself. The server's own bookkeeping field
  is no longer sent back, and the preview, Apply and Force apply all take the edited object.
- **Ctrl+S applies in the YAML editor.** The shortcut sheet listed it, and pressing it did nothing. It now
  starts the same apply as the Apply button (Cmd+S on macOS).
- **The preferences page follows the theme toggle.** With Preferences open, switching the theme
  from the command bar, the palette or the View menu left the Theme drop-down naming the old
  choice.
- **Screen readers and UI Automation can read the application page.** The first application page
  opened in a session made Windows UI Automation fail for as long as it stayed open.
- **Controls have accessible names.** The command bar's icon buttons, the sidebar's kinds, the
  Applications rows, the preferences switches and the port and replica boxes were announced as
  type names or nothing; they now read what they do.
- **The shortcut sheet says where Ctrl+Z works.** "Show only what is unhealthy" is Ctrl+Z with
  the rows focused; in the list's search box Ctrl+Z is that text box's Undo.
- **Tooltips open.** Hovering a resource name, an age, a CPU or memory sparkline, a status
  pill or most other text that carries a tooltip showed nothing: the pointer passed through
  the text to the row behind it. Every tooltip now opens wherever its text is.
- **The status bar keeps a long message readable.** A message wider than the window was cut
  off at the edge; it now ends in an ellipsis, and hovering it shows the whole text.
- **Logs no longer freeze the window on "Everything".** A pod with a long history used to
  hang the app while its log loaded, and switching the theme with a full log open took a
  second. The log panes now draw only the lines in sight and drop what the scrollback would
  trim before reading it.
- **Large clusters stay responsive** in the Argo CD Resources tab (thousands of managed
  resources), the YAML apply preview (large ConfigMaps), the Service pane (hundreds of
  backing pods), the list search, and a list sorted by CPU or memory, which used to stall
  for about two seconds on every metrics poll with 5,000 pods.
- **Big lists load faster and keep the window responsive while they do.** A namespace with
  thousands of pods used to fill in visibly row by row; the list, the fleet view, workload
  details, the Service pane, multi-pod logs and the Applications list now take a watch's
  updates in batches. Searching a long Applications list and a fleet member reconnecting
  are single updates too.
- Web and e-mail addresses in the YAML editor and in a Helm release's values and manifest are
  now plain text in the YAML colours. They used to be drawn in bright blue over the
  highlighting, like links, and a Ctrl+click opened them in the browser or the mail client.
  The values and the manifest also stop scrolling at their last line, so text that fits no
  longer gets a scroll bar.


## [0.5.0] - 2026-09-29

### Added

- **Applications mode.** A cluster now opens on Applications: every Argo CD Application, and
  every workload no Application tracks, with its health and a one-line reason such as
  "Crash-looping (exit 1) · 2 pods not created: namespace quota", sorted so what needs
  attention comes first. Chips narrow it to what needs attention, what was deployed in the
  last hour, or what is not in Argo CD, and the search box finds an app by name or
  namespace. The explorer is still there as **Resources**, one click (or Ctrl/Cmd+Shift+R)
  away, and the choice is remembered.
- **The application page.** Enter on an application shows what the cluster reports is
  wrong, each fact with the field it was read from; its pods; the Services, Ingresses,
  ConfigMaps, Secrets, HPA and PDB it is wired to; a timeline of deploys, container exits
  and warning events over the last hour; what the last deploy changed in the pod template,
  with a link to compare the two commits on GitHub, GitLab, Azure DevOps or Bitbucket; and
  the logs, opened on a crash-looping pod's last run and ending with its exit code. Restart,
  Sync and Edit YAML are on the page, and Edit YAML warns first when Argo CD would revert a
  manual edit.
- Works with narrow permissions: when listing across the cluster is refused, Applications
  reads the namespaces it knows and says which it covers and which were refused. The
  namespace picker opens a namespace by name (type it, press Enter) where listing
  namespaces is not allowed.
- **Service detail.** Double-click a Service to see the pods its selector matches next to
  the endpoints actually serving, with one sentence saying whether traffic can reach them.
  A selector that matches no pod, a selector-less Service and an ExternalName are each
  stated plainly.
- **Ingress detail.** Every route as host/path to backend, TLS per host, and a URL you can
  open or copy. The backend opens its Service.
- **NetworkPolicy detail.** The rules in words (who may reach the selected pods, on which
  ports) and the pods the policy selects. An empty selector means all pods, and the pane
  says so.
- Ingress, Endpoints, EndpointSlice and NetworkPolicy lists show kubectl's own columns.
- **CronJobs:** run one now, suspend it or resume it from the list's menu or the palette,
  with a confirm naming what happens. After a run, "Open Job" shows the Job's pods.
- Jobs open in the workload pane, with their pods, completions and failures against the
  backoff limit.
- A Secret carrying a certificate shows whose it is and when it expires, coloured as expiry
  nears, plus the whole chain (subject, SANs, issuer, validity). This works without
  revealing values, and the key is never read.
- PersistentVolumeClaims and PersistentVolumes name the other end of their binding and open
  it. An environment variable taken from a ConfigMap or Secret key opens that object.
- **Log search, rebuilt.** Matches are highlighted in place with "n of m", and Enter /
  Shift+Enter step between them; the funnel switches to filtering. Regular expressions
  (Alt+R) and match case (Alt+C) are supported, `!word` hides the lines that contain it,
  and while filtering the Context chip keeps 2 to 25 lines around each match, like
  `grep -C`. Double-click a filtered line to see it in the full log.
- A search can be pinned as a coloured highlight (Alt+P, up to five), which stays marked
  while you search for something else.
- A Levels filter (Error / Warn / Info) in the log panes. Lines with no level are always
  shown.
- Log panes count their error and warning lines. A click on the count, or Alt+↑ / Alt+↓,
  jumps between errors without hiding anything, and a strip beside the scrollbar marks
  every error, warning and match.
- A JSON log line opens into its fields with the chevron beside it.
- Clear in the log panes, without restarting the stream. Timestamps show in local time,
  with UTC one click away, and the panes remember timestamps, UTC and wrap across restarts.
- When a followed log stream ends, the pane says why: the connection closed while the
  container is still running, the container restarted, it exited (with its exit code), or
  it has not started yet.
- **Connection failures are explained.** A connect that fails says, in place of the list,
  which step failed, why, and with what (kubeconfig, context, server, user, sign-in method),
  with Retry and a terminal on the cluster.
- Reconnect re-reads the kubeconfig and re-runs its credential plugin without closing the
  tab, and an expired credential (HTTP 401) is re-resolved automatically.
- The cluster's `proxy-url` is honoured (HTTP, HTTPS, SOCKS5), including for exec and
  port-forward.
- Kubeconfig folders: pick a folder and every kubeconfig in it is read, including files
  added later. The kubeconfig is rescanned when the window regains focus.
- The sidebar's Recent kinds are remembered per cluster across restarts.
- A privacy policy, linked from About.

### Changed

- The Resources mode now looks like the Applications mode: the list sits in a card on the
  window's own tone instead of a black panel, and every table uses the same type, with
  small semibold headers, 12px rows with the name in semibold, and fainter row rules.
- Log panes colour the level word instead of the whole line, so a log where every line is
  `info:` no longer turns blue. Error rows carry a red bar and a faint wash, warning rows an
  amber bar, and timestamps are dimmed. The level is read from the first level word, from a
  JSON or `level=` field, or from klog's `E0928` header, and an indented stack trace takes
  the level of the line that threw it.
- Log panes no longer print terminal colour codes. Applications that colour their console
  output (ASP.NET, zap, Rails and most CLI tools) used to show `[40m[32minfo[39m` at the
  start of every line. .NET's `fail:` and `crit:` lines are coloured as errors.
- The log toolbar is shorter: Timestamps, UTC, Wrap, Clear and Save are in a `⋯` menu. A
  merged log with a single pod no longer repeats the pod's name on every line.
- Logs and shells open on the container named by
  `kubectl.kubernetes.io/default-container`, as kubectl does. Logs have one icon
  everywhere.
- Primary buttons, checked boxes and switched-on toggles are the app's own blue on every
  machine instead of the Windows accent colour, and red buttons stay red under the pointer.
- The command palette, the cluster switcher and the Preferences, About and shortcut panels
  sit on a grey card in the dark theme instead of black.
- The cluster switcher is a `+` after the last cluster tab, so the cluster in front is no
  longer named twice in the top bar.
- The status bar appears only when there is something to report; the server version moved
  to the tab's tooltip.
- Cluster-scoped kinds (Nodes, PersistentVolumes, ClusterRoles) say "Cluster-wide" in place
  of a greyed-out namespace picker, and no longer show an empty Namespace column.
- Gateway API kinds (Gateway, HTTPRoute, GRPCRoute and the rest) are listed under Network
  instead of CRDs.
- Pods in workload and node detail show their status as the same pill as the main list.
  Node detail's pod list is live, opens pods on double-click and Enter, and a drain watches
  for evictions instead of re-listing every two seconds.
- On Applications, the search box sits at the right of the title row, and the Sync column,
  the "Not in Argo CD" chip and group headings appear only when they have something to say.
- The YAML editor has a light-theme palette, and its Delete button is drawn as a
  destructive button, away from Apply.
- A credential plugin named bare in the kubeconfig (`command: aws`) is found where a login
  shell would find it, so it works when the app is launched from Finder, the Dock or a
  desktop launcher.
- kubeNimbus reads kubeconfig files itself. An empty kubeconfig is read as one with no
  contexts instead of an error, a key written twice keeps its last value as kubectl does,
  and a file that does not parse is reported with its line and column. One such file no
  longer hides the contexts in the other files.
- Updated Avalonia to 12.1.3, the exec terminal to SvcSystems.UI.Terminal 2.0.0, and
  YamlDotNet to 18.1.0.

### Fixed

- A crash-looping application no longer flickers between Degraded and Healthy between two
  back-offs.
- Esc returns from an application page to the list when the page was opened by
  double-click.
- A switched-on chip toggle (Wrap and the like) keeps its text readable.
- A misspelled field in a YAML apply shows as a refused field on real clusters, which
  answer it with HTTP 500 rather than 400.
- CRD list columns show an array or object value as kubectl does (for example Gateway API
  HTTPRoute hostnames), and resolve backslash-escaped dotted keys such as Crossplane's
  `crossplane\.io/external-name`.
- The multi-pod log pane no longer leaves a freshly started pod without lines, picks up
  pods that had not started yet, and marks them "not started" until they do.
- Workload and node detail no longer lose the selected pod when you switch inspector tabs.
- Refreshing a workload's detail updates the "Unhealthy only" list immediately.
- A Job is no longer offered a rollout restart, and a PersistentVolumeClaim or
  ServiceMonitor no longer offers "Logs (all pods)".
- Only one sidebar row is highlighted at a time.
- The list header, the fleet list, the Events list and the command palette fit narrow
  windows.
- The access review's "Loading…" no longer shows on the "Who can…" tab.
- On Linux with a fresh home directory, the discovery cache and settings are no longer
  written into the current directory.
- The no-kubeconfig screen no longer prints the same sentence twice.
- The demo cluster shows usage for every running pod.
- Discovery no longer lists a resource whose server reports `"verbs": []`.

## [0.4.0] - 2026-09-24

- A cluster that cannot be reached now says why. When the kubeconfig's credential plugin
  (`aws eks get-token`, `kubelogin`, `gke-gcloud-auth-plugin`, …) fails, the tab shows what
  the plugin printed instead of a JSON deserialization error, and a VPN or proxy page
  answering in the API server's place is named as such.
- With the advanced view off, the sidebar now lists about 20 everyday kinds instead of about
  35: Pods, Deployments, Services, ConfigMaps, Secrets, PVCs, Nodes, Namespaces and the like.
  API machinery hides wherever it is filed, including ControllerRevisions, Endpoints and
  EndpointSlices, IngressClasses, the second `events.k8s.io` Events row, LimitRanges and the
  CSI kinds. Nodes and Namespaces are now reachable in this view. The sidebar filter and
  Ctrl/Cmd+K still find everything.
- The advanced-view toggle has an eye-plus icon ("show more"). It used to show the sliders
  icon, which also marks the Config section.
- The Cluster section no longer lists Nodes twice. The second row was the metrics API's
  NodeMetrics, which now carries its own name (and PodMetrics likewise).
- Releases are no longer published as pre-releases just because the version starts with
  `0.`, so the newest one carries GitHub's **Latest** label and the README's download link
  lands on it. Only a suffixed tag (`-rc.1`) is still a pre-release.
- Choose a log range in pod and workload panes: last 200 or 1000 lines, the last 5 minutes,
  hour or day, or everything still retained. The pane shows when its scrollback limit trims
  older lines.
- Show only what is unhealthy on any list — one click or Ctrl+Z narrows pods, workloads or
  events to the ones in trouble, and they appear the moment they break and leave when they
  recover.
- Open any pod's or workload's logs from anywhere: press Ctrl/Cmd+Shift+L (or Ctrl/Cmd+K),
  type part of the name, press Enter.
- Hover any pod or workload in the list and click its logs icon to open its logs; Shift+click,
  or Shift+L, opens them full-size (Esc goes back to the split). A new "Open logs maximized"
  preference makes full-size the default.
- Node detail says more about the machine and what it is doing. The System card adds
  platform, every address, pod ranges, zone and region, instance type, provider ID and when
  the node joined. A new Events tab shows what the kubelet and the node controller recorded
  (disk pressure, evictions, restarts), and a new Usage tab charts measured CPU and memory
  with each figure as a share of allocatable.
- The Events list reads like `kubectl get events`: when each event last happened, its type,
  reason, the object it was about, how many times it happened and its message, newest first —
  and the search box finds events by reason, object or message.
- Open a pod's logs straight from where it is named — workload details, node details, an event
  about the pod, or an Argo CD application's resources — with L or the row's logs icon, instead
  of going back to the Pods list to find it. If the pod has gone since, it says so.

## [0.3.3] - 2026-09-22

### Added

- Deployments, StatefulSets and DaemonSets open on their pods, conditions and events.
  Pod rows support logs and shell shortcuts. The Actions menu offers scale and rollout restart.
- The namespace picker supports search, five recent namespaces and Ctrl/Cmd+Shift+N.
- Resource rows support L, P, S, F, E, R, Delete and `/` shortcuts.
  The workspace restores the selected kind, namespace and cluster tab.

### Changed
- Pods start loading before discovery finishes. Aggregated discovery uses two requests on supported servers.
  A disk cache skips discovery on warm connections and expires after six hours or a server-version change.
  The sidebar context menu can refresh the catalog immediately.
- **A new app icon, shared with pgNimbus.** The mark was redrawn so that its
  plate, field and broom match pgNimbus's exactly, and every icon size — window,
  taskbar, installer, Microsoft Store tiles — is now generated from one vector
  master instead of a set of per-size drawings that had drifted apart.
- **Dependency updates.** Avalonia 12.1.2 and SvcSystems.UI.Terminal 1.1.4 (the
  exec pane's terminal). No behaviour change is intended.

## [0.3.2] - 2026-08-29

### Added

- **kubeNimbus is on the Microsoft Store.** Windows can install it from the
  [Store listing](https://apps.microsoft.com/detail/9MZ3C28M65PB), which is the same build re-signed by Microsoft during
  certification — no SmartScreen prompt, and it updates itself. The downloads on
  the Releases page are unchanged and stay unsigned.
- **Installers for every platform.** Releases now carry an MSI for Windows, a
  `.dmg` for macOS and a `.deb` and `.AppImage` for Linux, beside the portable
  archives that were the only option before. The Windows install is per-user and
  needs no administrator rights; the macOS app is a real `.app` bundle you drag
  to Applications, ad-hoc signed so Gatekeeper says what is actually wrong
  instead of calling the download damaged; the `.deb` registers a desktop
  launcher and pulls in the libraries it needs. CI installs and launches each
  package on its own platform before a release is created.

### Fixed

- **A resource list no longer says a namespace is empty while it is still
  loading it.** Selecting a kind against a distant cluster showed the "No pods
  found" panel for as long as the list request took — a second or more — and
  only then filled in with the pods. The list now says what it is loading, and
  in which namespace, until either the first row arrives or the server confirms
  there is nothing there. A watch that reconnects, or one that fails outright,
  reaches the same states instead of flashing an empty list or spinning forever.
- **List columns no longer shift sideways on their own.** A column sized to its
  content grew to fit the widest value that had ever scrolled into view and
  never shrank back, and every such growth narrowed all the other columns at
  once — so scrolling, a watch update, or just the Age and Restarts cells
  ticking over would move text the reader was in the middle of reading. Columns
  now keep the width they open with, and can still be dragged to any other.
- **Releases no longer attach the Microsoft Store package.** The `.msix` is
  signed with a throwaway certificate for Partner Center and cannot be installed
  by anyone who downloads it, but it was being published as a release asset
  anyway.

## [0.3.1] - 2026-08-27

The first release with downloads. Everything listed under 0.3.0 below is in it —
that tag's build failed while archiving the Windows binary, so it never produced
a release.

### Fixed

- **The release pipeline could not package the Windows build.** The step that zips
  it wrote into a directory it never created, so the Windows archive failed after
  the binary had already been built and tested, and the release was abandoned
  rather than published half-finished. The other three platforms were unaffected.

## [0.3.0] - 2026-08-27

Tagged but never published: the build failed while archiving the Windows binary,
and 0.3.1 above is where all of this actually shipped. The 0.1.0 and 0.2.0
sections below were never cut as releases either, so there is nothing to
download for any of the three.

### Changed

- **A misspelled field in a manifest is now refused instead of quietly dropped.**
  Applying YAML asks the API server for strict field validation, so a typo like
  `contaienrs:` comes back as the server's own message naming the field — before, the
  server pruned the unknown field, reported success, and the apply silently did not do
  what the document said. The apply preview asks the same way, so the refusal arrives
  before anything changes. A server too old to accept the request (roughly Kubernetes
  before 1.27) still applies normally, and the editor says out loud that unknown fields
  are being dropped rather than refused on that cluster.

- **The Advanced view now hides sidebar sections, and nothing else.** It used to
  strip controls all over the content area — the CPU/memory columns and their
  sparklines, pod detail's Usage tab, the all-clusters toggle, both log toolbars'
  wrap/copy/download, YAML force-apply, the Helm and access-review commands, and a
  CRD's own low-priority printer columns. All of those are now always available.
  The switch governs the two sidebar sections most sessions never open — **Cluster**
  (APIServices, CSRs, ClusterRoles, admission and flow control) and **CRDs** — and it
  is **on by default**, so nothing is missing until you ask for a shorter list.
  The sidebar's own filter and the command palette still reach every kind whatever
  the switch says.
- **The sidebar is narrower and you can drag it.** It used to take about a quarter of
  the content area at every window size, which on a wide monitor was hundreds of
  pixels showing the same short kind names. It now opens at a fixed 224px, resizes by
  dragging its right edge, and remembers where you left it.
- **macOS: the app is called kubeNimbus.** It introduced itself as "Avalonia" in the
  menu bar, and its application menu was a placeholder. There is now a real menu bar —
  application menu with About and Preferences, plus Cluster, View and Help — carrying
  the same commands and the same shortcuts as the rest of the app.

### Fixed

- **The light/dark toggle could not leave dark.** It saved the chosen theme in a
  spelling the settings file does not accept, so the app fell straight back to
  following the operating system's theme. On a machine set to dark that made the
  button look one-way: light → dark worked, dark → light did nothing. An existing
  settings file written by the broken build is read correctly rather than reset.

## [0.2.0] - 2026-08-20

### Added

- **Argo CD is in the sidebar.** A cluster running Argo CD gets an **Argo**
  section, with a GitOps dashboard at the top of it: every Application on the
  cluster, the counts across all of them (Applications, Synced, Healthy, Out of
  sync, Degraded, Missing, Progressing), and a list ordered by what needs looking
  at first. Sync status and health are shown as two separate pills, because they
  answer different questions — an Application can be perfectly synced and
  degraded, which is exactly the case worth finding.

  Opening one shows what Git says it should be, what Argo made of that, every
  object Argo manages for it with its own sync and health, its conditions, and its
  deployment history. Any managed object is one click from its own manifest.

  **Sync** and **Refresh from Git** are on the row's context menu and in the
  command palette. Both ask for a confirmation first, and Sync's *Prune* option —
  the half of a sync that deletes resources which have left Git — is off unless
  you turn it on.

  It needs no Argo CD API server, no URL, no `argocd` binary and no second login:
  Argo keeps its Applications in the cluster as ordinary custom resources, so
  everything here goes through the same Kubernetes connection the rest of the app
  uses. An Argo CD that is only reachable from inside the cluster works fine.
  It also works on the built-in demo cluster, which now ships seven sample
  Applications.

- **The node pane now shows limits as well as requests, on the same track.** Each
  resource's bar carries the requested figure as its filled portion and the sum of
  the pods' declared limits as a lighter extent with a marker where it falls, and
  the row prints the limits total and what percentage of allocatable it is. Limits
  that add up to more than the node has are ordinary overcommit rather than a
  fault, so the marker pins at the end of the track in amber and the figure goes
  amber with it — never silently clamped into looking like a node that is exactly
  full. The pod-count row has no limit and shows none.

- **Container requests and limits are readable on pod detail's Usage tab.** Each
  container's CPU and memory now print what it asks for and what it is capped at,
  underneath the current and peak readings, together with the current usage as a
  percentage of the limit. They used to be reachable only by hovering a container
  chip. A container that declares no request, no limit, or neither says so in
  words rather than showing a blank — and because these numbers come from the pod
  spec rather than from metrics, they stay readable on a cluster with no
  metrics-server installed, where the notice explaining that now sits above them
  instead of replacing the whole tab.

- **Pod detail has an Overview tab.** The pod's conditions, its tolerations, its
  node selector, its QoS class and priority class, and the selected container's
  liveness, readiness and startup probes — each as its own section, rather than
  something to go and find in the YAML. The probe lines read the way
  `kubectl describe` writes them (`http-get http://:8080/healthz`,
  `delay=5s timeout=1s period=5s #success=1 #failure=3`), so a probe read here
  and a probe read in a terminal are visibly the same probe.

  A condition Kubernetes defines as good-when-true reads green when it is true
  and red when it is not; `DisruptionTarget` reads the other way round; and a
  condition type kubeNimbus does not recognise is shown in grey rather than
  claimed to be healthy. Everything comes from the object already on screen —
  no extra request, and it works on the demo cluster.

- **Apply now shows what it would change, before it changes it.** Pressing Apply
  in the YAML editor asks the API server to run the apply as a dry run and then
  shows the difference between the object as it is and the object as the server
  says it would be — as a diff of the manifest, with the changed lines in place,
  line numbers on both sides and the untouched parts collapsed to a few lines of
  context. Nothing is written until you press the second button.

  The diff opens inline, the way `kubectl diff` and `git diff` read; a **Split**
  toggle puts old and new side by side, and **Fields** lists the changed field
  paths instead, which is the view that can tell you a container was inserted
  rather than every container rewritten. Which one you pick sticks for as long
  as the tab is open.

  Because both sides come from the server, the preview includes what your text
  does not say: fields a defaulting webhook fills in, values a mutating
  controller rewrites, and the API server's own validation, which now refuses a
  bad manifest *before* the object moves rather than after. A field-manager
  conflict shows up here too, with its force-apply confirming under its own
  label. Server bookkeeping — `managedFields`, `resourceVersion`, `generation` —
  is left out and counted, so a one-line change reads as a one-line change;
  lists of containers, ports, env vars and volumes are matched by name, so
  inserting one container no longer reports all of them as changed.

  "The server reports this apply would change nothing" is its own answer, and
  the whole step can be turned off in Preferences → *Preview before applying*
  for anyone who wants Apply to go straight through as it used to.

- **Node detail, and cordon / uncordon / drain.** Double-click a node to open a
  pane showing its conditions, its taints, the version and image the kubelet
  reports, and — the number you actually open a node for — how much of it the
  scheduler has already promised away: CPU, memory and pod count as *requested
  against allocatable*, with a bar and a percentage each. A second tab lists the
  pods that are really on the node, with each pod's own CPU and memory requests,
  and opens any of them. Right-click a node (or use the command palette) to
  **cordon** it so nothing new schedules there, **uncordon** it to put it back,
  or **drain** it.

  The drain asks first and shows its plan before it touches anything: how many
  pods it will evict, how many it will leave in place (DaemonSet pods, static
  pods and finished pods, exactly as `kubectl drain` leaves them), and — by name —
  any pod it *refuses* to evict, because evicting it would destroy something that
  does not come back: a pod no controller owns, or a pod whose `emptyDir` data
  lives only on that node's disk. Each refusal names the option that would allow
  it, and ticking one updates the plan in front of you. While the drain runs you
  see every pod as it goes: evicted, held back by a PodDisruptionBudget and still
  being retried, or refused outright with the server's own reason. It runs inside
  kubeNimbus, and says so before it starts — closing the tab or quitting stops it
  partway, leaving the node cordoned with some pods moved; **Stop draining** does
  the same on purpose and then tells you exactly what state the node is in and
  how to finish or undo it.

  The demo cluster ships three nodes — one of them cordoned and reporting disk
  pressure — so the whole pane, the plan and its refusals work with no cluster at
  all; only the eviction itself needs a real API server, and it says so in place.

- **Tail every pod of a workload in one pane.** Right-click a Deployment,
  StatefulSet, DaemonSet, ReplicaSet, Job or Service (or anything else that names
  the pods it owns, custom resources included) and choose **Logs (all pods)** —
  also in the command palette — to get a single stream across every pod it owns,
  with each line prefixed by its pod and coloured to match. Lines are merged on
  the timestamps the server already sends, so a rolling deployment reads as one
  story rather than as two logs you have to interleave by eye: the replica
  draining and the replica coming up appear in order, in the same pane. Pods that
  appear join the stream on their own; a pod that is deleted stops streaming and
  keeps the lines it already sent, because what a terminating replica said last is
  usually the reason you opened the pane. Click a pod's chip to hide or show just
  that replica, filter the merged text as usual, and copy or download the result
  with the pod names attached. Very large workloads stream their first 50 pods and
  say so rather than opening hundreds of connections. Works on the demo cluster
  with no cluster at all.

### Fixed

- **The node pane's resource bars are the same length as each other.** CPU, Memory
  and Pods print different-width numbers, and the bars used to take whatever width
  was left over after them, so the three tracks ended at three different places
  and could not be compared row to row.

- **Log lines without a severity keyword were invisible in the dark theme.**
  Anything the app did not classify as ERROR, WARN or INFO — nginx access logs,
  plain `print` output, JSON lines, which is most real log output — was drawn in
  black on the dark theme's near-black background, in the pod log pane. Light
  theme was unaffected, which is why this went unnoticed.

- **Custom resources now show the columns their CRD asks for.** A
  CustomResourceDefinition declares what a list of its objects should show —
  cert-manager's Certificates want READY and SECRET, Flux's Kustomizations want
  READY and STATUS, an Argo Rollout wants its replica counts — and `kubectl get`
  has always honoured that. kubeNimbus showed all of them the same generic Status
  column; now it shows the same columns `kubectl get <crd>` does, resolved live
  from each object as the watch updates it. Turning on the advanced view is this
  list's `-o wide`: it adds the columns the CRD itself marked as lower priority.
  Nothing about built-in kinds changes — Pods, Deployments, Nodes and Events keep
  exactly the columns they had. A CRD that declares no columns, a resource served
  by an aggregated API, and a cluster where you cannot read CRDs all keep today's
  list rather than showing an error. The demo cluster gained a set of cert-manager
  Certificates so this is visible with no cluster at all.

- **A real terminal in the exec pane.** Exec now runs a full VT emulator instead
  of stripping escape codes, so the tools people actually exec in for work:
  `vi`, `top`, `htop`, `mc`, `less` and anything else that paints a screen draw
  properly, in colour, with the cursor where the program put it. The pane
  scrolls back, text can be selected with the mouse, and it tells the container
  how wide it really is — so nothing wraps at 80 columns any more just because
  the dock is wider than that. `Ctrl`+`C`, `Ctrl`+`D`, `Tab`, the arrow keys and
  the function keys all reach the shell, which means the terminal — not
  kubeNimbus — owns `Ctrl` chords while it has focus; **Copy and Paste are
  `Ctrl`+`Shift`+`C` / `Ctrl`+`Shift`+`V`**, or right-click, as in any terminal
  emulator. The command input box below the terminal is gone: you type into the
  terminal itself. One known gap: highlighted text drawn with a terminal's
  "reverse video" (`top`'s column header, `less`'s prompt line) currently renders
  unhighlighted.
- **Open a terminal on this cluster.** From the ☰ menu or `Ctrl`/`Cmd`+`K`,
  kubeNimbus starts your own terminal — Windows Terminal or conhost, Terminal on
  macOS, whatever `xdg-terminal-exec`/`$TERMINAL` resolves to on Linux — with
  `KUBECONFIG` set and the current context already pointed at the cluster in the
  selected tab. Your kubeconfig is never modified and never copied: the context
  is pinned by merging a tiny generated file ahead of it, which holds a context
  name and nothing else, so `kubectl`, `helm`, `k9s`, `stern` and `kubectx` all
  agree about which cluster that window is on. Each cluster gets its own pinning
  file, so two terminals on two clusters cannot end up pointed at the same one.
  If `kubectl` is not found, the terminal still opens and the app says so — it
  also notes that an app usually sees a shorter `PATH` than your shell does, so
  the tool may well be there. If no terminal could be opened at all, the exact
  `KUBECONFIG` value is shown to copy. On the demo cluster it explains that
  there is no kubeconfig behind sample data rather than opening anything.
- **Workload actions — scale, rollout restart, and delete — from the resource
  list.** Right-click a row (or use `Ctrl`/`Cmd`+`K`) for **Scale…**, **Rollout
  restart…** and **Delete…**. Each one arms a confirm strip above the list that
  names the object before anything happens: Scale reads the workload's current
  replica count and takes a new one, Restart stamps the pod template the same
  way `kubectl rollout restart` does — so the controller rolls the pods under
  its own update strategy, honoring surge, `maxUnavailable` and
  PodDisruptionBudgets, rather than deleting them out from under it — and
  Delete asks first (unless you have turned "Confirm before deleting" off).
  Whether an object can be scaled or restarted comes from the cluster itself,
  so a custom resource with a `scale` subresource or an embedded pod template
  gets the same actions the built-in kinds do. Failures are shown in place with
  the API server's own message, which for the common one (RBAC) names the user,
  the verb and the resource. Until now the only way to change a replica count
  was to edit YAML by hand.
- **Demo cluster.** With no kubeconfig and no cluster, **Explore demo cluster**
  (in the empty state, in `Ctrl`/`Cmd`+`K`, and in the cluster switcher's own
  group) opens a full sample workload set that ships inside the binary — pods
  in every interesting state, live-looking log streams, env vars and secrets,
  events, usage graphs, Helm releases and a realistic CRD catalog. No cluster,
  no credentials, no network. It is labelled as sample data throughout (tab
  name, switcher group, and a banner above the content for the tab's whole
  life), and the panes that genuinely need an API server — exec, port-forward,
  YAML apply and delete — say so rather than pretending. The dataset is the
  same one the screenshot harness renders, so the two cannot drift apart.
- **Open kubeconfig file…** in the no-kubeconfig empty state. Until now the only
  routes to a cluster were `$KUBECONFIG` — which a GUI launched from Explorer, a
  shortcut or the Microsoft Store never inherits — and dropping a file at
  `~/.kube/config` by hand, so a first run on a clean machine had no next step
  that could be taken from inside the app. Only the **path** is remembered (in
  the workspace, across restarts); the file is re-read through the normal
  kubeconfig chain at load and at connect time, so nothing is copied into app
  storage. A picked file that has since moved is listed as `missing` in the
  empty state's search list rather than failing the load.
- **Cluster switcher** (`Ctrl`/`Cmd`+`P`, or the cluster button in the top bar):
  one fuzzy-searchable list over both open cluster tabs and unopened kubeconfig
  contexts, grouped Open / Pinned / Recent / All. Matches on context name,
  cluster name and kubeconfig path, so `ppr` finds `payments-prod` and an
  opaque EKS ARN is still reachable by the cluster behind it.
- **Pinned clusters.** The handful you actually work in sit at the top of the
  switcher, every session. Persisted in the workspace.
- **Environment colours.** Clusters are classified production / staging /
  development from their context and cluster names and coloured accordingly —
  a dot on the switcher button, a left edge on each cluster tab, a pill in the
  switcher, and a red band under the command bar while a production cluster is
  selected. Right-click a cluster tab to correct the guess; the assignment is
  remembered.
- **`Ctrl`/`Cmd`+`1`…`9`** jumps straight to a cluster tab (9 = last).
- **Search the resource list by name** (`Ctrl`/`Cmd`+`F`, or the box in the list
  header). Matches name, namespace and — across clusters — the cluster, with a
  running "12 of 87" beside it so a filtered list never looks like a small one.
  `Esc` clears it, `Enter` moves to the rows, and a search that matches nothing
  says so and offers the way back rather than showing an empty table. The
  sidebar's box filters resource *kinds*; this one filters the objects.

### Changed

- **One bar of chrome at the top of the window instead of two.** On Windows and
  macOS the command bar is now the title bar itself, so the row that held only a
  window title and three buttons is gone and the content starts ~36px higher —
  about two more log lines in the inspector dock, permanently. Dragging,
  double-click to maximize, the window menu and Windows 11 Snap Layouts all still
  work, from the empty space in the tab strip. Linux keeps its system window
  decorations, where client-side ones would look out of place on half the desktops
  we ship for.
- The kubeNimbus wordmark is no longer drawn in the top bar. The window title and
  the taskbar icon already carry it, and once the bar became the title bar it was
  printing the window's own title back at it.
- The cluster switcher and the top bar's cluster button are no longer disabled
  when no kubeconfig context exists — they always carry at least the demo
  cluster, and gating them on "has contexts" made them dead on precisely the
  machine where the demo cluster is the only cluster there is.
- The no-kubeconfig empty state now leads with the file picker and no longer
  tells you to run `scripts/sandbox-up` — an instruction nobody who installed a
  released build can follow. Setting up a throwaway local cluster is covered in
  [CONTRIBUTING.md](CONTRIBUTING.md) and the README, where a contributor is
  already looking.
- The top bar's context dropdown is gone. It could not search, truncated the
  long auto-generated names managed Kubernetes hands out, and only chose what
  the `+` button would open — switching to an already-open cluster was a
  separate gesture. The switcher does both jobs.
- Cluster tabs scroll instead of squeezing the rest of the command bar off the
  right edge, and show an active-tab highlight.
- The command palette no longer lists every kubeconfig context; it offers the
  switcher instead, so a large kubeconfig can't bury every other command.
- **Inspector panels give their content the room back.** The bottom dock spent
  up to four stacked rows of chrome before anything you opened it to read: pod
  detail had an owner row, a container row, a tab strip and a per-tab toolbar,
  plus a full-width filter box on Logs. Tabs are now a compact strip that shares
  its row with the selected tab's tools, the owner chips ride the container row,
  and the Helm and access-review panels dropped title rows that only repeated
  their own dock tab. Roughly 100px of a 300px dock handed back, in every panel.
- Pod detail's environment list puts each variable's name beside its value
  instead of above it, and its events feed puts the count and timestamp on the
  reason's line — twice as many rows visible in the same space. "Reveal" now
  sits next to the reference it reveals rather than at the pane's right edge.
- Long inspector tab titles (a generated pod name is ~50 characters) trim with
  a tooltip instead of pushing the dock's tab strip onto a second row.
- **ConfigMap-backed environment variables show their value straight away.**
  Only Secrets are hidden now, behind an eye toggle that can also hide the value
  again — a ConfigMap is ordinary configuration, and a click to read
  `LOG_LEVEL=info` bought nothing. Nothing is fetched for a Secret until you ask
  for it, so the value still never reaches the app unrequested.
- **The port-forward panel was rebuilt.** Six rows became two: the panel title
  the dock tab already carried is gone, fields read local → pod in the direction
  the traffic goes, the local port is an empty box marked `auto` instead of a
  `0` that silently meant the same thing, Start and Stop are one button rather
  than a pair with one half always dead, and a running forward shows its local
  URL — selectable, copyable, openable — instead of a sentence about it.
- **The list's name filter is now covered by automated tests.** The thing they
  guard is specific: while a filter is on, kubeNimbus keeps watching every
  object, not just the ones on screen, so an update to something the filter
  hides can never make it pop back into a filtered list — and clearing the
  filter always gives you back the current state of everything, including
  objects that appeared or changed while it was on.
- **Changing the shortcut modifier while the app is open is now covered by
  automated tests.** Preferences → Shortcut modifier already applied without a
  restart — the shortcuts, the `F1` cheat sheet and every tooltip switch between
  `Ctrl` and `Cmd` immediately, and the modifier you switched away from stops
  working — and that behaviour was checked by hand against the running app for
  the first time. The tests are there so the half that would fail silently
  cannot come back: a modifier you have turned off continuing to work looks
  exactly like the setting doing nothing.

### Fixed

- **Every downloadable binary is now launched before it is published.** The
  0.1.0 release shipped Linux and macOS builds that could not start at all —
  they exited with an error before drawing anything — because the release
  workflow compiled each one and never ran it. CI and the release workflow now
  start the binary they just built, on a runner of its own platform, and refuse
  to archive or publish it unless its main window actually appears. A build that
  cannot start fails loudly instead of reaching a download page.
- Table columns ran into each other. A right-aligned value sat flush against the
  next column's text — `48 MiB16d` — and, worse, the `—` shown for a pod with no
  usage reading landed against its age and read as a negative one (`—5d`). Cells
  now have a gutter on both sides, and the column widths were re-cut so the last
  column still fits in a narrow window.
- Clicking a cluster in the switcher only worked when the click landed on the
  cluster's name. A pointer handler sat on the row's content panel, which in
  Avalonia doesn't receive clicks where no child covers it — so most of each
  row, and the row's own padding, selected the cluster without opening it. Taps
  are now handled on the list itself and resolved to the row underneath.
- Cluster tabs and switcher rows had no pressed state and no hand cursor, so a
  click gave nothing back until whatever it did became visible — and switching
  to the cluster you were already on gave nothing back at all.
- A cluster tab's status dot showed the same grey for "connecting" and "not
  connected", so opening a cluster looked like it had failed until it finished.
  Connecting is now amber, and the dot carries the connection status as a
  tooltip.

## [0.1.0] - 2026-08-02

First public release. Everything below is new.

### Added

**Connecting**

- Kubeconfig context discovery across the whole `$KUBECONFIG` chain plus
  `~/.kube/config`, with an explicit empty state that names the paths it
  searched (including the ones that didn't exist) and offers a rescan.
- Exec-plugin authentication — `aws eks get-token`, `gke-gcloud-auth-plugin`,
  `azure kubelogin` — resolved through the kubeconfig at connect time, and
  applied to watch and log streams as well as ordinary requests.
- Multi-cluster context tabs with drag-reorder and workspace restore.

**Browsing**

- Discovery-driven sidebar covering built-in kinds *and* CRDs, grouped into
  Workloads / Network / Config / Storage / CRDs. Nothing is hardcoded: an
  unrecognised API group falls through to CRDs automatically.
- Sidebar filter matching display name, API group and `kubectl` short names
  (`svc`, `po`), collapsible sections, and a pinned session-scoped **Recent**
  section.
- Namespace-scoped or all-namespaces live lists for any kind, backed by
  informer-style list+watch with `continue`-token pagination, resourceVersion
  resume, relist on 410 Gone, and exponential-backoff reconnect with the
  connection state surfaced inline.
- Explicit loading, empty, disconnected and error states throughout — no view
  renders as a blank rectangle.
- Owner-reference navigation (pod → replicaset → deployment) as clickable
  chips; double-clicking an Event navigates to its involved object.

**Inspecting**

- Pod detail docked along the bottom, Lens-style, resizable and maximizable:
  container chips with status and restarts, and tabs for logs, environment,
  events and usage.
- Live log streaming with follow mode, container picker, previous-container
  fetch, in-buffer search, ERROR/WARN/INFO colouring, timestamp and wrap
  toggles, copy and download.
- Environment tab showing `env` and `envFrom`, with `secretKeyRef` /
  `configMapKeyRef` displayed as references until an explicit per-row reveal
  fetches and decodes the value.
- Events as a scannable card feed with type colouring and a jump to the
  involved object.
- YAML view and edit with syntax highlighting, server-side apply through a
  field manager, conflict detection with an offered force-apply, and a
  two-step delete. Secrets keep `data` base64 in the editor with a separate
  opt-in decoded panel.
- Interactive **exec** into a container and **port-forward**, both over
  websockets, with ANSI handling and capped scrollback in the terminal.

**Measuring**

- Live CPU and memory from `metrics.k8s.io` in the resource list and per
  container, with the API version read from discovery. A cluster without
  metrics-server degrades to no CPU/Memory columns rather than an error.
- Usage graphs over the session's rolling 30-minute window: a sparkline beside
  each list number, and pod-total plus per-container charts in a Usage tab.
  A missing reading is drawn as a gap, not as zero.

**Operating**

- Read-only Helm release browsing — values, rendered manifest, notes and
  revision history — read straight from release Secrets, with no Helm binary
  involved. The section appears only on clusters that actually store releases.
- RBAC access review in three directions: your effective permissions via the
  API server's own `SelfSubjectRulesReview`; where a ServiceAccount's access
  comes from, via binding provenance; and cluster-wide "who can do X?", a
  local RBAC scan labelled as provenance with a one-click
  `SubjectAccessReview` to confirm any row against the API server. Partial
  results always say they are partial.
- Multi-cluster aggregated ("All clusters") lists for any kind, with a Cluster
  column, per-cluster reconnect handling, and an honest "n of m clusters serve
  X" when a kind isn't served everywhere.

**Shell**

- Command palette (Ctrl/Cmd+K), platform-aware shortcuts, an F1 cheat sheet,
  and light/dark themes.

**Project**

- NativeAOT as the shipping configuration, verified in CI on every change.
- A one-command sandbox cluster (`scripts/sandbox-up`) — single-node k3s in
  Docker preloaded with workloads chosen to make every UI surface non-empty.
- A headless screenshot harness (`tools/Screenshot`) that renders real Views
  without a display, a cluster or a Windows box.

### Security

- No credentials are ever persisted. Kubeconfig is the single source of truth
  and is re-resolved at connect time; the workspace file stores context names
  only. See [SECURITY.md](SECURITY.md).
- No telemetry of any kind, and no network traffic beyond the Kubernetes API
  servers you connect to. This is a permanent non-goal.

### Known limitations

- The macOS and Linux downloads are **unsigned** — macOS quarantines the app on
  first launch. Windows ships through the Microsoft Store only, which signs it.
- macOS and Linux builds are produced by CI but have had far less hands-on
  testing than Windows.
- No `linux-arm64` or `osx-x64`-specific testing beyond the build itself.
- Helm is read-only; install, upgrade and rollback stay Helm's job.
- Usage history is session-scoped and bounded at 30 minutes by design. Long-range
  metrics history is a non-goal — that's Prometheus's job.

[Unreleased]: https://github.com/Shman4ik/kubeNimbus/compare/v1.3.0...HEAD
[1.3.0]: https://github.com/Shman4ik/kubeNimbus/releases/tag/v1.3.0
[1.2.1]: https://github.com/Shman4ik/kubeNimbus/releases/tag/v1.2.1
[1.2.0]: https://github.com/Shman4ik/kubeNimbus/releases/tag/v1.2.0
[1.1.0]: https://github.com/Shman4ik/kubeNimbus/releases/tag/v1.1.0
[1.0.0]: https://github.com/Shman4ik/kubeNimbus/releases/tag/v1.0.0
[0.8.0]: https://github.com/Shman4ik/kubeNimbus/releases/tag/v0.8.0
[0.7.0]: https://github.com/Shman4ik/kubeNimbus/releases/tag/v0.7.0
[0.6.0]: https://github.com/Shman4ik/kubeNimbus/releases/tag/v0.6.0
[0.5.0]: https://github.com/Shman4ik/kubeNimbus/releases/tag/v0.5.0
[0.4.0]: https://github.com/Shman4ik/kubeNimbus/releases/tag/v0.4.0
[0.3.3]: https://github.com/Shman4ik/kubeNimbus/releases/tag/v0.3.3
[0.3.2]: https://github.com/Shman4ik/kubeNimbus/releases/tag/v0.3.2
[0.3.1]: https://github.com/Shman4ik/kubeNimbus/releases/tag/v0.3.1

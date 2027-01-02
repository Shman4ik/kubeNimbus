# The Applications mode

> Part of the kubeNimbus engineering contract, moved out of `CLAUDE.md` so it loads only when relevant. Same discipline applies: keep it current in the PR that changes what it describes.

A second way into a cluster tab, beside the explorer (now the **Resources** mode, which is
unchanged). It exists for one job: "someone pinged me that service X is broken", or "I just
deployed, is everything green?". Before it, reaching a log line meant cluster tab,
namespace, sidebar kind, row, pod, logs. Now the first screen of a cluster tab is a list of
applications with their health and a one-line reason, and one Enter lands on a page with
the facts, the pods and the logs.

The product principle behind every rule below, stated by the owner: when there is no hurry
they use Claude Code with kubectl instead of this app. So this mode only wins under time
pressure — a glance, no typing, one click to the right log line, the same answer every time.
Anything that needs "thinking" is out of scope.

Code: `KubeNimbus.Core/Applications/` (the rules, UI-free), `ApplicationsViewModel`,
`ApplicationRowViewModel`, `ApplicationPageViewModel`, `ApplicationsView`,
`ApplicationPageView`, `Controls/TimelineStrip`, `Controls/RadioChip`, `Views/RowActionStrip`.

## What an application is

An **Argo CD Application** wherever one tracks the workload; otherwise **the workload
itself** — a Deployment, StatefulSet, DaemonSet or CronJob, and a standalone Job only while
it is running or has failed (a finished Job is history, not something that is up or down; a
CronJob's Jobs belong to the CronJob). ReplicaSets and pods are never rows: they are what
the rows are made of.

1. **Argo claims a workload by its own status first.** `status.resources` lists every object
   an Application manages by group, kind, namespace and name, and that is matched first. Only
   a workload no status lists falls back to Argo's two tracking marks — the
   `app.kubernetes.io/instance` label and the `argocd.argoproj.io/tracking-id` annotation,
   whose first field (up to the colon) must equal the Application's name, so `checkout`
   never claims what `checkout-v2` tracks. An annotation naming another app outranks the
   label. **The fallback looks only in the namespaces the Application deploys to**
   (`ApplicationCatalog.DeployNamespaces`: `spec.destination.namespace` and every namespace
   its `status.resources` lists). It used to look across the cluster, and a label is written
   by whoever writes the workload while an Application's name is chosen by whoever writes the
   Application, so an Application named after another team's instance label claimed that
   team's Deployment — and the page's Restart then targeted it. An Application with no
   destination namespace and no status yet claims nothing by label until Argo has written what
   it manages. `status.resources` itself is no stronger: Argo's CRD has no status
   subresource, so whoever can write an Application can write its status, and pass 1 is as
   trustworthy as the Application. The confirm strip names the object it is about to restart,
   which is the check that remains.
2. **A tracked workload gets no row of its own.** Two rows for one thing would double every
   problem the list exists to point at.
3. **No Argo API server, and no history of our own.** Argo is read through its CRDs exactly as
   [argo-cd](argo-cd.md) reads them, and nothing from a watch is persisted: "what changed"
   comes only from what the cluster still holds.

## The rules (Core)

`ApplicationRules.Evaluate` is a pure function from an `ApplicationInput` (workloads, their
ReplicaSets, a CronJob's Jobs, their pods, an optional Argo Application, optional Events,
and *now*) to a status, a one-line reason and findings. Every rule is pinned by
`ApplicationRulesTests` with a negative case; `ApplicationSupportTests` pins the rest.

1. **Deterministic and read from status.** Container states and last terminations, pod
   conditions, controller conditions and rollout counters, Argo's own status. No model, no
   heuristics over log text. The same cluster produces the same page every time.
2. **A finding is a fact, not a diagnosis.** It has a severity, a one-sentence title, a
   detail, and **evidence that quotes the field it was read from** (`field: value`, or the
   Event with its reason and count). The page's subtitle says "Facts read from the cluster,
   not a diagnosis", and a page where nothing fired says so and adds that this is not proof
   users are fine.
3. **Status is the most urgent implication.** Each finding says which status it pushes the
   app toward; the app takes the earliest in `AppStatus` order — Degraded, Missing,
   SyncFailed, Unknown, Stalled, OutOfSync (the "Needs attention" group), then Progressing,
   Suspended, Healthy — folded with Argo's own health. Pod facts outrank a Healthy Argo
   verdict: Argo can call a Deployment Healthy while one of its pods crash-loops.
4. **Time is an argument.** Every rule takes *now*; nothing reads the clock. That is what
   makes the rules testable and what lets the demo cluster read its fixed dataset at
   `DemoData.Now` (see below). "Recent" is one hour (`RecentWindow`): an OOM kill an hour
   old on a container that is running again is history (Info, moves nothing); ten minutes
   old it is a Warning in the reason line, still without making the app unhealthy.
5. **A pod that became un-Ready less than two minutes ago is warming up** (`WarmUpGrace`),
   so a rollout's new pod does not flash the app Degraded.
6. **The reason line is the two most urgent distinct findings**, joined by " · " —
   "Crash-looping (exit 1) · 2 pods not created: namespace quota". A scheduler message is
   reduced to its shortage, "Insufficient" first, because the scheduler lists taints before
   the resource that is actually short.
7. **The list needs no Events.** Every rule reads object status; the page adds Warning Events
   as evidence (BackOff, FailedScheduling, FailedCreate, Unhealthy) and as timeline marks.
8. **A workload short of Ready pods that no rule explains still says so** (`unavailable`), so
   the list never calls an app healthy on the strength of silence.
9. **A crash loop is read in every phase of its cycle, not only while it waits.**
   `waiting: CrashLoopBackOff` is one phase. Between two back-offs the kubelet starts the
   container, it runs for a few seconds (and is Ready, with no readiness probe), then sits
   `terminated` until the kubelet notices. Reading only the waiting phase made the sandbox's
   `crashloop` Deployment read Healthy, then "0 of 1 pods Ready", then crash-looping, on one
   page within 25 seconds — the opposite of "the same answer every time".
   `ContainerFacts.IsCrashLoopingAt(now)` therefore also counts a running or terminated
   container that has restarted at least twice and whose latest run failed (non-zero exit),
   lasted under ten minutes and ended under ten minutes ago. Ten minutes is the kubelet's own
   number: it resets the restart back-off after a container has run that long without a
   problem. The run-length bound is what keeps a node restart out: every pod on the node comes
   back with a fresh non-zero exit and a high restart count, but the run that exit ended had
   lasted hours. The evidence quotes the phase the container is actually in
   (`state.running.startedAt`, `state.terminated`, or `state.waiting.reason`), never a field
   the object does not hold. `Every_phase_of_a_crash_loop_gives_the_same_verdict` pins it,
   with a node restart, a single crash and ten quiet minutes as the negative cases.

The rule set for this pass: CrashLoopBackOff, OOMKilled (with the memory limit, or the fact
that there is none), ErrImagePull/ImagePullBackOff, CreateContainerConfigError /
CreateContainerError, Unschedulable, running-but-not-Ready, ReplicaFailure (quota),
ProgressDeadlineExceeded, rollout in progress and the old version serving alone, StatefulSet
and DaemonSet revision lag, a failed Job (BackoffLimitExceeded, DeadlineExceeded) and a
CronJob whose last Job failed, a suspended CronJob, a paused rollout, Argo operation
Failed/Error, ComparisonError, OutOfSync (not attention while a sync is running), Missing,
and Argo's own Degraded/Unknown when nothing read from the workloads explains it.

## Data honesty (Kubernetes semantics)

1. **The kubelet keeps one terminated container per container name.** Its
   `validateContainerLogStatus` (`pkg/kubelet/kubelet_pods.go`) serves `lastState.terminated`
   for `previous=true`, and for `previous=false` the running container, else the terminated
   one, else `lastState.terminated` again. So for a container **waiting** in CrashLoopBackOff
   `logs` and `logs --previous` return the *same* run. `PodLogRuns.For` follows that code:
   such a container has one "Last run", and the page offers "Run before" only where a
   distinct earlier run exists (a container running, or itself terminated, with a last
   termination). Both branches also need a non-empty `containerID`, the kubelet's signal that
   it still has the container. The prototype's "Run before" tab on a waiting pod is exactly
   the mistake this avoids; `PodLogRunsTests` pins it and a mutation offering two runs turns
   it red.
2. **Restarts cannot be dated past the last one.** Per container only `lastState.terminated`
   is known. The timeline draws one termination per container, never one per restart, and
   the Restarts column's tooltip says so. The column is red only when the last restart ended
   within the hour.
3. **Events live about an hour.** The page says "No Warning events in the last hour", never
   "no events", and the timeline window is bounded by the same hour.
4. **"No logs" is a state with a reason** (`PodLogRuns.NoLogsReason`): not scheduled (with the
   scheduler's message), image cannot be pulled, container could not be created, being
   created, init container not finished, phase. Never an empty panel.

## The list

1. **It holds its own subscriptions.** One list+watch per kind (Deployment, StatefulSet,
   DaemonSet, CronJob, Job, ReplicaSet, Pod, and Argo's Application when discovery serves it),
   through the connection's shared watches (`ClusterClient.Watches`), subscribed the first time
   the mode is shown for a tab and dropped only when the tab closes. The Resources list's
   subscription is never touched, so switching modes restarts nothing in either direction.
   Since 2026-10-12 the two share the source when they read the same collection: Pods across
   the cluster are listed once for both, and the Resources list of any of these kinds in one
   namespace is a filter of what this mode already holds.
2. **Narrow RBAC is the expected case.** Each kind is tried across the cluster. A 403 (on the
   list, or on the watch where list is allowed and watch is not) moves it to one watch per
   namespace from `ApplicationScope.CandidateNamespaces`: the kubeconfig context's namespace,
   the selected namespace, the recent namespaces, and every Argo destination (plus `argocd`
   for Applications). New Argo destinations extend the fallback as they appear. **The list
   states what it covers and what was refused**, in the API server's words — a silently
   partial list reads as "all is well" exactly where it is not looking. With nowhere to fall
   back to, it says what to do.
3. **A Reset clears only its own scope.** One namespace's watch relisting after a 410 must not
   blank the others; `A_reset_in_one_namespace_keeps_the_rows_of_the_others` pins it.
4. **No verdict before the data (UI rule 18).** "No applications found" is said only after every
   read has delivered `Synced` or been refused. Rows appear as soon as they can be built, and
   while some kinds are still arriving the title line says "Still reading Pods…" instead of a
   spinner over rows that are already useful. The seven built-in kinds start as soon as the
   tab is connected, without waiting for discovery
   ([startup-performance](startup-performance.md)). Discovery still counts as a read until it
   answers: it decides Argo CD's kind and drops a built-in kind the server does not list, so
   "No applications" waits for it. When nothing else is pending the page says "Reading the
   cluster's resource types…". "Connecting to …" ends when
   the reads start, not when the tab's connect finishes: the tab is connected after `/version`
   but still connecting through namespaces, discovery and the metrics probe. On an EKS cluster
   signed in through AWS SSO that gap was seconds, and the page drew "Connecting to …",
   "No applications found" and then "Reading …" over each other in one cell.
   `While_the_catalog_is_read_the_page_says_so_and_nothing_else` stops a real connect in
   that gap with a server that answers only `/version`.
5. **Rebuilds are coalesced and off the UI thread.** Watch events mark the store dirty; a
   200 ms timer takes one snapshot and assesses it on the pool (`SnapshotIndex` keeps it
   linear in pods rather than apps × pods); a 30 s tick re-reads *now*. The snapshot is
   taken on the UI thread, so it only copies references: each Argo Application is parsed
   once per object version (a `ConditionalWeakTable` keyed on the `DynamicResource` a watch
   update replaces), not once per rebuild. Rows are updated in place by key, and the visible
   collection is synced by moves while a few rows change; past 32 rows coming or going (a
   search that narrows 2,000 rows to 20) it is replaced in one Reset and the selection put
   back, which the list's own scroll offset survives. The watch events arrive in batches
   (`AsyncBatching`), one awaited hop each, where they used to be posted unawaited one by
   one.
6. **Search matches name and namespace, never status** (UI rule 13's reason: "Degraded" would
   match whatever is broken, and that question has a chip). The chips are one-of: a
   `RadioChip` is a ToggleButton a click turns on and never off, because a plain one over a
   two-way binding unchecked itself while the list stayed narrowed — the binding does not
   re-read a source that refused the write, which only the harness's pointer click caught.
   Workloads whose every namespace is `kube-*` are hidden behind a chip stating their count.
   Filter-matched-nothing is its own state, with the way back. The search box sits at the right
   end of the title row, where the Resources list keeps its own, so "find a thing in this list"
   is in one place in both modes; the chips have the row under it to themselves.
7. **No `Width="Auto"` columns** ([datagrid-auto-columns](datagrid-auto-columns.md)): the list
   is a `ListBox` with fixed-width columns and one star column, header and rows sharing the
   same `ColumnDefinitions`. A group caption rides in the first row of its group, the
   switcher's pattern, and the row body is what lights up — **only when two groups are on
   screen**: under the Needs attention chip, or on a cluster with nothing wrong, the one caption
   repeated what the chip already said. The Sync column (header and cells) and the "Not in
   Argo CD" chip are shown only while some application is an Argo one (`HasArgo`): otherwise
   the column is a column of dashes and the chip is the same list as All. Its `Auto` column
   holds a fixed 100px or nothing, so it cannot ratchet.
8. **Last deploy** is Argo's newest `status.history` entry (a short SHA, or `chart 62.3.0` for a
   Helm chart source), else the newest ReplicaSet's creation with its revision; accent when
   under an hour, which is also the "Deployed < 1 h" chip. A StatefulSet or DaemonSet outside
   Argo shows "—": its ControllerRevisions are not read for the list. Only the revision is set
   monospace (`LastDeployRevision`); the age and "never synced" are words (`LastDeployAge`).
9. **The namespace picker narrows what was read; it starts no watch** (2026-10). It sits beside
   the title, where the Resources list keeps its own, and takes the same gestures
   ([several-namespaces](several-namespaces.md)): Ctrl/Cmd+Shift+N opens it with its search
   focused, typing filters, ↓ goes to the rows, a click or Enter chooses one namespace alone and
   closes, and a row's box, Ctrl/Cmd+click or Space adds or removes one and keeps the picker
   open. The All namespaces row's box clears the choice. The button reads All namespaces, one or
   two names, or "3 namespaces" with the names in its tooltip. Five decisions:
   - **The tab's selection, shared with Resources and kept by the workspace** (2026-10-12).
     It was its own, session-only and opening on All namespaces, so that the Resources list's
     default (the kubeconfig context's namespace) would not narrow the whole-cluster view; the
     owner asked for one choice that survives a restart. The Resources default moved to All
     namespaces instead ([several-namespaces](several-namespaces.md), "What is kept").
   - **Its rows are the namespaces applications run in, with their counts**, taken from the
     rows rather than a namespace list. It offers only what narrows to something, and it works
     where RBAC refuses `list namespaces`. A chosen namespace whose last application went away
     stays in it, so the choice can be seen and undone, and the list says "No applications in …".
   - **A chosen kube-* namespace shows its applications**, and the kube-* chip goes while any
     namespace is chosen: choosing one is asking for what is in it, and the chip would do
     nothing. The chips' counts and the empty states follow the choice ("in payments", "in the
     3 chosen namespaces"). An application in several namespaces shows when any is chosen.
   - **The check is drawn, not a `CheckBox`**, and the view model is the one writer of
     `ApplicationNamespaceChoice.IsChecked`, for the reason several-namespaces.md gives. The
     row's accessible name says ", chosen". A click on a row first toggled here; it was changed
     to "this one alone" so both pickers read a click the same way.
   - **A toggle updates the rows' checks in place**, so the row the keyboard is on keeps its focus;
     the rows are rebuilt only when the picker opens and as its search is typed.

   The title line's "· All namespaces" went with it: beside a picker reading the same words it
   was the same fact twice (UI rule 20). The scope is stated only when the reads fell back to
   namespaces under narrow RBAC (`IsScopeNarrowed`), which is the case it was there for.
10. **A header click sorts** (2026-10): ascending, descending, then the list's own order, the
   resource grid's three states for its reason ([resource-grid-resize-sort](resource-grid-resize-sort.md),
   rule 6). The headers are buttons, so the whole cell is the target (UI rule 8), and the arrow
   is drawn into the text. `ApplicationRowComparer` follows the resource grid's two rules: a
   column is compared by what it means (Pods as the Ready fraction, with "—" as no value and
   "0/0" as fully Ready; Restarts as a count; Last deploy as an instant, ascending being the
   most recent, as Age is), and a row with no value sorts last ascending (an app outside Argo
   has no Sync). Where a column is a verdict, ascending is worst first: Health in `AppStatus`
   order, Sync OutOfSync, Unknown, Synced. The tie-break is the name, then the key, and is not
   reversed. The sort is **maintained**: every rebuild orders the rows again, so a row whose
   value changes on a watch event moves, as the same instance. The group captions stay under
   the list's own order and a Health sort, where the groups are contiguous, and go under any
   other column, where they would head rows that are not theirs. Session state; not persisted.
11. **A right-click on a row opens its menu** (2026-10-21, the owner's ask): Open, then on an
   app Argo CD tracks Sync, Sync with prune…, Refresh from Git and Terminate sync…, then
   Restart…, Show in Resources and Copy name. The right-click selects the row it lands on and
   opens nothing else (a right-click raises `RightTapped`, never the `Tapped` that opens a row),
   and every item acts on the selected row, as the Resources grid's menu does; a right-click
   below the last row opens no menu (`OnListContextRequested`), because the items would then act
   on whichever row was selected before. The Argo items are hidden on an app Argo does not
   track, as the page's Sync button is, and Terminate is disabled unless Argo reports the sync
   Running. The actions are the page's, built once in `ApplicationActions`, and they report on
   **the list's own strip** above the rows (`ApplicationsViewModel.PendingAction`), because the
   page's strip is not on screen while the list is: Sync and Refresh fire on the click and leave
   a one-line result, prune, terminate and restart ask there first. The palette's Argo items do
   the same while the list shows ([argo-cd](argo-cd.md#what-the-palettes-argo-items-act-on)).
   Opening a page clears a finished result off the list's strip, so going back shows no stale
   line; one still in flight stays. Show in Resources reveals the app's main workload (the one
   Restart acts on), or the Application object for an Argo app that has no workload yet.

## The page (layout A)

1. **It reads the list's snapshot.** Every rebuild re-reads the open page's application, so the
   page is live with no watch of its own. What it adds, once per namespace when it opens:
   Warning Events (evidence and timeline), the Services / Ingresses / HTTPRoutes / HPAs /
   PDBs its pods are wired to, and `argocd-cm`. Each failure is stated where its answer
   would have been.
2. **Linked resources come from spec references, not labels** (`LinkedResources.Find`): a
   Service whose selector matches the pod template's labels, an Ingress or HTTPRoute backed by
   one of those Services, ConfigMaps and Secrets the pod spec mounts or reads, the HPA by
   `scaleTargetRef`, the PDB by selector, PVCs from volumes. A click switches to Resources
   with that object selected (`ClusterTabViewModel.RevealInResources`: kind, namespace, then
   the row as soon as the watch delivers it).
3. **Logs are the aggregated pane, embedded — no third pipeline.** One
   `WorkloadLogsTabViewModel` over every selector-bearing workload of the app in its first
   namespace (a CronJob contributes its latest Job), with `WorkloadLogsOptions`: no pod strip
   (the page's Pods list is the selector), a focus pod, the run before, and Errors only over
   the same severity classes the lines are coloured with. A crash-looping pod is preselected
   on its last run, and the log ends with "Container worker exited with code 1 (Error) at
   08:54:36" (`Footer`, drawn after the last line inside the same scroll). Selecting a pod
   re-includes buffered lines; every pod keeps streaming.
4. **The timeline** (`ApplicationTimeline`) draws deploys (Argo `deployedAt` with the
   revision, and ReplicaSet creation with its revision — merged into one mark when the
   ReplicaSet follows the sync within a minute, since they are one deploy), container
   terminations and Warning events, over the smallest of 15, 30, 45 or 60 minutes that holds
   every mark from the last hour. The caption names the deploy before the window. Hovering a
   mark shows its detail; the kind is always in words as well as colour.
5. **What changed** (`PodTemplateDiff`): the current against the previous ReplicaSet, matched by
   `deployment.kubernetes.io/revision` — image, resources, command/args, env names added,
   removed or changed and where they come from, envFrom, mounted ConfigMaps/Secrets/PVCs, the
   service account, and a rollout restart. **No env value and nothing from a Secret is ever
   printed**: two different literals say "value changed". `No_env_value_is_ever_printed` pins
   it and a mutation printing the value turns it red. A compare link comes from the
   Application's `repoURL` and its two latest history revisions for github.com, GitLab
   (`/-/compare/a...b`), Azure DevOps (`branchCompare?baseVersion=GC<a>&targetVersion=GC<b>`,
   https and ssh forms) and Bitbucket Cloud (`branches/compare/<newer>..<older>#diff`); an
   unknown host shows both SHAs, a chart source shows the chart versions, and nothing else is
   guessed. It opens in the system browser.
6. **Actions reuse what exists.** Restart arms the very confirm strip the Resources list uses
   (`RowActionStrip`, UI rule 17). Sync fires on its click and the same strip is its result
   line; it is a `SplitButton` whose arrow holds "Sync with prune…", the one sync that asks
   (it deletes what Git no longer declares; see [argo-cd](argo-cd.md), item 9). The arrow is a
   template part with no text, so the view gives it a tooltip through a style, which is also
   its accessible name. Edit YAML opens the existing editor in the Resources
   dock — and when the Argo app has `selfHeal: true`, the strip first says Argo will revert a
   manual edit and names the Git path. "Open in Argo CD" exists only when `argocd-cm`
   `data.url` was readable (hidden in the demo cluster, which has no Argo UI to open), and
   that ConfigMap is read from **Argo's own namespace, never the Application's** unless the two
   are the same — `ArgoUi.ConfigMapNamespace`, whose rule is in
   [argo-cd](argo-cd.md#where-open-in-argo-cd-goes). The button's tooltip names the host it
   opens and where the address came from; only http and https are opened. The link is the
   **first** item of the action row, left of Restart… (#440): it shows once the ConfigMap has
   been read, which can be seconds after the page opened, and as the last item it pushed the
   right-anchored buttons left under a pointer already on its way to Sync. The tab remembers
   the address per Argo namespace (`ApplicationsViewModel.KnownArgoUiBaseUrl`, memory only), so
   later pages show the link at once; each page still reads the ConfigMap and records what it
   found. `ApplicationsChecks.ActionsHoldStill` (scenario `applications-page-sync`) gives the
   page an address and fails if any button moves.
7. **Esc returns to the list with the same row selected**, from anywhere on the page except a
   text box, whose Esc is its own. The page takes focus when it opens, and that is posted at
   Background priority from `ApplicationsView` rather than done on attach: a double-click
   opens the page from inside the second press, and the ListBoxItem under the pointer took
   focus *after* that handler returned — so focus sat on a row the page had just hidden, and
   Esc went to the hidden list. A press on the page's background also focuses the page,
   because nothing there is focusable and focus would otherwise stay wherever it was. The
   harness opened pages with Enter only, which is why it passed; `ux-applications-keys` now
   double-clicks a row and presses Esc, and that step fails without the fix.
8. **One click opens a row** (2026-10, the owner's call), an exception to UI rule 2's
   double-click. The list is navigation, not selection: no row key needs a row selected
   without opening it, so the first click of a double-click did nothing anyone could see. The
   row menu (list rule 11) selects with the right button, which never opens. `AppSettings.OpenApplicationsOnSingleClick` (on by default, a
   card on the preferences page's General tab) turns it back into a double-click; it is read at the click.
   A click with a modifier only selects. The row opened is the item under the pointer, and a
   click that arrives while a page is already open does nothing, so the second press of a
   habitual double-click cannot rebuild the page it just opened. The Resources grid keeps
   double-click whatever the setting says: there a click selects the row the keys, the menu
   and the confirm strip act on, and opening an inspector on every such click would be noise.
9. **Both controls named Applications go back to the list from a page** (2026-10). The page
   shows two: its "‹ Applications" link and the command bar's mode segment, which is selected.
   The link went back; the segment did nothing, because pressing a selected `ListBoxItem`
   changes no selection. Now a press on the selected segment, and `ShowApplications`
   (Ctrl/Cmd+Shift+A) while the mode is already showing, close the page — what a second press
   on the active tab does in a tab bar. From Resources the segment only switches mode and the
   open page is kept, because switching mode never loses state. `MainWindow` reads the mode in
   a tunnelling `PointerPressed` on `ApplicationsModeItem`, before the `ListBox` selects on the
   same press. `ux-applications-keys` checks both directions.
10. **The left column is the reader's to size** (2027-01, the owner's ask: findings and their
   evidence often want more than 390px). A `GridSplitter` sits in the gap the two columns
   already had, so the page looks the same until it is dragged. It follows the sidebar's rules
   ([sidebar-width](sidebar-width.md)): an absolute column beside a star one, one global value in
   `settings.json` (`ApplicationDetailsWidth`, 300 to 1000, 390 by default), written when the
   drag ends and mirrored onto the other clusters through `DetailsWidthChanged`. Two things
   differ. The column's `MaxWidth` follows the page's width so the logs keep at least 480px, and
   a width narrowed that way is never written back, so it returns when the window grows. And the
   arrow keys, which raise no drag event, are stored on key release. `ux-application-page-splitter`
   drives all of it with real pointer and key events.

## The mode switch

A segmented `ListBox` in the command bar, right of the sidebar toggle and left of the cluster
tabs, bound by index (one value, no toggling command — UI rule 8b) and carrying the `User`
decoration role (UI rules 12 and 15). The sidebar toggle is invisible in the
Applications mode, which has no sidebar for it to act on, but keeps its slot: it is disabled and
drawn at zero opacity (out of the Tab order and the UI Automation control view), never
collapsed, because a collapsing control would slide the mode switch under the pointer. The
mode is session state in `workspace.json` (`ShellMode`), default Applications; both modes'
views stay alive, one hidden. Ctrl/Cmd+Shift+A and +R, the palette (the mode not on screen),
the macOS View menu and the F1 sheet all come from the catalog.

The mode is the shell's, so a tab learns which one shows through `IsApplicationsModeShown`,
stamped by the shell on every tab it holds. The palette's Argo CD items read it (#364): in this
mode they act on the open page's Application, or else the selected row's (opening its page), arm
the page's own strip rather than the hidden Resources one, and offer nothing for
an application no Argo Application tracks (argo-cd, "What the palette's Argo items act on"). The
palette's other selected-row items (logs, previous logs, exec, port-forward, Edit YAML, delete,
scale, node and CronJob actions, the ServiceAccount access review) are not offered in this mode
at all (#373): they act on the Resources list's selection, which this mode hides, and "Delete
resource" for a row nobody can see broke UI rule 20. With a page open the palette offers the
page's own Edit YAML and Rollout restart instead, named after the application and landing on
the page's strip or editor, and built as plain items: `Catalog()` would append the list's R and
E keys, which the page does not handle; the page already shows its logs, and exec, port-forward and delete
are not page actions. `ApplicationsModePaletteTests` pins both halves; removing the mode branch
in `BuildPaletteItems` lists Delete resource, Logs and Exec for the hidden pod again.
The two list-level items that change the Resources list are not offered here either (#380):
"Show only unhealthy rows" (and its way out, "Show every row, healthy ones too") and "Reset the
list's columns" were gated on `IsResourceListVisible` and `SelectedKind`, which stay true while
this mode hides that list, so they changed a list nobody could see and the change only showed on
the way back. The Applications list has no column choice, and its own narrowing is the Needs
attention chip, a question about apps rather than rows and one click away on the list, so neither
item is redirected to it. The namespace items stay: the namespace belongs to the tab and both
modes. `ApplicationsModePaletteTests.In_the_applications_mode_the_resource_list_items_are_not_offered`
pins it; dropping either `!IsApplicationsMode` gate lists that item again.
The Fleet view toggle is not offered here either (#384): it lives on the Resources list's bar, so
the row aggregated a list this mode hides. The palette's kind rows ("Pods", "Deployments", …)
**switch to the Resources mode and select that kind**, the owner's decision on #384
(2026-10-24): a kind is a Resources destination, and selecting it on a hidden list was a pick
nobody saw. `ApplicationsModePaletteTests.In_the_applications_mode_the_fleet_view_toggle_is_not_offered`
and `A_kind_row_run_from_the_applications_mode_switches_to_resources` pin both; dropping the gate,
or the `Mode = ShellMode.Resources` line in the kind row's action, turns each red.

## The demo cluster

Every state above plays out on the demo cluster through production code (demo rules 1–6).
`LoadDemo` pours the dataset into the same store the watches fill, and the rules read it at
`DemoData.Now` (2026-07-30 08:56 UTC): the dataset's timestamps are fixed, so relative times
against the real clock would drift further from the story every day, and the screenshots are
deterministic for the same reason. The Resources mode's ages still read the real clock.

The dataset tells one story per state: `checkout` (Argo, crash-looping after deploy 8f3c1d9
removed `PAYMENT_GATEWAY_URL`, two replicas refused by the namespace quota, the old version
serving alone), `fraud-detector` (no pod schedulable, no logs), `settlement-batch` (sync
failed, Missing), `risk-scoring` (ComparisonError), `payment-service-report-generator`
(stalled rollout, no Argo), `ledger-api` (OutOfSync, auto-sync off), `nightly-reconcile`
(last Job failed), `notification-dispatcher` (rolling out), `quarterly-report` (suspended),
`monitoring-stack` (Helm chart source), `redis-cache` (quiet) and `kube-proxy` (a `kube-*`
DaemonSet).

## Verification

`ApplicationRulesTests` and `ApplicationSupportTests` (Core) pin every rule with a negative
case; `ApplicationsListTests` and `ShellModeTests` (App) pin order, groups, chips, search,
watch-apply keeping row identity, per-scope Reset, loading, RBAC statements, Esc back to the
row, mode persistence, the namespace picker (choices, counts, kube-*, a namespace left empty, several at once)
and the header sort (the three states, groups, a sort kept through a watch event, no value
last). The screenshot harness renders `applications-list*` (`applications-list-sorted` is
payments and monitoring sorted by Restarts, most first) and `applications-page-*` in both themes, and
`ux-applications-keys` drives arrows, Enter, Esc, `/`, Ctrl/Cmd+F, the chips by pointer, a
header by pointer at its far edge, the namespace picker from Ctrl/Cmd+Shift+N, two namespaces
added by their boxes with the picker staying open and then one chosen alone by a click on its
row, and the mode switch by pointer against the rendered window. `applications-namespace-picker` renders the picker open with two chosen. `applications-row-menu` right-clicks a row
outside Argo (selected, no page, no Sync item) and then `checkout` (Sync enabled, Terminate not),
clicks the menu's Sync, and fails unless its result is one line on the list's strip; the capture
is that strip. `ApplicationsRowMenuTests` pins the menu's commands on the demo tab.

Not verified here: a real cluster (Argo CD, SSO, narrow RBAC — the 403 fallback is pinned
against the fixture seam, not an API server), the win-x64 publish, macOS.

## Windows UI Automation and the page host

The page lives in a `ContentControl` named `PageHost`, and that control has no `IsVisible`
binding on purpose. While it was hidden until the first page opened, Windows UI Automation
failed (`Unexpected HRESULT has been returned from a call to a COM component`, `E_FAIL`) on the
first page opened in a session, for as long as that page stayed open, and recovered after Esc and
a second open. It reproduced with a Debug and a NativeAOT build, for every application and not only
the crash-looping one, and only when a UIA client had already enumerated the window before the
page opened, which `scripts/qa-ui.ps1` always has. No managed exception is raised during the
failing call (a first-chance handler logged none) and the peer tree walks cleanly in the headless
harness, so the fault is in how Avalonia's Win32 provider handles a hidden host that gains content
later, not in a peer of ours. An empty `ContentControl` draws and hit-tests nothing, so leaving it
visible costs nothing and the list still hides itself through `IsListVisible`. Do not put the
binding back. `AutomationChecks` in the screenshot harness walks every scenario's peer tree for
exceptions, but cannot see this one, because it needs the real provider.

## Follow-ups

The Argo-style resource tree (layout B); an optional Argo CD API connection for a live-vs-Git
diff; a cross-cluster list with a Cluster column; ControllerRevisions for a StatefulSet's
last deploy and "what changed".

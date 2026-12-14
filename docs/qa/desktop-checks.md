# The desktop check suite

The checks a `kn-qa` agent runs against a live kubeNimbus in the QA VM, in the order they
are cheapest to run. It started as the 0.7.0 pre-release run (PRs #295, #296, #299, #302,
#304, #307) and is kept as the regression suite: **a new release adds the checks for its own
PRs under a new batch and retires none until the behaviour is gone.** 1.0 added batch V for
its bundles (PRs #412, #414 and #415; PR #416's checks are C-17 to C-22, and PR #413 changed
packaging only) and batch R for the verification issues no batch covered yet. 1.1 added batch H
for the startup trace, HTTP/2 and the connect order (PRs #436 and #437). How a run
works, what it costs and why it is built this way: [desktop-qa](../engineering/desktop-qa.md).

## Running it

```powershell
./scripts/qa-preflight.ps1        # ten seconds; fixes nothing, names what is missing
./scripts/qa-seed.ps1             # qa-shop, the qa-* pods, the qa-prod/qa-limited/qa-cut contexts
./scripts/qa-report.ps1 -Clear    # forget the last run's verdicts
```

Then one `kn-qa` per batch, one at a time (one desktop, one pointer), each told only:
the batch ID, the clone's path, and "read `docs/qa/desktop-checks.md` and
`.claude/agents/kn-qa.md`". The agent records every verdict with `scripts/qa-result.ps1`;
at the end `./scripts/qa-report.ps1` writes the report with the counts, the failures and the
UNSURE reasons on top. Nobody re-types a result.

Every batch starts with `./scripts/qa-app.ps1` and ends with `./scripts/qa-app.ps1 -Stop`,
also after a failure. `./scripts/qa-seed.ps1 -Reset` between batches puts back what the last
one changed; a batch says when it needs that.

**The run order.** Batch Q goes first, because it checks `qa-ui.ps1`, which every other batch
relies on. Then C, L1, L2, Y, G1, G2, T, P, K, S and M, with W and A only when the preflight
says the VM has what they need. Then V, H, and R last. R-9 is the last check of the whole run:
it opens a log that may leave UI Automation unable to read the window for minutes, and any
check after it would stall on that.

**A check that relaunches the app** (V-2, V-13, R-5) stops it with `./scripts/qa-app.ps1 -Stop
-KeepProfile`, which keeps the profile and prints its folder, and starts it again on that
folder with `./scripts/qa-app.ps1 -NoBuild -ProfileDir <folder>`. The batch still ends with a
plain `-Stop`, which deletes the kept profile.

## Kinds of check

The tag after each ID says what the agent can honestly decide, so it spends no time on what
it cannot:

- **[text]** the verdict is a quoted `find`/`dump`/`wait` line, clipboard value or kubectl
  line. The agent decides PASS or FAIL.
- **[input]** needs real mouse or keyboard (`click -Modifiers`, `drag`, `wheel`, `keys`),
  then reads the result as text. The agent decides.
- **[look]** a judgement of colour, alignment or a ring: the agent saves a cropped
  screenshot, records UNSURE with its path and moves on. The orchestrating session or the
  owner looks. Do not retry these.
- **[timing]** a state that lasts a fraction of a second; one honest attempt, UNSURE if not
  caught, and a view-model test is the better home for it.
- **[opt]** needs something this VM may not have (a second cluster, 150 % scaling, a second
  monitor); the preflight says whether it has.

## Rules for every batch

- Mutate only `qa-*` namespaces. The demo namespaces (`demo-shop`, `demo-broken`, …) are
  read-only. Never drain or cordon the node, never stop or recreate the sandbox, and never
  scale `metrics-server`: a check that would need any of them is UNSURE "not allowed on the
  shared node".
- Close what you open (terminals, Notepad, a browser, save dialogs) before the next check.
- A PASS quotes a line. A screenshot is evidence for a FAIL or a [look]; never the only
  evidence for a PASS.
- Clipboard checks: `Set-Clipboard 'QA-SENTINEL'` first; "unchanged" means it still reads that.
- `NamespaceButton`'s flyout and the sidebar's kind rows need a real `click`; `select` and
  `invoke` report success and change nothing. Make sure the namespace is `qa-shop`, not
  "All namespaces", before opening a workload's logs.
- Never open `qa-chatty`'s logs except in G-9 with the scrollback at 200. `qa-firehose`, ten
  times as fast, is never seeded: only R-9 creates it, at the end of the run, and deletes it.

## Batch C — dock and keyboard

Setup: Resources, Pods, namespace `qa-shop`. Both themes where noted (`ThemeToggleButton`).

- **C-1 [text][look]** (#293) Open three pods. Tab to a tab in `InspectorTabStrip`, then Right,
  Right, Left: the selected `TabItem` changes with each key (text). The focus ring, a
  semi-transparent blue ring about 2 px outside the tab, is a [look]: crop after each key, in
  both themes.
- **C-2 [text][input]** (#269) Open 10 or more tabs (pods, a ConfigMap, a Secret, a Deployment,
  an exec). The strip stays one row, about 30 DIP high, and the dock content starts under it.
  `wheel -Id InspectorTabStrip -Delta -3` (the plain wheel) and `-Horizontal` both scroll it
  (#313: the 0.7.0 run found only the horizontal wheel did). End on a focused tab selects the last tab.
  A thin line across the selected tab's bottom edge with the pointer away is a [look].
- **C-3 [input]** (#266) Exec on a `shop-api-…` pod (S), click into the terminal, then
  `drag -Id DockSplitter -DY -100` and `-DY 100`. With no click, `echo hi` still reaches the
  shell. The terminal text is not in the UIA tree: prove it with `echo hi > /tmp/m` and
  `kubectl exec … cat /tmp/m`.
- **C-4 [look]** (#293, PR #286) Scale… on `shop-web`: the word "to" sits on the number's
  baseline, also at a width where "to [N]" shares the sentence's first line. Cancel; nothing
  is scaled (`kubectl get deploy shop-web`).
- **C-5 [input]** (PR #263) With three dock tabs, click the front tab's close button: it is
  gone, a neighbour is in front, the dock is not empty.
- **C-6 [input]** (PR #263) Focus the sidebar's Pods row with Tab from ☰ (and, separately, with
  a click). Down then Enter opens the next kind; Home then Enter folds the first section
  (Recent, once kinds were opened), Enter again unfolds it.
- **C-7 [text][look]** (#213, #244) No row in Workloads, Network, Config, Storage, Cluster or
  CRDs draws an icon before its name, nor `EndpointSlices`/`Events` under `events.k8s.io`;
  after selecting four or five kinds the Recent rows do.
- **C-8 [text][look]** (#297) Open a `shop-web-…` pod. Tab to its Overview/Logs/… strip, then
  Right, Right, Left, End, Home: the selected segment changes with each key (text), and the
  focus ring sits on the segment each key reached, never on none (a [look]: crop after each key,
  both themes). Then ⚙ → Preferences, Tab to the General/Appearance/… tabs, Right and Left:
  the same, with the tab's page following.
- **C-9 [look]** (#215, #237) A pod's Overview and a node's Overview (`kubenimbus-sandbox`'s
  node): SCHEDULING, CONDITIONS, TOLERATIONS, PROBES (and the node's four) are headers with no
  border or fill around their rows; each condition's dot sits left of the CONDITIONS header and
  its type starts directly under the header's first letter. Crop the dock (`screenshot -Id DockContent`), both themes.
- **C-10 [look]** (#215) Logs, Exec (S on a `shop-api-…` pod), E on a Deployment and Review… a
  change to its replicas, and a Helm release's Values tab if the cluster has a release: none draws a bordered box inside the
  dock; the apply preview (the editor hidden while it is open) is set off from the pane's toolbar by a single line above it. Crop the dock (`screenshot -Id DockContent`),
  both themes.
- **C-11 [text][input]** (#236) Open a second cluster tab (the demo cluster). `dump` shows a
  `Tab 'Clusters' [TabStrip]` holding one `TabItem` per cluster, named by the cluster, the one in
  front selected. Tab from ☰ reaches the strip as one stop; Right brings the next cluster to the
  front (the cluster switches), Left back. The focus ring on the focused tab is a [look].
- **C-12 [input]** (#236) Delete on the focused demo cluster tab closes it and leaves focus on the
  tab now in front. With three dock tabs open, Tab to the strip and press Delete: the focused tab
  closes, a neighbour is in front and has the focus; Delete again closes that one. No close
  button is a Tab stop.
- **C-13 [text]** (#236) `dump` the sidebar: each section header is a `Group` named by its title
  with the ExpandCollapse pattern, state Expanded for Workloads and Collapsed for Config; UIA
  `collapse` on Workloads folds it on screen and `expand` unfolds it.
- **C-14 [text][look]** (#317) Select Services, ConfigMaps, then Pods from the sidebar. Exactly one
  sidebar row is drawn selected (Workloads/Pods), not its copy in Recent. Fold Workloads: the
  Recent copy of Pods is drawn selected instead; unfold: back to Workloads. Then click Recent's
  ConfigMaps (Config folded): only the Recent row is drawn selected. Crop the sidebar each time.
- **C-15 [text]** (#236) Open the namespace picker: each namespace's box is a `CheckBox` named by
  the namespace, Off or On as drawn; UIA `toggle` on `qa-shop`'s box adds it with the picker kept
  open, and again takes it out. Escape closes the picker.
- **C-16 [text]** (#236) `dump` the Pods list: each `DataItem` row is named "<pod>, qa-shop";
  select two rows (click, Ctrl+click) and both report the item status "Selected", the others none.
  Right-click a Deployment row: the menu item reads `MenuItem 'Logs (all pods)'` (its help text is
  the longer tooltip), and the column chooser's items are named by their column.
- **C-17 [text]** (#236) `invoke -Id AppMenuButton` (☰), then `invoke` its "Rescan kubeconfig" item and,
  with a cluster tab open, "Reconnect": each runs (the kubeconfig status line or the tab's
  connecting state changes) without a real click, and the menu closes. A refusal or no effect
  is a FAIL with the `invoke` output quoted.
- **C-18 [input][look]** (#236) Applications mode on `qa-shop`: Tab from ☰ round to ☰ and
  Shift+Tab back, counting stops; no trap, every stop with a ring, the list one stop on the
  selected row. Enter opens the row's page: Tab reaches Back, the actions, the pods (one stop, on
  the selected pod, both ways) and the linked rows, never a line of evidence; `dump` names each
  linked row "Show <kind> <name> in Resources mode". Escape goes back with the list focused.
- **C-19 [input]** (#236) Ctrl+K, then Tab twice: focus stays in the palette (query box, list);
  Escape on a list row closes the palette and focus is back where it was. Same with Ctrl+P (the
  switcher). Preferences (Ctrl+,): Tab and Shift+Tab cycle inside the panel, Shift+Tab from "Add
  file…" reaches the General tab, and the Shortcut modifier drop-down shows the focus ring [look].
- **C-20 [input]** (#236) The demo cluster's `payment-service-report-generator-8c1a4f2e91-tq6rn`
  pod, Logs tab (its scheduler prints JSON lines): Tab to
  the log list, Up outlines the newest line, Up again the one before; sentinel, Ctrl+C:
  `Get-Clipboard` holds exactly that line (no Notepad needed). Home, Down to a JSON line, Enter
  opens its fields and Enter closes them (the line's `-Match "JSON line's fields"` toggle reads
  `toggle=On`, then `Off`). On a following pane, Up stops the follow (the view stays put as
  lines arrive).
- **C-21 [input]** (#236, Mac only, skip on Windows) A focused dock tab or cluster tab closes with ⌫.
- **C-22 [look]** (#236) Narrator, for the owner. The agent cannot hear speech and SendKeys
  cannot press the Windows key, so it records UNSURE "needs a person listening" without
  starting Narrator. With Narrator on (Ctrl+Win+Enter), walk the shell with Tab: the
  cluster tabs read as tabs with the front one selected, a sidebar section header says expanded or
  collapsed, a Pods row reads its name and namespace and "Selected" on a selected row, a dock tab
  reads its title, the ☰ menu items read their labels, a Helm release row and an Argo CD
  Application row read their name and namespace. Note anything read as a type name, "button" alone,
  or nothing. NVDA if installed, the same walk.

## Batch L1 — selection and bulk delete

Setup: `qa-seed.ps1 -Reset`; Pods, `qa-shop` only; `qa-del` in `RowFilterBox`. Shift/Ctrl
clicks are `click -Modifiers shift|ctrl`. Rows have no selected flag in the tree; the
"N selected" text left of the search box is the evidence.

- **L-1 [input]** (PR #299) Click `qa-del-a`, Shift+click `qa-del-c`: "3 selected".
- **L-2 [input]** Ctrl+click `qa-del-b`: "2 selected"; again: "3 selected".
- **L-3 [input]** Delete: one strip "Delete 3 Pods in qa-shop on kubenimbus-sandbox", the three
  lines, red Delete and Cancel; `kubectl` still shows all three.
- **L-4 [input]** (#156) Cancel; right-click `qa-del-b` with three selected: still "3 selected",
  menu Delete arms the same three-pod strip. Click only `qa-del-a`, right-click `qa-del-c`: the
  menu acts on `qa-del-c` ("Delete Pod qa-del-c in qa-shop on …").
- **L-5 [input]** Select all three, Delete, confirm: each line "Deleted", "Deleted 3 Pods.",
  Close dismisses, rows go (pods take about 30 s to leave Terminating), `kubectl get pod
  qa-del-a` NotFound.
- **L-6 [input]** (PR #286) `qa-seed.ps1 -Reset`. Preferences → Changes → "Confirm before
  deleting" off. Context `qa-prod`: production border; two rows, Delete still asks, sentence
  ends "(production)". Deployments `shop-web`, Scale…: "Scale Deployment shop-web in qa-shop on
  qa-prod (production) from 3 replicas (3 running) to" with the box right after; 30 shows
  "… is 10× the current …" and Scale stays enabled; 0 shows the warn InfoBar. Cancel; turn
  the preference back on.
- **L-7 [input]** Context `qa-limited`: select the three, Delete, confirm: a and b "Deleted"; c
  `pods "qa-del-c" is forbidden: User "system:serviceaccount:qa-shop:qa-limited" cannot
  delete resource "pods"…`; "Deleted 2 of 3 Pods. 1 refused — each one's reason is in the list
  below."; `qa-del-c` still exists. Then `qa-seed.ps1 -Reset`.
- **L-8 [input]** (#156) Double-click a `shop-web-…` pod: tab `Pod/shop-web-…`; a Deployment:
  `Deployment/shop-web`; a ConfigMap: its YAML editor tab.
- **L-9 [input]** (#156) NamespaceButton → `qa-shop` row: flyout closes, button reads
  `qa-shop`. Its check box on `demo-shop` (tooltip "Add this namespace to the list, or take it
  out", not in the UIA tree: `click -Id NamespaceList -OffsetX … -OffsetY …`): flyout stays,
  button reads both names. "All namespaces" reads "All namespaces".
- **L-15 [input]** (#305) Select `qa-del-a` to `qa-del-c` ("3 selected"), right-click inside the
  selection: Logs, Previous logs, Exec, Port-forward and Edit YAML are present and disabled,
  Delete… is enabled. Hover Edit YAML: tooltip "Acts on one object, and 3 rows are selected.
  Select one row to use it; Delete acts on all of them." (`help=`). Press E and L with the three
  selected: no tab opens. Click one row: the items are enabled again.
- **L-16 [input]** (#305) `qa-seed.ps1 -Reset`. Preferences → Changes → "Confirm before deleting"
  off, context `kubenimbus-sandbox` (not production). Select `qa-del-a` alone, Delete: it is
  deleted on the press, no strip question. `qa-seed.ps1 -Reset`; select `qa-del-a` and `qa-del-b`,
  Delete: the strip asks ("Delete 2 Pods in qa-shop on …", red Delete and Cancel) and `kubectl`
  still shows both. Cancel; turn the preference back on.
- **L-17 [look]** (#305) In L-7's run at 1280 px wide, the refused line's sentence wraps under
  itself and is not cut with "…" before "cannot delete resource". Crop the strip.
- **L-20 [input]** (#367) Ctrl+P, `dump -Within SwitcherList`; then type `qa-` in
  `SwitcherQueryBox` and dump again; then clear it and dump a third time. Each time every
  ListItem's name names the context drawn in that row (crop one dump's list to compare). A real
  `click` at the bounds reported for `qa-limited` after the filter opens (or selects) the
  `qa-limited` tab, not another. **0.7.x before #367:** the names stayed those of the rows first
  drawn in each recycled container, and the click at "qa-limited" opened `qa-cut`.

## Batch L2 — columns and the Service row

Setup: Pods in `qa-shop`.

- **L-10 [input]** (PR #299) Right-click the Restarts header: a column menu, not the row menu,
  Name ticked and disabled, "Reset columns" last.
- **L-11 [input]** Untick Restarts: gone; Deployments then Pods: still gone; the profile's
  `workspace.json` has `HiddenColumns` with `restarts`. "Still hidden after a restart" is
  UNSURE: `qa-app.ps1` starts every run on a fresh profile.
- **L-12 [input]** Sort by Status, `drag` a column edge, then Reset columns: Restarts is back,
  the width is the default, the sort arrow stays.
- **L-18 [input]** (#301) Click the Age header (arrow on Age), then untick Age in the column
  menu: Age goes and no header shows an arrow; the rows are back in arrival order. Untick
  Restarts with the list sorted by Status: the Status arrow stays.
- **L-13 [text]** Ctrl+K "reset the list": "Reset the list's columns" appears only while a
  column is hidden or dragged.
- **L-19 [input][look]** (#301) With focus on the Pods list, Ctrl+K, type "columns", Enter on
  "Choose the list's columns…": the column menu opens under the header row with Namespace
  highlighted (Name is greyed). Down highlights Ready; Enter: Ready is gone, the menu closed, and
  the list has focus (its focus ring shows; Down moves the current row). Ctrl+K again, Enter on
  the same row, then close the menu with its own key: focus is on the list again. Reset columns.
  On the Argo CD dashboard and in the Applications mode, Ctrl+K "columns" offers no such row.
- **L-14 [input]** (#280) Services, `shop-web`, F: tab `Forward: svc/shop-web:80`; the row menu's
  Port-forward does the same. Do not press Start. An ExternalName Service does not exist in
  the sandbox: UNSURE.

## Batch Y — YAML editor, New YAML, apply preview

Setup: Resources, `qa-shop`. The editor's text is not in the UIA tree: type or paste with the
real keyboard and the clipboard (click in, Ctrl+A, Ctrl+V), read it back through the clipboard.

- **Y-1 [text]** (PR #299) ☰ → "New resource from YAML…": tab "New YAML", empty, InfoBar "Paste or
  type one manifest, then Review… applies it to kubenimbus-sandbox. A namespaced object without
  metadata.namespace goes to qa-shop."
- **Y-2 [text]** E on a pod, then New YAML twice: the pod and "New YAML 2", "New YAML 3" are
  separate tabs and none is replaced (plus any earlier tab).
- **Y-3 [text]** A ConfigMap `qa-l-test` with no namespace, Review…: "This object is not on the
  server. Applying would create it:"; Apply: `kubectl -n qa-shop get cm qa-l-test`, tab
  `ConfigMap/qa-l-test`, InfoBar gone, Reload and Delete enabled. `kubectl delete` it.
- **Y-4 [text]** (#177) A minimal Deployment `qa-defaults` (one busybox container, `sleep 3600`,
  no strategy), Review…: scroll the preview and quote two server-defaulted lines
  (`revisionHistoryLimit: 10`, `strategy:` / `type: RollingUpdate`, `terminationMessagePath`,
  `imagePullPolicy`) from the tree, not a picture. Cancel.
- **Y-5 [text]** Two documents separated by `---`: "Nothing was applied: this text holds more than
  one document (---)…"; nothing created.
- **Y-6 [text]** `apiVersion: example.com/v1`, `kind: Nope`: "Nothing was applied: this cluster serves
  no Nope in API group example.com…".
- **Y-7 [text]** "Explore demo cluster", ☰: "New resource from YAML…" disabled; Ctrl+K "yaml" lists no
  such row (the query "new yaml" matches nothing even on a real cluster; use "yaml").
- **Y-8 [input][look]** (#173) On `shop-api`: E, change one env value and add one with a ~200
  character value (not `replicas`: the objects were made with `kubectl apply`, and a replicas
  edit ends in a field-manager conflict, which is Y-12), Review…. The mode strip's
  `Diff`, `Split`, `Fields` follow real clicks; hover a trimmed line in Split for its
  full-line tooltip (`help=` has the whole line); maximize the dock ("Maximize inspector",
  Esc restores) and repeat. At the default dock height say whether the diff is usable (0.7.0:
  about two lines, overlapping the footer; since #316 the diff takes the editor's place and
  shows about six lines, the footnote under them). Nothing applied: `kubectl get deploy shop-api`.
- **Y-9 [text]** (#300) New YAML, a ConfigMap `qa-y-rekey` with no namespace, Review…, Apply
  changes: tab `ConfigMap/qa-y-rekey`. ConfigMaps, `qa-shop`, select `qa-y-rekey`, press E: the
  same tab comes to the front and no second `ConfigMap/qa-y-rekey` tab opens. `kubectl delete` it.
- **Y-10 [text]** (#300) E on ConfigMap `shop-config` (or any `qa-shop` ConfigMap), paste a
  second document under the text (`---` then another ConfigMap), Review…: "Nothing was applied:
  this text holds more than one document (---)…"; `kubectl get cm` shows no second object and
  the first unchanged. Reload to discard.
- **Y-11 [look]** (#316) Y-8's Review at the default dock height: the editor gives way to the
  diff, about six lines show, the footnote sits under them, nothing overlaps. Cancel brings the
  editor back with the edit still in it. Crop the dock (`screenshot -Id DockContent`).
- **Y-12 [text][look]** (#316) On `shop-api`: E, change `spec.replicas`, Review…: the panel's
  headline starts "Apply conflict. A force apply would take these fields and make", the
  conflict sentence names `.spec.replicas` and its manager under it, the diff shows the replicas
  line, and the confirm reads "Force apply". No separate conflict card below. Cancel: the
  conflict card comes back with its own Force apply. Nothing applied: `kubectl get deploy
  shop-api` replicas unchanged. Reload to discard.

## Batch G1 — log panes

Setup: Pods in `qa-shop`; the log bar's ⋯ is `LogMenuButton` (`MenuCopy`, "Clear the pane",
"Save to a file…"), the search `LogSearchBox`. **At 960 DIP the bar keeps Copy visible and
`MenuCopy` is not in the menu**; to get it there make the pane narrower with `drag -Id
SidebarSplitter -DX 300` (and back).

- **G-1 [input]** (#288) A `shop-api-…` pod's logs, narrow pane. Sentinel; ⋯ → "Copy the visible
  lines": the menu closes and the clipboard holds timestamped lines, the same format as the
  bar's Copy at a wide window.
- **G-2 [input]** ⋯ → "Clear the pane": the pane empties and the menu closes. ⋯ → "Save to a
  file…": a save dialog opens; cancel it.
- **G-3 [input]** `shop-web` row menu "Logs (all pods)" (its UIA name is the help text "Tail every
  pod this workload owns in one pane…"). ⋯ → Clear: "Cleared N lines — still following N pods; …"; once new lines arrive, the bar above
  them reads "Cleared N lines; the lines shown arrived since." (#319).
  Save: the dialog "Save aggregated logs", file name `shop-web-all-pods`; cancel.
- **G-4 [text]** (#290) The Range combo's tooltip: "How far back the log is read: a number of
  lines, a time window, or everything the node kept", no mention of the demo. On the demo
  cluster the combo is disabled with "Log range (unavailable for canned demo streams)".
- **G-5 [input]** (#291) Place the window (`move -X … -Y …`) and the dock (`drag -Id DockSplitter
  -DY 70`) so the open ⋯ menu hangs past the window's bottom edge; `click -Match "Clear the
  pane" -Type Button` prints `clicked (real mouse)`, not a refusal. (0.7.0 failed: the check
  looked for a popup window that UI Automation does not expose.)
- **G-6 [input]** (#170) `Logs/shop-web`: a chip off gives "2 of 3 pods · …" and that pod's lines
  leave; after 20 s on, its lines from the hidden interval are back (clipboard timestamps).
  "Follow every pod" off: three "ended" chips and the line count stops; on: it grows again;
  one click is one toggle. WARN in the search plus the funnel leaves only WARN lines; the bar's
  Copy puts pod-prefixed lines on the clipboard.
- **G-7 [text]** (#226) `shop-api-…`: each Range item loads lines that keep arriving with Follow on
  (compare two reads of `LogItems`' height 5 s apart). Follow off with "Last 5 minutes" and
  with "Last 200 lines": "Selected range loaded — this is a snapshot." in the bar above the
  lines (#319; 0.7.0 showed it only as the empty-pane placeholder). `qa-quiet` "Last 5 minutes": Follow on "No lines
  received yet in the last 5 minutes — following new output.", off "No lines in the last 5
  minutes."
- **G-8 [text]** (#226, #319) `qa-restarter`, Previous (P): "Previous logs loaded — this is a snapshot,
  not a live stream." in the bar above the lines, which show `started …` and `ERROR exiting`; Range "Last 200 lines" and "Last 5
  minutes" reload them.
- **G-9 [text]** (#226) Preferences → Logs and metrics → Log scrollback 200, **then** open
  `qa-chatty` (about 20 lines a second): "Older lines were trimmed at the 200-line scrollback
  limit." within about ten seconds. Close the tab; scrollback back to 4000. A workload pane
  with a failed or pending pod that also trims has no fixture: UNSURE.
- **G-25 [text]** (#377) `qa-chatty`'s logs (lines `INFO chatty line N`; the timestamp is not part
  of what a pattern sees), filter mode (funnel), `.*` on, type `^INFO chatty line \d+` the moment
  the pane opens. PASS needs a **non-zero** match count at once, and every visible line matching
  the pattern; clear the box and type the same pattern again a few seconds later: the count is
  at least the first one (lines keep arriving). A 0 count either time is a FAIL, not "the counts
  agree". Before #377 a slow first match counted as no match and hid matching lines silently.
- **G-21 [text][timing]** (#368) `Logs (all pods)` on `shop-web`, Follow on, and leave it for three
  minutes with nothing clicked; in a terminal beside it run `kubectl -n qa-shop logs -f
  deploy/shop-web -c access-log-tailer --timestamps` for the same three minutes. Record the time each
  chip that reads "The connection closed, not the container" changed, and whether kubectl's stream
  ended on its own (and when). PASS when no chip ends; when chips end, kubectl's stream ending too
  says the VM's path to the sandbox closes long connections, and kubectl still running says the app
  does: quote both either way. The host sandbox kept five follows open for 180 s (#368).

## Batch G2 — logs against the live API server

Setup: `qa-seed.ps1 -Reset`; `./scripts/qa-netcut.ps1 start` for G-11. This batch changes
`qa-shop` with `kubectl` (`rollout restart`, `create deployment`, `delete pod`, `patch`), which
the session's permission check refused on 2026-10-13: the VM session needs the allow rules in
`docs/engineering/desktop-qa.md` ("Batch G2's kubectl"), or a person runs those commands when
the agent asks.

- **G-10 [text]** (#168) `Logs/shop-web` open, then `kubectl -n qa-shop rollout restart
  deploy/shop-web`: new chips appear ("connecting", then none), old chips read "deleted"
  (tooltip ends "Pod deleted; its lines are kept.") once they leave the API, and the buffer
  keeps their lines (the summary's "N lines buffered from M pods"). The search matches line
  text, not pod names.
- **G-11 [input]** (#168) Switch to context `qa-cut`, open `Logs/shop-web`, then
  `./scripts/qa-netcut.ps1 cut`, wait 20 s, `restore`. The shown lines stay (count before and
  after); cut chips read "failed" with the transport's own sentence ("Unable to read data from
  the transport connection…") and the pane's banner says "Watch connection lost … retrying". The
  "The connection closed, not the container — … Follow resumes the stream." sentence is only for
  a stream that ends cleanly while the pod can still be read, which a cut connection never allows
  (the 1.0 run read the old wording as a FAIL; `LogFollowRetry` and UI rule 20 make "failed" the
  intended text). After the restore a deleted `shop-web` pod produces a new chip, and Follow off
  then on re-opens the failed chips.
- **G-12 [text]** (#169) If the node has fewer than 50 pods: `kubectl -n qa-shop create deployment
  qa-many --image=busybox:1.36 --replicas=55 -- sh -c 'while true; do echo tick; sleep 5;
  done'`, "Logs (all pods)": "Streaming the first 50 pods. More match app=qa-many — narrow the
  selection or use a single pod's log pane for the rest." and 50 chips. Delete it at once.
- **G-13 [text]** (#184) `qa-gated`, a pod with `schedulingGates: [{name: kubenimbus.io/qa-hold}]`
  that logs a line every 2 s: its logs say "app has not started — the pod is not scheduled onto
  a node yet (SchedulingGated), so there is no log to read."; remove the gate
  (`kubectl -n qa-shop patch pod qa-gated --type=json -p '[{"op":"remove","path":"/spec/schedulingGates"}]'`) and,
  with no click, "INFO gated pod line …" appears within about 30 s; a `container "app" in pod
  "qa-gated" is not available` or `is waiting to start` sentence may show in between, as a wait
  (not in warning colour). Repeat with `Logs (all pods)` on a Deployment whose pod is gated: the chip
  reads "not started", then streams. **0.7.0 failed:** the pane stayed on `container "app" in pod
  "qa-gated" is not available (400 Bad Request)` (#184; fixed by #309's retry, and the rule is a
  live test, `GatedPodLogsLiveTests`; what stays here is the panes' own wiring). Delete the pod.
- **G-14 [input]** (#222) Ctrl+Shift+L: the palette opens prefilled `logs `; "shop-web" and the pod
  row streams (a line under 10 s old), "Logs: Deployment/shop-web" opens the multi-pod pane. The
  chord in a YAML editor opens it. In an exec terminal it does **not** (owner decision on #222:
  the terminal keeps the chord; 0.7.0 observed it firing there): see T-9. Ctrl+Tab out, then it opens.
- **G-15 [text]** (#225) "Logs" and "Logs, maximized" from workload detail's Pods tab, "Logs" from
  node detail's Pods tab (read only, no Shell item) and from an Event about a `qa-shop` pod each
  open that pod's streaming logs.
- **G-16 [input]** (#225) The "pod gone" notice ("Pod qa-shop/<name> no longer exists — it was
  deleted or replaced since this was listed.") needs a row that outlives its pod, which a
  real click cannot catch: UNSURE unless a fixture holds the row. On `qa-limited` a pod's logs
  show `pods "…" is forbidden: User "system:serviceaccount:qa-shop:qa-limited" cannot get resource
  "pods/log" … (403 Forbidden)`.
- **G-17 [text]** (#331) `qa-gated` again (gated, logs a line every 2 s). Open its logs, turn
  Follow off, pick the range "Last 5 minutes": the pane shows the not-started sentence as a wait.
  Remove the gate: within about 30 s the pane shows the pod's lines and "Selected range loaded —
  this is a snapshot.", and Follow stays **off** (no new line arrives in the next 10 s). Before
  #331 it began following. Delete the pod.
- **G-18 [text]** (#331) `Logs (all pods)` on `shop-web`, Follow off. `kubectl -n qa-shop rollout restart
  deploy/shop-web`: each new pod's chip reads "loaded" (a snapshot), never no word
  at all (how a streaming chip looks), and the status line keeps "Log streaming is stopped. Press Follow to start it."
  Press Follow: every chip streams.
- **G-19 [text]** (#332) `Logs (all pods)` on `shop-web`, Follow on, then `kubectl -n qa-shop rollout restart
  deploy/shop-web` three times, waiting for each to finish: every old pod's chip ends
  "deleted" with "Pod deleted; its lines are kept." on hover, never "failed" with "the server could not
  find the requested resource". One attempt per restart; the 404 is a race the VM may not hit,
  so a run that never shows "failed" is a PASS.
- **G-20 [text]** (#341) Open a `shop-web` pod's logs in pod detail, Follow on, then
  `kubectl -n qa-shop delete pod <that pod>`: the pane ends with "Pod deleted; its lines are kept." (the 404 race)
  or "Stream ended — the pod is gone." (the stream ended cleanly first) in an ordinary notice (not in warning colour), and the lines it had stay. Never "the server could
  not find the requested resource" as a problem. The 404 is a race the VM may not hit (the stream
  may end cleanly first, with the container's exit); one attempt, and a run that never shows the
  404 as a problem is a PASS.

## Batch T — terminal, exec and copy

Setup: exec = S on a `shop-api-…` row (busybox `sh`). The terminal's text is not in the UIA
tree, and `qa-ui.ps1` has no terminal element: aim at the dock pane with `-OffsetX/-OffsetY`,
and read what ran through the clipboard or a marker file (`echo hi > /tmp/m`,
`kubectl exec … cat /tmp/m`).

- **T-1 [input]** (#265) Sentinel; right-click the terminal → "Select all", `keys ^+c`: the
  clipboard holds the screen text with no trailing blanks.
- **T-2 [input]** (#265) `ls /`; `drag` across two output lines, `keys ^+c`: the clipboard holds exactly
  those two lines.
- **T-3 [input]** (PR #295) `echo hi` prints `hi`; `sleep 100` then Ctrl+C returns the prompt in under
  2 s. Alt+B / Alt+F (#315): run `cat -v`, press Alt+B, Alt+F, Alt+Shift+B, then Enter: the line
  echoed back reads `^[b^[f^[B` (0.7.0 saw `^[B^[F`, uppercase). Ctrl+C. Busybox `ash` has no
  word motion, so the cursor half needs a readline shell: where a pod runs `bash`, type `echo one
  two`, Alt+B moves the cursor to the start of `two` and Alt+F back to the end, with nothing
  inserted; UNSURE when no such pod is allowed.
- **T-4 [text][look]** (#278, #290) Preferences → General → Terminal = `wt`; ☰ → "Open a terminal on
  this cluster": PowerShell opens, notice "Your preferred terminal was not used — Preferred
  terminal (wt): Windows Terminal opens its tabs from a process of its own …"; its severity colour
  is a [look]. Close the window.
- **T-5 [text]** (PR #295) Clear the field: the notice does not say "preferred". Close it.
- **T-6 [text]** (#289) A `context-*.kubeconfig` exists under `<profile>\terminal\`; nothing new in
  `%APPDATA%\kubeNimbus\terminal` (the folder does not exist).
- **T-7 [input]** (#189) `Set-Clipboard "echo one`necho two"`, Ctrl+Shift+V: the card "Paste 2 lines? This shell
  has not turned on bracketed paste, so each line runs as soon as it arrives." with `Paste` focused
  and `Cancel`; nothing ran (marker files). Esc closes it. A one-line paste has no card.
- **T-9 [input]** (#222) In the exec terminal type `echo abc` (no Enter), then Ctrl+Shift+L: no
  palette opens and the screen clears to the prompt with `echo abc` still typed (`^L`). Ctrl+K: no
  palette opens. Ctrl+P: the cluster switcher does not open. Then Ctrl+Tab out of the terminal and
  Ctrl+Shift+L: the palette opens prefilled `logs `. Close it.
- **T-8 [opt]** (PR #286) The cordon one-click strip: not allowed on the shared node. UNSURE.
- **T-13 [input]** (#337) In the exec terminal run `cat -v`, then press F1, F5 and F12, then Enter:
  no cheat sheet opens and the line echoed back reads `^[OP^[[15~^[[24~`. Ctrl+C. Then Ctrl+Tab out
  of the terminal and press F1: the cheat sheet opens. Close it with its ✕.
- **T-14 [input]** (#369, a Debug build, which `qa-app.ps1` starts) In the exec terminal run
  `cat -v`, press F12 twice, then Enter: the line echoed back reads `^[[24~^[[24~`, which shows the
  Enter reached the shell, and no "Developer Tools Not Installed" dialog sits over the app (a
  `screenshot -WholeWindow`; on 2026-10-13 F12 opened it and it swallowed the Enter). Ctrl+C.
  Developer tools now open on Pause, which SendKeys cannot press: not checked here.
- **T-11 [input]** (#198) Right-click a `shop-api-…` row: "Exec in my terminal" sits under Exec,
  no ellipsis. Click it: a PowerShell window opens in the container (`hostname` prints the pod
  name), and the notice above the list says the terminal opened. Close the window. With
  `qa-del-a` to `qa-del-c` selected, the item is disabled and its tooltip is L-15's sentence.
- **T-12 [input]** (#198) Nodes, right-click the sandbox node: "Node shell in my terminal" is
  present (it is absent on a pod row). Read its tooltip only; do not click it (it starts a
  privileged debug pod on the shared node).

## Batch P — panes

- **P-1 [text]** (#268, #172) `demo-broken/never-ready-…` Overview Conditions rows show an age; its
  tooltip is "Last transition YYYY-MM-DD HH:MM:SS UTC-07:00" (local time with its offset, #320;
  the VM's own offset, "UTC" when it is zero). A row's Age tooltip ("Created …") and an event's
  "Last seen …" carry the offset too, and so do an application page's exit line ("… at
  HH:MM:SS UTC-07:00"), its timeline's "now" tick and a timeline mark's tooltip. Same on the node's
  Overview and "Since" in `shop-web`'s Conditions tab.
- **P-2 [text]** (#171, #320) A `shop-web-…` pod, dock not maximized, Usage tab: the pod's CPU and
  memory totals side by side, and BY CONTAINER's first container on screen with no scroll. `web`
  "request 10m · limit 200m · N% of limit" with N a figure such as `0.4%` (not `<1%`; `<0.1%`
  only under 0.05 %), memory "request 24 MiB · limit 128 MiB · N% of limit", `access-log-tailer`
  "request 5m · no limit"; within rounding of `kubectl top pod -n qa-shop --containers`.
- **P-3 [text]** (#166) Backups are cluster-scoped. `kubectl apply` a `Backup` `qa-last-run` with
  `status.lastRunTime` now (UTC `yyyy-MM-ddTHH:mm:ssZ`; the CRD has no status subresource):
  "Last run" reads `4s`, later `29s`, `1m` with no refresh, in step with Age. Delete it.
- **P-4 [input]** (#167, #320) `Widgets` in `demo-shop`, then `Backups`, window 960 DIP: no CRD
  header overlaps another, and a header cut short ends in an ellipsis with its whole name on a
  tooltip (Age may sit off to the right). Press a header a few pixels left of its resize grip and
  drag 30 px: the column resizes or nothing happens, the sort does not change. At 1280
  `drag` a CRD header edge: it resizes **and holds after switching kind and back**
  (0.7.0 failed with an injected drag; re-test with the real `drag`). Three header clicks
  cycle ascending, descending, none; dragging a header onto another moves nothing. The
  overflow-at-1280 half has no sandbox CRD wide enough: UNSURE.
- **P-5 [text]** (#176, #320) Double-click the node: tabs Overview, Pods, Events, Usage; the
  Overview's pods row reads "Active pods N / 110" and, when finished pods sit on the node, the
  header "M pods on this node, N active" (the plain count otherwise), with the same N; the Pods tab
  follows a `kubectl scale` with no refresh; "Re-read the events about this node" works.
  Right-click → "Drain…" (UIA name is its tooltip) arms the strip; **never press Drain**; tick and
  untick "Evict unmanaged pods" and "Delete emptyDir data" and quote the plan line each time
  ("N pods will be evicted …"). The numbers depend on what runs on the node that minute (0.7.0
  read 18, 24, 26, 20, 18; 2026-10-13 read 19, 25, 27, 21, 19), so do not compare them with
  a run's: the check is that ticking an option never lowers the count, unticking it brings back the
  count before, and both off reads the same as at the start. Stopping a running drain: UNSURE.
- **P-6 [text][input]** (#183) The `shop-web` Service pane: `kubectl scale deploy/shop-web
  --replicas=2` is followed with no refresh (the HPA, pinned at 3, puts it back within seconds).
  Dropped watch: on `qa-cut`, `qa-netcut.ps1 cut` for 20 s: an error InfoBar "Could not read the
  pods: Watch connection lost (…); retrying in …", and after `restore` the verdict again with no
  click. Ingress `qa-shop/shop`: Copy puts `http://shop.sandbox.local/` on the clipboard, footer
  "Copied …"; Open starts a browser (an Edge already running in the background hides the launcher
  process: take the new window's title). Close it.
- **P-7 [text]** (#224) `demo-broken/unschedulable`'s FailedScheduling "Last seen" tooltip: "Last
  seen … · first seen … (N times)", matching `kubectl get events -n demo-broken -o wide` within a
  minute; an image-pull event renders and double-click opens its object. The fleet half needs a
  second cluster: [opt].
- **P-8 [input]** (#191) `qa-tick` row → Suspend fires on one click: "qa-tick is suspended." (the
  tooltip says Jobs already running carry on) and `kubectl … -o jsonpath='{.spec.suspend}'` is `true`. Resume
  asks ("Resume CronJob qa-tick in qa-shop on …"), confirm: "qa-tick is scheduled again.". On
  `qa-limited` Suspend fails with `cronjobs.batch "qa-tick" is forbidden: … cannot patch resource
  "cronjobs" … (403 Forbidden)` and `.spec.suspend` is unchanged. The strip's Close has the
  caption Close's name: aim by bounds.
- **P-9 [input]** (#362) Window 1280 DIP, `Widgets` in `demo-shop`: `drag` the right edge of the
  `SKU` header 40 px right and read its width; switch to Pods, then back to `Widgets`: `SKU` has the
  dragged width (within 1 px), not the one before the drag. Reset columns (header right-click) puts
  it back. Not across a restart: `qa-app.ps1 -Stop` deletes the profile and its `workspace.json`.
- **P-10 [text]** (#363) On `qa-cut`, open the `shop-web` Service pane, `qa-netcut.ps1 cut`, wait for
  "Could not read the pods: Watch connection lost (…); retrying in …". While it is cut the pane
  keeps its backends and the selected one (`dump` them before the cut and during it), with no
  "Reading the pods…" between retries; do the same on the Pods list (`qa-cut`, `qa-shop`), whose
  rows and selected row stay. Then `restore` and touch nothing. Within the retry's own seconds plus about five more (at most 35 s after `restore`), the
  InfoBar is gone and the verdict is back. Repeat with the cut held until the line reads "retrying
  in 16s" or more before `restore`. FAIL is the line still on screen a minute after `restore`.

## Batch K — Argo CD on the demo cluster

Setup: "Explore demo cluster". Nothing is mutated.

- **K-1 [text]** (PR #302) Argo → Argo CD, right-click `notification-dispatcher`: the Terminate item
  (UIA name "Stop the sync Argo is running, where it is") is enabled; on `checkout` it is disabled.
- **K-2 [text]** The strip "Stop syncing Application notification-dispatcher in argocd on Demo cluster",
  "Argo terminates the sync where it is and records it as Failed. What it already applied stays
  applied…"; "Stop syncing" disabled, the demo notice shown; Cancel closes it.
- **K-3 [input]** (#191) Applications mode, `notification-dispatcher`: a real click on `PART_SecondaryButton`
  ("More sync options: sync with prune, terminate a running sync") shows both items, Terminate
  enabled; on `checkout` it is disabled.
- **K-4 [text]** Ctrl+K "terminate" with `notification-dispatcher` selected: "Argo CD: terminate sync…,
  argocd/notification-dispatcher · stop the running sync where it is"; none with `checkout` selected
  (check the selection first: a click on a row's text does not always select it).
- **K-5 [text]** ApplicationSets, `payments-services`: tabs Overview / Applications / Conditions; "5
  generated · 3 out of sync · 2 degraded or missing"; `fraud-detector` first, `checkout` last; each
  chevron opens that Application's pane; three green condition dots [look].
- **K-6 [text]** AppProjects, `payments`: seven section headings in this order, SOURCE
  REPOSITORIES, APPLICATION NAMESPACES, DESTINATIONS, CLUSTER-SCOPED KINDS, NAMESPACED KINDS, SYNC
  WINDOWS, ROLES (the groups' borders are not in the UIA tree, so count headings, not boxes);
  "Every namespaced kind except the deny list below."; "Matches applications *. Manual syncs are
  still allowed."
- **K-7 [input]** Applications, click `checkout` (one click opens a row): its page opens (Text
  `checkout`, and "Demo cluster / payments · Argo CD · …" under it), not the YAML. The list has no
  context menu, by design (item 8 of `docs/engineering/applications-mode.md`): a right-click
  opening nothing is a PASS for that half. The page's "Edit YAML…" button opens the YAML editor
  on the app's workload, after a strip saying Argo CD would revert a manual edit when the app
  self-heals.
- **K-8 [text]** (#364) Resources → Argo → Argo CD, select `notification-dispatcher` (a sync is
  running). Applications mode, open `checkout`'s page: Ctrl+K "Argo CD:" lists "Argo CD: sync",
  "Argo CD: sync with prune…" and "Argo CD: refresh from Git", each with `argocd/checkout`, and no
  "terminate sync…". Back to the list, select the `notification-dispatcher` row: the items name
  `argocd/notification-dispatcher` and "Argo CD: terminate sync…" is listed. Select an application
  whose source column reads "…, no Argo": Ctrl+K "Argo CD:" lists none. Then run items, all in the
  Applications mode: with `checkout`'s page open, Ctrl+K → "Argo CD: sync with prune…" shows the
  confirm on that page ("Sync and prune", demo notice) and Cancel closes it; Ctrl+K → "Argo CD:
  sync" shows its result line on the page, naming `checkout` and the demo cluster. Back to the
  list, select `notification-dispatcher`, Ctrl+K → "Argo CD: terminate sync…": its page opens with
  the "Stop syncing" confirm on it; Cancel. **0.7.x before #364:** every item named the Resources
  mode's `notification-dispatcher`, and a run item armed the hidden Resources view's strip, so
  nothing appeared.
- **K-9 [text]** (#373) Resources → Pods, select any pod. Applications mode, list showing, no page
  open: Ctrl+K "delete", then "logs", "exec", "port", "yaml": no item names that pod's
  `<namespace>/<name>`, and no "Delete resource", "Exec into a container", "Port-forward" or "Edit YAML" item is
  listed. Open `checkout`'s page: Ctrl+K "yaml" lists "Edit YAML" with subtitle "checkout · its
  workload" exactly (no " · E" key suffix: the page has no such key), and "restart" lists
  "Rollout restart" with exactly "checkout · roll its pods" (no " · R"); running the
  restart shows its confirm on the page (Cancel), and Ctrl+K "delete" still lists no Delete item.
  **0.7.x before #373:** the items named and acted on the hidden Resources-mode pod.
- **K-10 [text]** (#380) Resources → Pods: right-click a column header and hide Restarts, then
  Ctrl+K "unhealthy" lists "Show only unhealthy rows" and Ctrl+K "columns" lists "Reset the list's
  columns". Applications mode, list showing: Ctrl+K "unhealthy" and Ctrl+K "reset" list neither
  item. Back to Resources, run Ctrl+K "Show only unhealthy rows", then Applications again: Ctrl+K
  "healthy" lists no "Show every row, healthy ones too". Back to Resources: the Pods list is still
  unhealthy-only and Restarts still hidden; Ctrl+K "Reset the list's columns" brings Restarts back
  and Ctrl+K "Show every row, healthy ones too" turns unhealthy-only off. **0.7.x before #380:** both items were offered in the
  Applications mode and changed the hidden Resources list.

## Batch S — preferences

- **S-1 [input]** (#159) Write a one-context copy of the kubeconfig (`qa-prod` renamed
  `qa-extra-prod`) to `$env:TEMP\kubenimbus-qa\extra.yaml`; Preferences → General → "Add file…", then
  `set-text -Dialog -Id 1148 -Text <that path>` and `invoke -Dialog -Id 1` (#314; if `-Dialog` finds
  no dialog, say so in the verdict and fall back to clicking the name field and `SendWait`): Ctrl+P lists `qa-extra-prod` at once; Remove takes it out, the file stays.
- **S-2 [text]** (#159) Appearance → Theme → Dark recolours at once with no OK button; `settings.json`
  has `"Theme": "dark"`; back to System.
- **S-3 [opt]** (#159) Migration from a pre-migration `workspace.json` needs a prepared profile;
  `qa-app.ps1` always starts on a fresh one: UNSURE.

## Batch W — Windows chrome (150 % scaling, two monitors) [opt]

Runs only if the owner has set the VM's display to 150 % (and added a second monitor). The
preflight's `display` line says what it is; otherwise both are UNSURE "the VM does not allow it".

- **W-1** (#157) The three `PART_*` caption buttons are fully visible and do not overlap the palette,
  theme or preferences buttons at 960 DIP; dragging an empty part of the command bar moves the
  window; double-click maximizes and restores; a maximized window is not clipped at the top;
  hovering Maximize opens Snap Layouts.
- **W-2** (#157) The same two points after moving the window to the other monitor.

## Batch A — a real Argo CD [opt]

Runs only if the owner has the Argo sandbox up (`sandbox-up.ps1 -Name kubenimbus-argo -Port 6551
-SkipApps -Kubeconfig .sandbox/argo-kubeconfig.yaml`, then `argo-sandbox-up.ps1`) and its
kubeconfig is merged into the run's. Otherwise all ten are UNSURE "no Argo sandbox".

- **A-1** (PR #302) "All clusters": a Cluster column first, "2 of 2 clusters run Argo CD", counts equal
  the two dashboards' sum; Sync on the other cluster's row names that cluster and lands there.
- **A-2** (PR #302) Application `qa-slow` (path `slow`): Sync, reload until Running, "Terminate sync…" →
  "Stop syncing": "Terminate of the sync on … requested"; after reload the last operation is
  Failed, "Operation terminated".
- **A-3** (#191) On an `app`/`with-removed` Application, in the Argo CD list's row menu, Sync and
  "Refresh" (the item's name there; only the palette and the other lists' row menu say "Refresh
  from Git") fire on one click with no strip and say "… requested."; an in-flight line before it
  may be too quick to catch. "Sync with prune…" asks and its confirm prunes.
- **A-4** (#190) `qa-tenant` in `argo-tenant`: "Open in Argo CD" is enabled with a tooltip naming
  `argocd.sandbox.test` and namespace `argocd`; clicking starts a browser for
  `https://argocd.sandbox.test/applications/argo-tenant/qa-tenant`. An Application in a namespace
  `qa-rogue` with its own `argocd-cm` (`url: https://argocd.attacker.test`) and
  `status.controllerNamespace: qa-rogue`: no link.
- **A-5** (#154) In Argo's own UI the A-3 sync shows "Initiated by" `system:admin (kubeNimbus)`. The
  owner signs in; the agent never types the password.
- **A-6** (#224) Events, "All clusters": double-click an event from the Argo cluster; the tab title
  carries "· kubenimbus-argo".
- **A-7 [text]** (#303) The Argo cluster's own dashboard open (not "All clusters"), an `app`/`with-removed`
  Application selected and its row scrolled into view. From a shell, `kubectl patch application <name>
  -n argocd --type merge -p '{"operation":{"sync":{"revision":"with-removed"}}}'`: with no click and
  no reload, the row's tooltip "Last operation:" reads Running and then Succeeded within about a
  minute, and the selection stays on that row. `kubectl delete application <name> -n argocd`: the
  row leaves and the counts drop by one.
- **A-8 [text]** (#336) "All clusters" on the dashboard with the Argo cluster and the sandbox both
  connected. Repeat A-7's `kubectl patch` on an Application of the Argo cluster: with no click and no
  reload, that row's "Last operation:" tooltip reads Running and then Succeeded, and no other row
  changes. Close the Argo cluster's tab: its rows leave the fleet list and the header no longer
  counts it.
- **A-9 [text]** (#339) A context for a ServiceAccount `qa-argo-narrow` in `argocd` with a Role on
  `applications` get/list/watch in `argocd` only (delete the three objects after). Its Argo CD
  dashboard shows "This account may not read Argo CD Applications" with the server's sentence
  (`… cannot list resource "applications" … at the cluster scope`), no spinner and no "Watch
  connection lost" line, within a few seconds, and still so a minute later. **0.7.x:** "Watch
  connection lost … retrying" over a spinner that never ended.
- **A-10 [text]** (#365) Events, "All clusters": double-click an event about the Application
  `qa-slow` (Sync it first if there is none): the tab title is "Argo/qa-slow · kubenimbus-argo".
  **0.7.x before #365:** "Argo/qa-slow", while a Pod event's tab carried the cluster.

## Batch M — capacity strip, managed fields, failed reconnect

- **M-1 [timing]** (#206) Nodes: "1 node · Ready CPU 527m of 8 cores used (7%) · 330m of 8 cores requested
  (4%) Memory 1.08 GiB of 3.82 GiB used (28%) · 452 MiB of 3.82 GiB requested (12%)"; "usage:
  reading…" and "requests: reading…" show before the numbers and no figure is 0 before it is read.
  The strip appears fully populated within 25 ms in 0.7.0 (five 10 ms polls never caught
  "reading…"): one attempt, then UNSURE; a view-model test is the better check.
- **M-2 [text]** (PR #307) Usage figures change across polls with the CPU column; the usage tooltip
  is "Measured by metrics-server over its last window, against allocatable."
- **M-3 [text]** No strip over Pods or Helm releases; it returns over Nodes.
- **M-12 [text]** (#308) `kubectl create quota qa-quota -n qa-shop --hard=pods=50,services.loadbalancers=0`
  (a `qa-*` object; delete it after). Context `qa-limited`, Config → ResourceQuotas in `qa-shop`:
  the row's Status reads "Within quota", Details `pods: <n>/50, services.loadbalancers: 0/0`. Patch
  `pods` down to the current count (`kubectl patch quota qa-quota -n qa-shop --type=merge -p
  '{"spec":{"hard":{"pods":"<n>"}}}'`): within a few seconds "Full: pods" in error colour, and
  Unhealthy only keeps the row. If `qa-limited` cannot list resourcequotas, note the 403 sentence
  and repeat on the sandbox context.
- **M-13 [look]** (#308) Demo cluster, ResourceQuotas in `payments`: "Almost full: limits.memory 98%"
  (warn) and "Full: persistentvolumeclaims" (error) pills, both themes.
- **M-4 [text]** (PR #307) Create `qa-nodes-only`: a ServiceAccount, and a ClusterRole and ClusterRoleBinding
  of that name granting only `nodes` get/list/watch (two cluster-scoped `qa-*` objects; delete them
  after), a token, and a context built like `qa-limited`. Nodes shows "1 node · Ready CPU usage not
  permitted · requests not permitted Memory usage not permitted · requests not permitted"; the
  requests tooltip carries `pods is forbidden: User … cannot list resource "pods" … at the cluster
  scope`. **0.7.0 failed:** the usage half read "no node has reported usage yet" although
  `nodes.metrics.k8s.io` answered 403.
- **M-5 [opt]** No metrics-server (PR #307): needs it scaled to 0 in `kube-system`, which this run may
  not touch. UNSURE.
- **M-6 [text]** (#270) `shop-web`'s YAML (E): no `managedFields:` in the text (clipboard), the chip
  `Show metadata.managedFields…` left of Delete; pressing it shows `managedFields:` inside
  metadata, the tab is not edited, Reload does not warn. Both themes [look].
- **M-7 [text]** (#270) With the field shown add `qa-check: m7` to `metadata.labels` (not `replicas`);
  press the chip again: the field goes, the edit stays, Reload is enabled. Review… → Apply: the
  managers listed with the field shown are the old ones plus `kubenimbus`. `kubectl label deploy
  shop-web qa-check-` afterwards.
- **M-8 [input][text]** (PR #307, #236) A stray `{` in the text, then a **real** click on the chip:
  it stays unpressed and the status line reads "The managed fields can be shown again once the
  text above reads as one YAML document." Then UIA `toggle` on the chip: the same refusal, and its
  toggle state reads Off afterwards (0.7.0: On). Close the tab without applying.
- **M-9 [text]** (PR #307) A `qa-shop` ConfigMap's YAML has the chip; a Deployment's YAML on the demo
  cluster does not.
- **M-10 [input]** (#294) On `qa-cut`: Applications mode open, then `qa-netcut.ps1 cut`, then Reconnect: the
  failure view in both modes; switching kind in the Resources sidebar behind it shows no "Loading…"
  and starts nothing (no new "Watch connection lost"). `restore`, Retry: both modes load.
  Delete the `qa-nodes-only` objects and context when M-4 is done.
- **M-11 [text]** (#310) Context `qa-limited` (reads pods in `qa-shop`, no metrics): Pods in `qa-shop`
  has no CPU or Memory column, and the status bar reads "CPU and memory are hidden: this user may
  not read pod usage (pods.metrics.k8s.io is forbidden: …)." Switch to Deployments and back to Pods:
  the same, at once (the refusal is remembered; no "—" columns appear first). Reconnect the tab:
  asked once more, same result. **0.7.0:** the columns read "—" for ever.
- **M-14 [text]** (#339) Context `qa-limited`, Pods with All namespaces: within a few seconds the
  list reads "This account may not list Pods", the server's sentence (`pods is forbidden: … at the
  cluster scope`) and "Choose a namespace this account can read from the namespace picker." No
  spinner, no "Watch connection lost" line, and still so a minute later. Choose `qa-shop`: the pods
  load.
- **M-15 [text]** (#354) Context `qa-limited`, Pods, tick `default` and `kube-system` in the
  namespace picker (and nothing else): the list reads "This account may not list Pods" with two
  sentences, one naming `default` and one `kube-system`; not "No Pods found", no spinner, and no
  warning line repeating them. **0.7.x before #354:** "No Pods found" plus a warning line.
- **M-16 [text]** (#354) Same context, tick `qa-shop` and `default`: the `qa-shop` pods are listed
  and a warning line names `default`'s refusal, still there a minute later.
- **M-17 [text]** (#366) Open Ctrl+P once and close it. Append a copy of the `qa-prod` context named
  `qa-extra-m17` to the run's kubeconfig, then ☰ → Rescan kubeconfig, then Ctrl+P with nothing
  typed: `find -Within SwitcherList` finds a ListItem named for `qa-extra-m17` under "All contexts"
  (the list virtualizes, so press End in the list first if it is below the fold; a row never
  scrolled to is not in the UIA tree). Remove the context afterwards. **0.7.x:** reported missing
  until typed; a view-model test finds it in the list, so the likely cause was #367's stale names.

## Batch Q — the QA driver itself

Setup: a fresh `qa-app.ps1` start; these check `qa-ui.ps1`, not the app (#314).

- **Q-1 [text]** Right after the start, `resize -Width 960 -Height 720`: it prints `resized:` with
  bounds near 960x720, no `SetWindowPos failed`. Then `move -X 40 -Y 40`: `moved:`.
- **Q-2 [text]** `select` on a sidebar kind row (`-Within SidebarItems`) whose selection the app does
  not take: the command fails with "Select changed nothing" rather than printing `selected:`, or
  the kind really opens. A `click` on the same row opens it. The same for a namespace-picker row
  in its open flyout: `select -Name default -Type ListItem` fails with "Select changed nothing the
  app acts on … still open" (2026-10-13 printed `selected:` and the namespace stayed), and a
  `click` on the row chooses `default` and closes the flyout (#370).
- **Q-3 [text]** Preferences → General → "Add file…": `find -Dialog -Id 1148` lists it (a Pane on
  Windows 11). `set-text -Dialog -Id 1148 -Text <a kubeconfig path>` prints `text set:` naming
  "the edit box inside" it; then `invoke -Dialog -Id 1`: either it prints `invoked (InvokePattern
  on a button inside …)`, or it fails naming `keys -Dialog -Id 1148 -Keys '{ENTER}'`, and that
  command commits the name. Either way the dialog closes and the file is in the list (#370). With
  no dialog open, `find -Dialog -Id 1` says "No file dialog is open". **On the 1.0 run (Windows 11
  26220) `1148` held only Panes, `set-text` threw "No Value pattern on … or on an edit box inside
  it" and `keys -Dialog -Id 1148` could not focus it** (recorded FAIL, a driver gap, not the app's):
  the path that works is `keys -Dialog -Keys '%n'`, the path and `{ENTER}`, or `keys -Dialog
  -Keys '<path>{ENTER}'` with no `-Id`. The dialog also takes about 20 s to appear, and the main
  window's tree is empty until it does.
- **Q-4 [input]** G-5 again: `click -Id MenuCopy` on the log pane's ⋯ menu hanging past the window's
  bottom edge prints `clicked (real mouse)` and copies.
- **Q-5 [text]** (#370) `dump -Within SidebarItems -Type Group`: each section header prints
  `expand=Expanded` or `expand=Collapsed`. With two of `qa-del-a`…`qa-del-c` selected (click,
  Ctrl+click), `dump -Within ResourceGrid -Type DataItem` prints `status='Selected'` on those two
  rows and nothing on the others (the grid's rows carry the state as their item status, not as
  the `selected` / `not selected` flags that list items print); the "N selected" text agrees.
- **Q-6 [text]** (#370) `collapse -Name Workloads -Within SidebarItems` prints `collapsed:` with
  `expand=Collapsed`, and `find -Name Deployments -Within SidebarItems` then says "No elements
  match"; `invoke` on the same header expands it again. `collapse` on a Button fails with "No
  ExpandCollapse pattern".
- **Q-7 [input]** (#370) Open `Logs/shop-api`, `click` the Range combo, then `click -Name "Last 5
  minutes" -Type ListItem` on its drop-down: it prints `clicked (real mouse)` (2026-10-13 refused
  it with "not on one of the app's windows") and the combo reads "Last 5 minutes".
- **Q-8 [text]** (#370) With a pod's Overview open in the dock, `find -Id DockContent` lists one
  `Pane 'Inspector content'` whose bounds start just under `InspectorTabStrip`'s; `screenshot -Id
  DockContent -Out <file>` prints `saved` and the PNG's width and height
  (`[System.Drawing.Image]::FromFile(<file>).Size`) are those bounds.

## Batch V — the 1.0 bundles (#412–#416)

Setup: `qa-seed.ps1 -Reset` (V needs `qa-ticker`, `qa-roll-a` and `qa-roll-b`, which the seed
has made since 1.0), Resources, namespace `qa-shop`. The files V opens or applies are in
`scripts/qa/`, named from the clone's root. Every `kubectl` write here is `kubectl -n qa-shop
…`, which batch G2's allow rules cover; without them the agent asks a person to run it. Run the
checks in the order listed, except V-2 and V-13: they relaunch the app, so they come last.
PR #413 changed packaging only and brings no check. PR #416's checks are C-17 to C-22 in batch
C. PR #415's fourth check (the log pane's ⋯ → Copy at a narrow width) is G-1.

- **V-1 [input]** (#403, PR #412) A following log pane stays on its newest line after Shift+L
  and Esc. Pods in `qa-shop`, `qa-ticker` in `RowFilterBox`, click the `qa-ticker-…` row, press
  L (Follow is on by default). Where the pane sits is read off the line numbers: the highest
  `tick` among the lines `dump -Within LogItems -Type Text` prints, against the newest from
  `kubectl -n qa-shop logs deploy/qa-ticker --tail=1`, read right after it. Click the row again
  (the list keeps the focus), `keys -Keys "+l"`, wait 5 s, `keys -Keys "{ESC}"`: `find -Name
  "Maximize inspector"` says the split is back, the pane's highest tick is within 5 of
  kubectl's, and 15 s later it is again, about 15 higher. Then scroll up further than a
  maximized pane is tall: `keys -Keys "{HOME}"` with `LogItems` focused, or `wheel -Id LogItems`
  until the lowest tick on screen is at least 60 below kubectl's newest, and note the lowest
  tick. A few wheel notches are not enough: the maximized pane then shows the tail again, and a
  pane whose last line is on screen is at the bottom and follows (`LogTail`), which is what the
  1.1.0 run's `-Delta 3` measured (a FAIL of the check, not of the app). Click the row,
  Shift+L, wait 5 s, Esc: the lowest tick is the noted one (within 2), and 15 s later the pane
  has still not moved to the tail. Repeat both halves on the Deployment: Deployments,
  the `qa-ticker` row, L opens its `Logs (all pods)` pane. **Before #403** the split showed lines
  about a minute behind the newest, and the follow stopped for good.
- **V-2 [text]** (#405, PR #412) A saved tab whose context one launch does not find stays saved.
  Run it with V-13, after every other V check. Work on a copy of the kubeconfig, so the
  sandbox's own file is never edited: `$k = "$env:TEMP\kubenimbus-qa\v2-kubeconfig.yaml";
  Copy-Item (Get-Content "$env:TEMP\kubenimbus-qa\app.pid" -Raw | ConvertFrom-Json).Kubeconfig
  $k`. Then `qa-app.ps1 -Stop` and `qa-app.ps1 -NoBuild -Kubeconfig $k`. In this first launch,
  close the `kubenimbus-sandbox` tab it opens by itself (☰ → Close cluster tab), open `qa-prod`
  (Ctrl+P) and the demo cluster (☰ → Explore demo cluster), and leave the demo cluster's tab in
  front. `qa-app.ps1 -Stop -KeepProfile` (#405 found that nothing on the app's quit path writes
  `workspace.json`, so the file is the one a quit leaves), then `kubectl --kubeconfig $k config
  rename-context qa-prod qa-prod-away`. Second launch, `qa-app.ps1 -NoBuild -Kubeconfig $k
  -ProfileDir <kept folder>`: only the demo cluster's tab opens (`dump -Within TabStrip -Type
  TabItem`), and `<kept folder>\workspace.json` still lists `qa-prod` after `Demo cluster` in
  `Tabs` (quote both `ContextName` lines). Do V-13 here. Rename the context back (`…
  rename-context qa-prod-away qa-prod`), `qa-app.ps1 -Stop -KeepProfile`, and start a third time
  on the same folder: both tabs open, the demo cluster's in front. Then `qa-app.ps1 -Stop` (it
  deletes the profile), `Remove-Item $k`, and `qa-app.ps1 -NoBuild` if a check follows. **Before
  #405** the second launch rewrote `workspace.json` with the demo tab alone, and `qa-prod` was
  gone for good.
- **V-3 [input]** (#404, PR #412) Force apply writes on its first click. `kubectl -n qa-shop
  apply -f scripts/qa/qa-force.yaml` (a client-side apply, so `kubectl-client-side-apply` owns
  both values). ConfigMaps in `qa-shop`, select `qa-force`, press E. Change `first: one` to
  `first: changed` through the clipboard (click in, Ctrl+A, Ctrl+C, edit the text in PowerShell,
  `Set-Clipboard`, Ctrl+A, Ctrl+V), then `click -Name "Review…"`: the panel's headline starts
  "Apply conflict. A force apply would take these fields and make", the conflict sentence names
  `.data.first` and `kubectl-client-side-apply`, and the confirm reads Force apply. One real
  `click -Name "Force apply"`: within 5 s `kubectl -n qa-shop get cm qa-force -o
  jsonpath='{.data.first}'` reads `changed` and the panel is gone (`wait-gone -Match "Apply
  conflict"`). Needing a second click is a FAIL. Then the other path: change `second: two` to
  `second: changed`, Review…, Cancel: the conflict card comes back with its own Force apply.
  Before clicking it, `wait-gone -Match "A force apply would take"` (the panel is gone) and
  `find -Name "Force apply"` lists exactly one element. In the 1.1.0 run the first Cancel click
  did not register, so the click landed on the panel's own Force apply, which writes at once.
  Click that once: the forced preview opens headed "The server would make 1 change:" (forced, it
  has nothing left to conflict with, so the conflict wording is gone), and `{.data.second}` still
  reads `two`; the preview's Force apply then writes `changed`. That path takes two clicks by
  design ([apply-preview](../engineering/apply-preview.md), rule 3); say in the observation
  which of the two paths matches #404's report (the first click did nothing, the second
  applied). `kubectl -n qa-shop delete cm qa-force`.
- **V-4 [input]** (#406, PR #412, Mac only, skip on Windows) Right-click a CronJob row (`qa-tick`):
  the menu's last item reads "Delete…" with ⌘⌫ in the shortcut column, not clipped. Nothing
  changed on the Ctrl scheme (the item still shows Delete there, and the harness's
  `ux-bulk-delete` checks both schemes), so this VM has nothing to check.
- **V-5 [text]** (#384, PR #412) Two connected clusters: the `kubenimbus-sandbox` tab and
  `qa-prod` (Ctrl+P). In Resources, Pods, Ctrl+K and type `fleet`: `dump -Within PaletteList`
  lists "Fleet view: aggregate across all clusters", the control half. Escape, `click -Id
  ApplicationsModeItem`, Ctrl+K, `fleet`: no "Fleet view" row. Clear the box, type
  `Deployments`, Enter: `find -Id ResourcesModeItem` reads selected, and `dump -Within
  ResourceGrid -Type DataItem` lists `shop-distroless, qa-shop` (the Deployment row; its pod's
  row would read `shop-distroless-…`). Close the `qa-prod` tab. **Before #384** the Fleet view
  row was offered in the Applications mode and changed the hidden Resources list.
- **V-6 [text]** (#301, PR #414) `click -Id AppMenuButton` (☰), then "Open a YAML file…": a file
  dialog opens (`find -Dialog -Id 1148` lists its name box). `dump -Dialog -Type ComboBox`: the
  file-type box reads YAML (the filter's patterns are `*.yaml` and `*.yml`); open it with a
  `click -Dialog` and dump again: its other entry is the all-files one (quote its text). **On the
  1.0 run the type box (`1136`) was a Pane, not a ComboBox, and its popup is not in the UI
  Automation tree: the second entry could only be read from a crop, a click on the box left a
  stray window of the app, and `keys -Dialog -Keys "{TAB}{DOWN}"` opened the popup and hid the
  dialog until it closed.** So read the first entry from the Pane's name and record UNSURE for the
  second, or leave it to a human. Cancel with `click -Dialog -Name Cancel -Type Pane` (`invoke
  -Dialog -Id 2` matches a file-list row first): `find -Dialog -Id 1` says no file dialog is open, `dump -Within
  InspectorTabStrip -Type TabItem` lists the same tabs as before, and no status line appeared.
- **V-7 [text]** (#301, PR #414) ☰ → "Open a YAML file…", `set-text -Dialog -Id 1148 -Text
  (Resolve-Path scripts/qa/qa-y-file.yaml).Path`, then `invoke -Dialog -Id 1` (or the `keys` it
  names): a dock tab titled `qa-y-file.yaml` opens with the InfoBar "Opened from qa-y-file.yaml.
  Review… applies it to kubenimbus-sandbox. A namespaced object without metadata.namespace goes
  to qa-shop." Review…, then Apply changes: the tab becomes `ConfigMap/qa-y-file`, and `kubectl
  -n qa-shop get cm qa-y-file` finds it. `kubectl -n qa-shop delete cm qa-y-file`.
- **V-8 [text]** (#301, PR #414) The same with `scripts/qa/qa-y-stack.yaml` (three ConfigMaps,
  `qa-y-stack-1` to `-3`; the first holds a block scalar with a `---` line in it): the InfoBar
  starts "qa-y-stack.yaml holds 3 documents. Only the first is open here, because an editor
  applies one object; the other 2 were not opened and nothing was applied." The editor's text
  (click in, Ctrl+A, Ctrl+C, `Get-Clipboard`) is the file's leading comment and the first
  document whole, its block scalar's `---` line included, and holds no `qa-y-stack-2`. `kubectl
  -n qa-shop get cm qa-y-stack-1 qa-y-stack-2 qa-y-stack-3` finds none of them. Close the tab
  without Review.
- **V-9 [text]** (#301, PR #414) Ctrl+K, type `yaml file`: the row "Open a YAML file…" is listed;
  Enter opens the same file dialog (`find -Dialog -Id 1148`); cancel it (`invoke -Dialog -Id 2`).
  ☰ → Explore demo cluster, then ☰ again: "Open a YAML file…" is disabled (`dump -Match "Open a
  YAML file"`), and Ctrl+K `yaml file` lists no such row. Close the menu and the demo tab.
- **V-10 [input]** (#301, PR #414) Bulk rollout restart. Deployments in `qa-shop`, `qa-roll` in
  `RowFilterBox`. Note the pods (`kubectl -n qa-shop get pods -l 'app in (qa-roll-a,qa-roll-b)'`).
  Click `qa-roll-a`, Shift+click `qa-roll-b` ("2 selected"), press R: one strip,
  `ActionSentence` "Restart 2 Deployments in qa-shop on kubenimbus-sandbox", both names in
  `BulkItemList`, and `ConfirmButton` "Restart" beside Cancel; the pods are still the noted two.
  Click Restart: each line reads "Restart requested, stamped …", `ResultMessage` reads "Restart
  requested for 2 Deployments.", and within a minute the same `kubectl` lists a new pod for each.
- **V-11 [input]** (#301, PR #414) With the same two rows selected, right-click inside the
  selection: "Rollout restart…" is enabled and its help text starts "Stamps the pod template of
  all 2 selected objects". Close the menu. Pods, `qa-del` in `RowFilterBox`, click `qa-del-a`,
  Ctrl+click `qa-del-b`, right-click inside the selection: "Rollout restart…" is disabled and its
  help text ends "Delete acts on all of them."
- **V-12 [input]** (#301, PR #414) A multi-row selection survives a re-sort. Pods in `qa-shop`,
  click the CPU header (sorted by CPU), then select `qa-chatty` (select only; never open its
  logs), a `qa-ticker-…` pod and a `shop-api-…` pod (click, Ctrl+click, Ctrl+click): "3
  selected", and `dump -Within ResourceGrid -Type DataItem` gives those three status='Selected'.
  Touch nothing for 35 s (two metrics polls), then read both again: still "3 selected", and the
  same three rows Selected. Compare the rows' order (their bounds) between the two dumps: if no
  selected row moved, the path that lost the selection was not exercised, and the verdict is
  UNSURE "the order did not change", not PASS. **Before PR #414** a poll that moved a selected
  row on a sorted list left one of three rows selected.
- **V-13 [text]** (#405, PR #414) The status line for a saved tab not reopened, read on V-2's
  second launch: `find -Id UnrestoredTabsNotice` reads "1 saved tab not reopened: qa-prod is not
  in the kubeconfig files read", and its help text names "qa-prod, saved from" the copy's path and
  ends "It stays saved: a launch that finds this context in the kubeconfig files reopens the
  tab." After V-2 renames the context back, ☰ → Rescan kubeconfig (real clicks): within 5 s
  `wait-gone -Id UnrestoredTabsNotice`, and no `qa-prod` tab opens (V-2's third launch does
  that). The third launch shows no such line.
- **V-14 [input]** (#298, PR #415) Network → Ingresses in `qa-shop`, double-click `shop`. Sentinel,
  then a real `click -Name Copy -Type Button -Within RoutesGrid`: `Get-Clipboard` reads
  `http://shop.sandbox.local/`, and the pane says "Copied http://shop.sandbox.local/". P-6 reads
  the same; this check is the pointer path PR #415 moved to the window's clipboard.
- **V-15 [input]** (#298, PR #415) Services in `qa-shop`, `shop-web`, F: the tab `Forward:
  svc/shop-web:80`. `click -Name "Start forwarding"` and wait for "Forwarding". Sentinel, then a
  real `click -Name "Copy the local URL"`: `Get-Clipboard` reads the `http://127.0.0.1:<port>`
  the pane shows, and the pane says "Copied http://127.0.0.1:<port> to the clipboard.". `click
  -Name "Stop forwarding"`, then close the tab.
- **V-16 [input]** (#298, PR #415) Config → Secrets in `qa-shop`, `shop-credentials`, E, then
  `click -Name "Reveal values"`. Sentinel, then a real `click -Name "Copy the value" -Index 0`:
  the status reads "Copied <key> to the clipboard. It is cleared in 60 seconds unless something
  else is copied first." and `Get-Clipboard` holds that key's value (`API_TOKEN` is
  `sandbox-token-0000`, `DATABASE_PASSWORD` is `sandbox-not-a-real-password`). Copy nothing else
  for 70 s: then the status reads "Cleared <key> from the clipboard." and the clipboard is empty.
  Close the tab without applying.
- **V-17 [opt]** (#388, PR #415) The drain strip's busy bar animates in the app while a drain
  runs, so the freeze PR #415 gives the screenshot harness (a style it adds after the app's) has
  not reached the app. Draining the shared node is not allowed: record UNSURE "not allowed on
  the shared node" without arming Drain.

## Batch H — 1.1: the startup trace, HTTP/2 and the connect order (#436, #437)

Setup: `qa-seed.ps1 -Reset`, and the app stopped (`qa-app.ps1 -Stop`). Every check here starts
the app itself. `qa-app.ps1` starts it with `Start-Process`, which passes the session's
environment on, so a variable set in the same PowerShell session before `qa-app.ps1` reaches
the app. Remove each variable again before the next check. Trace files go in
`$env:TEMP\kubenimbus-qa\`. The sandbox's API server is the port of the `server:` line in the
kubeconfig `qa-app.ps1` prints, 6550 by default. Batches G, T and P now run over HTTP/2: a FAIL
there that passes when repeated with `$env:DISABLE_HTTP2 = '1'` belongs to #436, and the report
should say so.

- **H-1 [text]** (#436, #437) A first launch writes its trace. `$t =
  "$env:TEMP\kubenimbus-qa\h1-trace.tsv"; Remove-Item $t -ErrorAction SilentlyContinue;
  $env:KUBENIMBUS_STARTUP_TRACE = $t; ./scripts/qa-app.ps1 -NoBuild`. The profile is fresh, so
  there is no workspace and no discovery cache. Wait for the Applications list: it is virtualized
  and `shop-web` can sit below the rows it has realized, so `set-text -Id FilterBox -Text shop`
  first, then `wait -Match shop-web -Timeout 60`. Then `Get-Content $t`. Expected, quoted whole:
  - one line each for `main`, `kubeconfig read` and `window opened`;
  - one line each, with the subject `kubenimbus-sandbox`, for `connect`, `credentials`,
    `version` (its detail the server's version, `v1.33.4+k3s1`), `namespaces`, `catalog` (its
    detail `live discovery`), `sidebar`, `resources list`, `applications rows` and
    `applications read`;
  - no phase twice for one subject;
  - each line starting with whole milliseconds.

  Then `./scripts/qa-app.ps1 -Stop -KeepProfile` for H-2, and note the folder it prints.
- **H-2 [text]** (#436) A second launch reads the discovery cache. `$t2 =
  "$env:TEMP\kubenimbus-qa\h2-trace.tsv"; $env:KUBENIMBUS_STARTUP_TRACE = $t2;
  ./scripts/qa-app.ps1 -NoBuild -ProfileDir <kept folder>`. Once `shop-web` shows, `Get-Content
  $t2`: the `catalog` line's detail is `discovery cache, confirmed`, and `version`, `namespaces` and
  `resources list` are there for the restored tab. Then `./scripts/qa-app.ps1 -Stop` and
  `Remove-Item Env:KUBENIMBUS_STARTUP_TRACE`.
- **H-3 [text]** (#436) The app reaches the API server on one connection, and on many with
  HTTP/2 off.
  1. `./scripts/qa-app.ps1 -NoBuild`, wait for `shop-web`, then Resources → Pods with namespace
     `qa-shop`, so both modes' watches are open.
  2. Count the connections: `$p = (Get-Content "$env:TEMP\kubenimbus-qa\app.pid" -Raw |
     ConvertFrom-Json).Pid; @(Get-NetTCPConnection -OwningProcess $p -State Established
     -ErrorAction SilentlyContinue | Where-Object RemotePort -eq 6550).Count`, three times a few
     seconds apart, and take the highest. Expected: 1 or 2.
  3. `./scripts/qa-app.ps1 -Stop`, `$env:DISABLE_HTTP2 = '1'`, then steps 1 and 2 again.
     Expected: 5 or more (the 1.1.0 run read 6, 6 and 7). The verdict is the contrast with
     step 2, not the exact number, which follows how many watches the two modes open.
  4. `./scripts/qa-app.ps1 -Stop` and `Remove-Item Env:DISABLE_HTTP2`.

  Quote both counts. **Before #436** the first count was the second one.
- **H-4 [input]** (#436) One cut ends every watch on the shared connection, and they all come
  back.
  1. `./scripts/qa-netcut.ps1 start`, then `./scripts/qa-app.ps1 -NoBuild`.
  2. Ctrl+P → `qa-cut`. Its Applications list shows `shop-web`.
  3. Resources → Pods, `qa-shop`. Both modes now read through the one connection.
  4. `./scripts/qa-netcut.ps1 cut`, wait 20 s. The Pods list shows the dropped-watch InfoBar
     (the wording P-6 quotes).
  5. `./scripts/qa-netcut.ps1 restore`. Within 60 s the InfoBar is gone (`wait`), and back in
     Applications `shop-web` is listed with no warning line.

  Then `./scripts/qa-app.ps1 -Stop`. If step 5 does not recover, also try it with
  `DISABLE_HTTP2=1` and say which way it fails.
- **H-5 [text]** (#437) The namespace list and the Helm probe now go out with the first
  request, and their results still land. Fresh start (`./scripts/qa-app.ps1 -NoBuild`), then
  Resources:
  - the sidebar has the Helm section (`find -Name Helm -Within SidebarItems`);
  - `NamespaceButton`'s flyout (a real `click`) lists `qa-shop` and `demo-shop`;
  - the status bar says nothing about a namespace list that could not be read.

  Then `./scripts/qa-app.ps1 -Stop`.

Not in this batch:
- **The keep-alive pings.** `qa-netcut` resets the connections; it cannot drop one silently,
  which is the case the pings exist for.
- **A TLS-terminating proxy without HTTP/2.** Covered by `ApiServerHttpVersionTests`.
- **An exec plugin in the trace.** The sandbox's admin user is a client certificate.
- **The trace's numbers.** On a local sandbox the round trip is near zero. The numbers that
  matter are on `docs/engineering/startup-performance.md`.

## Batch R — open verification issues

Setup: a fresh `qa-app.ps1` start after `qa-seed.ps1 -Reset` (R-4 needs a profile in which
`qa-limited` was never opened; R-6 uses `qa-roll-a`). Its `kubectl` writes are `kubectl -n
qa-shop …` (batch G2's rule). Each check closes an issue's Windows half or desktop half; what
each issue still needs from a Mac, a Linux desktop or a second node is listed under "Not in
this batch". R-5 relaunches the app. **The last check of the whole run is R-9.**

- **R-1 [input]** (#162, the Windows half) On Windows the Auto shortcut modifier resolves to
  Ctrl. ⚙ (`click -Id PreferencesButton`) → General: the box under "Shortcut modifier" reads
  Auto (`dump -Type ComboBox`); Escape. `keys -Keys "^k"`: the palette opens with
  `PaletteQueryBox` focused; Escape. F1: the cheat sheet spells its chords with Ctrl (`dump
  -Match "Ctrl+K"` finds one) and none with ⌘ (`dump -Match "⌘"` finds none); F1 again closes
  it. The issue's Win+K half is not sent: SendKeys cannot press the Windows key, and Windows
  takes Win+K for its own Cast panel.
- **R-2 [input]** (#163) Ctrl+R and Ctrl+S follow a change of scheme. Two readings first. Helm:
  `helm` in the sidebar's filter, its Releases row, namespace All namespaces; click the second
  row of `HelmGrid`, then `keys -Keys "^r"`: within 5 s `dump -Within HelmGrid -Type DataItem`
  gives status='Selected' to the first row, not the second (a refresh reads the releases again
  and selects the first). ConfigMaps in `qa-shop`, `shop-config`, E, click in the editor, `keys
  -Keys "^s"`: "The server reports this apply would change nothing." appears (Review ran); close
  the tab. Now ⚙ → General → Shortcut modifier → Cmd (a real `click` on the box, then on `Cmd`),
  Escape: `settings.json` in the profile reads `"HotkeyScheme": "mac"`. Helm again, click the
  second row, Ctrl+R: the second row stays Selected for 5 s, because Ctrl is no longer the
  modifier; F1 spells the refresh as ⌘R (`dump -Match "⌘R"`), F1 closes it. Set the box to Ctrl
  (`"windows"`) and repeat both readings: Ctrl+R selects the first row again, and Ctrl+S runs
  Review. Set it back to Auto.
- **R-3 [input]** (#165) The exec pane with a real keyboard and mouse. Pods in `qa-shop`, click
  a `shop-api-…` row, press S. With no further click, `keys -Keys "echo r3a > /tmp/r3{ENTER}"`: `kubectl -n
  qa-shop exec <pod> -c api -- cat /tmp/r3` prints `r3a`, so the terminal had the focus on
  open. Right-click the terminal (`right-click -Id DockContent -OffsetX 200 -OffsetY 120`):
  `dump -Match` finds the menu's Copy, Paste and Select all. `Set-Clipboard 'echo r3b >>
  /tmp/r3'`, click Paste, `keys -Keys "{ENTER}"`; then `Set-Clipboard 'echo r3c >> /tmp/r3'`,
  `keys -Keys "^+v"`, `keys -Keys "{ENTER}"`: the file reads `r3a`, `r3b`, `r3c`. The copy half
  (Select all then Ctrl+Shift+C, and a dragged selection) is T-1 and T-2 and is not repeated
  here. Close the tab.
- **R-4 [text]** (#220) A user who may not list namespaces lands on the context's namespace. Run
  it before anything else opens `qa-limited` in this profile. Ctrl+P, type `qa-limited`, Enter:
  in whichever mode the new tab opens, `find -Id NamespaceButton` reads `qa-shop` within 15 s,
  not All namespaces. Switch mode (`ApplicationsModeItem`, `ResourcesModeItem`): that picker
  reads `qa-shop` too, and Resources → Pods lists the `qa-shop` pods (`dump -Within ResourceGrid
  -Type DataItem`: "…, qa-shop") with no "This account may not list Pods". A tab with nothing
  saved opens on All namespaces only where the namespace list can be read
  ([several-namespaces](../engineering/several-namespaces.md)). Close the tab.
- **R-5 [text]** (#220) Restored tabs connect at once, so a slow cluster does not hold the others.
  This relaunches the app. Build a kubeconfig that adds `qa-slow-auth`, a context whose
  credential plugin sleeps 30 s and then fails: `$run = (Get-Content
  "$env:TEMP\kubenimbus-qa\app.pid" -Raw | ConvertFrom-Json).Kubeconfig; $k =
  "$env:TEMP\kubenimbus-qa\r5-kubeconfig.yaml"; $env:KUBECONFIG = "$run;$((Resolve-Path
  scripts/qa/qa-slow-auth.kubeconfig.yaml).Path)"; kubectl config view --raw --flatten |
  Set-Content $k; Remove-Item Env:KUBECONFIG`. `qa-app.ps1 -Stop`, then `qa-app.ps1 -NoBuild
  -Kubeconfig $k`. Close the `kubenimbus-sandbox` tab it opens by itself, open `qa-slow-auth`
  (Ctrl+P; it connects, then fails, both expected), then `kubenimbus-sandbox` again, so the slow
  tab is first in `TabStrip`. Leave the sandbox tab in front on Resources → Pods in `qa-shop`
  (the workspace keeps the mode, the kind and the namespace). `qa-app.ps1 -Stop -KeepProfile`,
  then `qa-app.ps1 -NoBuild -Kubeconfig $k -ProfileDir <kept folder>` and at once `wait -Within
  ResourceGrid -Type DataItem -Timeout 15`: the sandbox's pods are listed within 15 s, while the
  slow tab's plugin is still asleep. If the tabs connected one after the other, the list would
  wait 30 s or more. Then bring `qa-slow-auth` to the front: within about 70 s of the start (an
  exec plugin runs twice per connect, #283) its failed connect names what the plugin printed,
  `qa-slow-auth: this plugin never returns a credential`. Then `qa-app.ps1 -Stop`, `Remove-Item
  $k`, and `qa-app.ps1 -NoBuild`.
- **R-6 [text]** (#221, the Windows half) Unhealthy only on a live pod. Pods in `qa-shop`: `find
  -Id UnhealthyToggle` is enabled, help='Show only unhealthy Pods — warnings and errors, the rows
  drawn amber or red (Ctrl+Z in the list)'. ConfigMaps: it is disabled, help='ConfigMaps carry
  no health status, so there is nothing to narrow to.'. Back to Pods, click a row, `keys -Keys
  "^z"`: the toggle reads `toggle=On`, and the list holds only unhealthy rows (`qa-restarter`
  while it crash-loops) or reads "Nothing unhealthy among N Pods". `kubectl -n qa-shop set image
  deploy/qa-roll-a app=busybox:does-not-exist`: with no click, a `qa-roll-a-…` row appears within
  30 s (`wait -Within ResourceGrid -Match qa-roll-a -Timeout 30`; `kubectl -n qa-shop get pods -l
  app=qa-roll-a` says ErrImagePull or ImagePullBackOff), and the healthy `qa-roll-a-…` pod never
  shows. `kubectl -n qa-shop rollout undo deploy/qa-roll-a`: that row leaves within 30 s
  (`wait-gone`). Ctrl+Z turns it off.
- **R-7 [look]** (#221) The chip's hover state. Pods: `click -Id UnhealthyToggle` turns it on and
  leaves the pointer on it; `screenshot -Id UnhealthyToggle` (hovered, on). Click again and crop
  (hovered, off), then `click -Id RowFilterBox` to move the pointer away and crop (off). Both
  themes. The pressed state is not checked: no `qa-ui.ps1` command holds a button down while it
  captures.
- **R-8 [input]** (#223, the Windows half) Esc while the inspector is maximized belongs to what
  has the focus. Pods in `qa-shop`: click a `shop-api-…` row and press E (its YAML); click the row
  again and press S (an exec), since the editor and the terminal each take the focus. Click the
  row again; `find -Within ResourceGrid -Name Logs -Type Button` has help='Logs (L) —
  Shift+click opens them full-size (Shift+L)'; `click` it with `-Modifiers shift`: the pod's
  logs open with the inspector maximized (`find -Match "Restore split view"`). Then, after each
  of these, the inspector is still maximized: the YAML tab in `InspectorTabStrip`, a click in
  the editor, Escape; the exec tab, a click in the terminal, Escape; the logs tab, then Ctrl+K
  and Escape (`wait-gone -Id PaletteQueryBox`); Ctrl+P and Escape (`wait-gone -Id
  SwitcherQueryBox`); and, if `NamespaceButton` is on screen while maximized, a click on it and
  Escape (the flyout closes). If it is not on screen, say so: the picker cannot be opened from
  there. Last, click in the log list (`LogItems`) and Escape: `find -Name "Maximize inspector"`
  (the split is back). Close the exec and YAML tabs. The hand cursor over the icon is not
  checked here (see below).
- **R-9 [text]** (#321) A fast, large log buffer and UI Automation. **Run this check last in the
  whole run**: it may leave UI Automation unable to read the window for minutes, and every read
  after it would hang or fail. With no log tab open, time a whole-window read: `Measure-Command
  { ./scripts/qa-ui.ps1 dump | Out-Null }` (the baseline). `kubectl -n qa-shop apply -f
  scripts/qa/qa-firehose.yaml` (about 200 numbered lines a second), wait until it runs, then Pods
  in `qa-shop`, `qa-firehose` in `RowFilterBox`, click it, L. After 30 s (the 4000-line scrollback
  is full), time the same read three times, 10 s apart, each with a 120 s tool timeout. PASS
  when every read finishes with no "Unexpected HRESULT" or other error, each within the baseline
  plus 2 s; quote every time and error. Then the same at a scrollback of 200: Preferences → Logs
  and metrics → Log scrollback 200, close the log tab, L again, 30 s, three timed reads. If the
  first half left the tree unreadable, `qa-app.ps1 -Stop` (it ends the process whether or not UI
  Automation answers), `qa-app.ps1 -NoBuild`, set the scrollback to 200 first, and then open the
  log. Either way, end with `qa-app.ps1 -Stop` and `kubectl -n qa-shop delete pod qa-firehose
  --grace-period=1`. #321 asks which is the cause, the size of the tree or the rate it changes
  at; the times at 4000 and at 200 lines are that evidence, so record both even on a PASS.

**Not in this batch**, with the reason:

- **#162, the macOS half**: a physical Cmd key reaching the app as Meta on Avalonia.Native needs
  a Mac.
- **#163, the Cmd scheme driven itself**: on Windows the Cmd scheme's modifier is the Windows
  key. Windows takes Win+R (Run) and Win+S (search) for itself, and SendKeys cannot press the
  key. R-2 checks what Windows can show: the bindings follow a change of scheme both ways.
- **#165, the macOS half**: Cmd+C against the terminal's own ^C needs a Mac.
- **#174**: its done-when names gnome-terminal or konsole, which need a Linux desktop. The
  Windows launcher is T-4 to T-6 and T-11.
- **#175**: what is left is a drain that evicts and a pod that appears mid-drain, and the rules
  forbid draining the shared node. The cordon, a real PodDisruptionBudget's 429 and a narrow
  user's 403 were paid by `NodeOperationsLiveTests` (#101).
- **#179**: needs an API server older than 1.27. The owner declined pulling an older k3s image
  (2026-10-10), and the VM's sandbox is current.
- **#185**: a drain of a second node. The sandbox has one node, and the rules forbid draining
  it.
- **#220, the exec plugin's runs per connect and the discovery fan-out**: the plugin runs twice,
  which is #283 and pinned by `ConnectFanOutLiveTests`; the 44-group fan-out was paid by #282.
  Neither needs a desktop.
- **#221, the macOS half** (Ctrl+Z reaching the grid as Control rather than Undo), **and the
  chip's pressed state**, which no `qa-ui.ps1` command can hold while it captures.
- **#223, the macOS half, and the hand cursor over the row logs icon**: `qa-ui.ps1` cannot read
  the cursor's shape. The 2026-10-10 session read it with a user32 call of its own, which a
  `kn-qa` agent may not write.
# Read-only contexts (#464)

A per-context switch that turns every changing action off, for the open–look–close use the
app is built for: someone who opens a production cluster only to look wants a guarantee that a
stray click cannot delete, scale or apply anything. Aptakube shipped the same idea as "Change
Protection" (1.22.0, extended in 1.23.1); the competitor survey of 2026-12-06 found it missing
here.

## What it stores

`AppSettings.ReadOnlyContexts` in `settings.json`: the kubeconfig **context names** that are
read-only, nothing else (hard rule 4, settings rule 4). `Normalized()` drops blanks and repeats
and keeps names exactly (ordinal, as kubeconfig compares them). A name whose context has gone
away is kept; it comes back into force if the context does. `PRIVACY.md` lists it (privacy
rule 2, Effective 6 December 2026).

**Off by default for every context, production-classified ones included.** The environment
guess colours a tab; it never turns a switch on. Someone who wants production read-only says so
once per context.

## Where it is flipped

- The cluster tab's right-click menu, under the environment items: one `Read-only` check (one
  fact, one control, UI rule 11). It is the same menu as the environment because both are facts
  about the context that the user sets.
- The palette: "Make this cluster read-only" or "Allow changes on this cluster" for the cluster
  in front, whichever applies (`CommandId.MakeReadOnly` / `AllowChanges`). The cheat sheet and
  `docs/keyboard-shortcuts.md` carry one row, "Make a cluster read-only, or allow changes again —
  Right-click a cluster tab".

`MainWindowViewModel.SetReadOnly` writes the setting through `App.Update` and stamps every open
tab on that context. A tab entering the strip is stamped from the setting at the same seam as its
environment (`Tabs.CollectionChanged`), so a restored tab, a switcher tab and a harness tab all
arrive carrying it.

## The two halves

**The UI disables** (UI rule 9: disabled, never a silent no-op). While a tab is read-only:

| Off | Where |
|---|---|
| Delete and bulk delete, scale, rollout restart, cordon, uncordon, drain, CronJob run now / suspend / resume | the row menu, its single-letter keys, the palette, workload detail's Actions |
| Argo CD sync, sync with prune, refresh, terminate | the row menu, the GitOps dashboard, the Applications list's menu and page, the palette |
| Apply, Review…, force apply, delete | the YAML editor (it still opens, to read and reload) |
| New resource from YAML…, Open a YAML file… | the ☰ menu and the palette |
| Exec (the pane and the pod detail's button), Shell in workload detail, a debug container | exec is a shell that can change anything the container reaches |
| Exec in my terminal, node shell in my terminal (row menu, exec pane, node detail) | both start a write path the app launches: `kubectl debug node/` creates a pod |

Logs, events, metrics, the YAML view, copy, port-forward, owner navigation, the access review and
"Open a terminal on this cluster" (the user's own shell, not something the app sends) stay.

Each disabled item's tooltip becomes `ClusterTabViewModel.ReadOnlyTip` ("This cluster is
read-only in kubeNimbus. Allow changes from its tab's right-click menu or the palette."), shown
while disabled. A palette row that would refuse is not offered (Exec; the others were already
gated on their `Can…`). An action armed on a strip before the switch went on is dropped; a
running one (a drain) is left to its own Stop.

The gates are `ClusterTabViewModel.SelectionIsWritable` (every selected row's cluster, so a
bulk delete in a fleet list cannot reach a read-only member) and `IsReadOnlyFor(clusterName)`,
which reads a fleet member's switch off its client. `ArmRowAction`, `ArmBulk` and
`ArmArgoAction` refuse as well, for a caller that skips `CanExecute` (`RelayCommand.Execute`
does not consult it). Inspector panes get `InspectorTabViewModelBase.IsReadOnly`, stamped in
`AddInspectorTab` and pushed again when the switch moves; `ApplicationActions.CanSync` /
`CanRestart` read the tab's switch, so the Applications list and page follow from one place.

**The client refuses.** `ClusterClient.IsReadOnly` is set before the first request on connect,
on the `Client` setter and whenever the switch moves. While it is on, `SendRequestAsync` throws
`ReadOnlyClusterException` (an `InvalidOperationException` naming the context) for any request
that is not a read, before a credential plugin runs or a byte is sent, and `ExecAsync` refuses
before it opens the WebSocket. A read is GET or HEAD, or a POST to one of the review resources
that create nothing (`selfsubjectreviews`, `selfsubjectrulesreviews`,
`selfsubjectaccessreviews`, `subjectaccessreviews`, matched with their group so a CRD sharing a
plural is not let through). Everything else is a write, a dry-run apply included: deny by
default, so a verb nobody thought of is refused. Port-forward is not refused: it reads a port.
The flag lives on `ClusterClient`, not on the generated client, so a credential refresh keeps it.

What the client cannot refuse is a `kubectl` the app hands to the user's terminal; that is why
both hand-offs are disabled in the UI.

## The state is shown once

A lock (`LockIconGeometry`, mdi-lock-outline) after the cluster name on its tab, with a tooltip,
and nowhere else (UI rule 20). The disabled actions' tooltips say why they are off; they do not
repeat that the cluster is read-only as a banner.

## The demo cluster

It takes the switch like any other context; read-only on it only disables more (the demo
already refuses each write in place).

## Evidence

- `tests/KubeNimbus.Core.Tests/ReadOnlyClusterTests.cs`: sixteen write paths (delete, scale,
  restart, apply, dry-run preview, cordon, uncordon, evict, drain, CronJob suspend and run-now,
  Argo sync, refresh and terminate, debug container, exec) through a read-only client against a
  stand-in API server that would accept them; each throws `ReadOnlyClusterException` and the
  server records no write. The same delete goes through with the switch off, reads still work,
  and the verb table is pinned. **Mutation-checked**: removing the `EnsureMayWrite` call in
  `SendRequestAsync` fails fifteen of the sixteen write-path cases and the toggle test (exec has
  its own guard).
- `tests/KubeNimbus.App.Tests/ReadOnlyContextTests.cs`: the setting round-trips and normalizes;
  `SetReadOnly` persists, reaches open tabs and their client, and a later shell stamps a new tab;
  row actions are disabled with the read-only tooltip while logs, YAML view and port-forward stay;
  a delete reached without `CanExecute` arms nothing; an armed action is dropped; the editor opens
  but cannot apply or delete and follows the switch; the Applications list's sync and restart are
  off; the palette offers the switch and toggles it, and stops offering Exec. **Mutation-checked**:
  dropping `SelectionIsWritable` from `CanDeleteSelectedRow` fails the row-action test.
- Harness scenario `cluster-tab-read-only` (`ReadOnlyChecks.Tab`): one lock on the tab strip; the
  editor's Apply and Delete disabled with the reason, shown while disabled; the row menu's Exec,
  Exec in my terminal and Delete… disabled with the reason, Logs, Port-forward and Edit YAML
  enabled.
- The published screenshots (`design/screenshots/`, `design/store/screenshots/`) were re-rendered
  on Windows on 2026-12-06 and came out byte-identical: on a writable tab nothing is drawn
  differently, so none changed.

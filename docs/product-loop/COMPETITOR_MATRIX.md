# Competitor matrix — jobs, not features

Cumulative. Rows are **jobs a user opens a Kubernetes client to do**; columns are the
products. Each cell says roughly **how many interactions** the job takes from an open
cluster tab and **what is paywalled**, with the evidence behind it in the linked
research. A feature list compares checkboxes; this compares how far each product is
from the job being done.

**How to read a cell.** An *interaction* is one click, one key chord, or one typed
command submitted (`:pods⏎` is one). Counts start with the cluster already connected
and the app already showing something, and they are for the common path, not the
fastest trick. "Not found" means the evidence searched did not show it — it is weaker
than "no", and the cell says which. "Not checked" means nobody looked. Paywalls are
stated per cell where they apply.

**Provenance.** Seeded on 2026-09-22 (train v0.4.0) from the August 2026 reports in
[`docs/research/`](../research/) — especially
[kubeui-positioning](../research/2026-08-17-kubeui-positioning.md),
[node-ops-and-overview](../research/2026-08-16-node-ops-and-overview.md),
[logs](../research/2026-08-17-logs.md),
[create-and-edit](../research/2026-08-17-create-and-edit.md),
[pod-workload-detail](../research/2026-08-18-pod-workload-detail.md),
[connecting-to-a-cluster](../research/2026-08-18-connecting-to-a-cluster.md) and
[networking](../research/2026-08-18-networking.md) — then updated with the delta in
[`history/v0.4.0/research.md`](history/v0.4.0/research.md) and, on 2026-11-14, with
[`../research/2026-11-14-competitor-delta.md`](../research/2026-11-14-competitor-delta.md).
Each survey updates cells in place and adds a line to the change log at the bottom; a
cell whose evidence is older than the last survey that touched its row says so.

**kubeNimbus's column is taken from `CHANGELOG.md`, `docs/engineering/` and `src/`**, not
from memory; where an open backlog issue would change a cell, its number is named.

**Radar** (Skyhook, Apache-2.0, a Go binary serving a local web UI, 4.1k stars on
2026-11-14) joined the columns on 2026-11-14 as the open-source newcomer with the most
traction this year. Its cells come from its repository description and two secondary
reviews only, so most say "Not checked".

## The matrix

| Job | kubeNimbus (1.1.0) | Lens (Mirantis) | FreeLens | Aptakube | Headlamp | k9s | KubeUI | Radar |
|---|---|---|---|---|---|---|---|---|
| **Find what is broken across the cluster** | **0–1.** The Applications mode is the landing screen: every Argo CD Application and every untracked workload with a health verdict and a one-line reason from deterministic rules; one click opens an application page with findings, pods, timeline and logs. On any Resources list Ctrl+Z narrows to unhealthy rows (Unhealthy only). A cluster issues panel was superseded by the Applications mode (BACKLOG.md, rejected table) | **1.** Cluster overview with *Cluster Issues* table; charts need Prometheus (August evidence, not re-checked) | **1**, inherited from Lens; same Prometheus gate, still the top-reacted issues ([#466](https://github.com/freelensapp/freelens/issues/466) 40 reactions, [#627](https://github.com/freelensapp/freelens/issues/627) 21, [#1670](https://github.com/freelensapp/freelens/issues/1670)) | **1.** New *Health* page (1.22.2) merges the Cluster and Workloads overviews, with a per-namespace breakdown ([releases](https://github.com/aptakube/aptakube/releases)) | **1 for the overview**; a cluster-wide diagnostics page was open and assigned on 2026-09-22 ([#6974](https://github.com/kubernetes-sigs/headlamp/issues/6974)), not re-checked | **3 per kind**: `:pods⏎`, `0`, `Ctrl-z`. Plus `:pulses`, `:popeye`. No release since v0.51.0 (2026-06-06) | Cluster CPU/memory/pod gauges (v1.7.0); no triage view found | **1**: "See what's broken, why, and what changed" is its tagline; Issues view and a 30-check cluster audit ([repo](https://github.com/skyhook-io/radar)) |
| **Find why one pod is broken** | **1–3.** Double-click opens logs; Overview tab (conditions with how long they held, probes, QoS), Events tab, `P` for previous logs. Status pills name CrashLoopBackOff/ImagePullBackOff/OOMKilled | **1–2.** Detail drawer with conditions and events (not re-checked) | Same as Lens | **1–2**; Events tab warning-count badge; detail stays open with a "Deleted" notice when the object goes (1.22.2) | **1–2**, plus a rule-based Diagnostics section (v0.43) | **2**: `d`, `l`, `p` | Not found beyond logs/YAML | Not checked |
| **See a workload's rollout history, compare revisions, roll back** | **No feature.** ReplicaSets and ControllerRevisions are browsable; owner navigation reaches them; no Revisions tab, no rollback. Never filed as an issue (v0.4.0 candidates 3–5) | Not found. **Argo Rollouts** promote/pause/resume/abort/restart in 2026.11.1 — **Plus (paid)** ([post](https://lenshq.io/blog/lens-release-2026-11/)) | Not found; vague open ask [#418](https://github.com/freelensapp/freelens/issues/418) | **~3**: Rollback on Deployment/StatefulSet/DaemonSet, current revision tagged and its Rollback disabled (1.22.0); *Compare* diffs any two objects | **~3**: rollback to any revision (v0.41) | **3**: `:rs⏎`, select, `Ctrl-l` | Not found | Helm "revision diffs"; workload rollback not checked |
| **What changed recently** (events timeline, who edited a field) | **~3** for the Events kind (All namespaces, sort by age). The application page has a timeline and a pod-template diff of what changed. No field-level "who changed it" | Events list | Events list | Events list; warnings on the Health page | Events list | `:events⏎` | Not found | **Persistent event timeline** beyond the API server's ~1 h retention; 30 days in the paid Cloud ([dev.to review](https://dev.to/alexandrev/radar-a-new-kubernetes-ide-worth-knowing-about-vs-openlens-freelens-4bma)) |
| **Read a workload's logs (all its pods)** | **2**: select the workload, `L`. Ranges (last 200/1000 lines, since …), level filter, search with highlights and pinned colours, JSON lines expand in place, Clear keeps the stream, a follow that ends says why. One workload per stream (an Argo app of several workloads is one stream) | Pod logs only; [#272](https://github.com/lensapp/lens/issues/272) open since 2020. Real-time logs in the free tier ([pricing](https://lenshq.io/pricing)) | **No** — [#687](https://github.com/freelensapp/freelens/issues/687); *Clear logs* is an open ask ([#2503](https://github.com/freelensapp/freelens/issues/2503)) | **2**, and since 1.21.2 **several selected workloads** in one stream (select, `L`); EOF entry when a container exits; histogram replaced with a range selector (1.21.3) | **2**; copy to clipboard (v0.46) | **Not shipped** (declined twice) | Per pod; "Pod Log enhancements" (v1.1.0) | Not checked |
| **Shell into a container** | **2**: select pod, `S`. Real VT terminal; powershell/cmd on Windows nodes; a debug container for images with no shell; "Exec in my terminal" hands it to your own emulator | **2**; free tier includes Smart Terminal | **2**; v2.0.0 adds a standalone terminal outside a cluster session | **2**; debug pods are a 2023 ask still open ([#108](https://github.com/aptakube/aptakube/issues/108)) | **2**; ephemeral debug container with target (v0.45) | **2**: `s` | **2** | Not checked |
| **Port-forward** | **2–3**, pod **and Service**; forwards outlive their dock tab in a window-wide list; a Service forward moves to the next ready pod and says so. Deliberately not saved across app restarts (port-forward.md) | **2–3**, pod and service | **2–3** | **2–3**; Service/workload forwards follow their pods; **saved forwards restartable with Start All** (1.22.2) | **2–3**; service forwards reconnect after pod restarts (v0.46) | **2**: `Shift-f` | **2–3** | Not checked |
| **Edit YAML and apply safely** | **~4**: `E`, edit, Apply shows the server-side dry-run diff, confirm. Strict field validation; open a local YAML file; new resource from YAML. No schema completion | **~3**; "advanced YAML editor" is **Plus (paid)** (2026.9, [pricing](https://lenshq.io/pricing)) | **~3** | **~3**; JSON Patch review; field manager name configurable (1.21.2) | **~4**, server-side dry run | `$EDITOR` | **~4**, dry run, schema-aware completion | Not checked |
| **Edit a Secret's values** | **Partial.** Values revealed read-only in the YAML editor's Reveal panel; `data` stays base64 in the editable text, matching kubectl. Certificates in a Secret read without a reveal | Not checked | Not checked | ConfigMap entry editor; Secret editing not checked | Not checked | Base64 by hand — the **top-reacted open issue** in the repo asks for decoded editing ([#1017](https://github.com/derailed/k9s/issues/1017), 45 reactions; [#4080](https://github.com/derailed/k9s/issues/4080)) | Not checked | Not checked |
| **Scale / restart / delete — one or many** | **3** each; **multi-select** with bulk delete and bulk rollout restart; one-object actions disabled with several selected | **3**, no bulk ([#3771](https://github.com/lensapp/lens/issues/3771)) | **3**, no bulk | **3**; multi-select scale; delete with `--cascade=orphan` (1.21.1) | **3**; bulk delete/restart; Job suspend/resume (v0.46) | **2**; `Space` marks rows; select-all is an open ask ([#4247](https://github.com/derailed/k9s/issues/4247)) | **3** | Not checked |
| **Guard against acting on the wrong cluster** | **Partial.** Environment colours per context in the switcher and tabs; mutating actions arm a confirm strip that names the cluster; production deletes always ask. No read-only or protected context | Not checked | Not checked | **Change Protection** (1.22.0): a context set Protected or Read-only blocks cluster-changing actions until unlocked; per-context colour, icon, tags, aliases | Not checked | `--readonly` flag (a bypass bug: [#4293](https://github.com/derailed/k9s/issues/4293)) | Not checked | Not checked. Spinoza, another newcomer, leads with typed confirmations ([review](https://alexandre-vazquez.com/kubernetes-desktop-clients-2026/)) |
| **Node maintenance** (cordon, drain) | **3**: row action; drain is an in-app eviction loop with a plan table, stoppable; node shell in your own terminal | **3**, shells out to `kubectl` | **3** via extension | **3**; drain no longer freezes the app, shows progress with wait/cancel (1.21.3) | **3**, backend job | **2**: `u`, `r` | **3** | Not checked |
| **Cluster capacity and usage, no Prometheus** | **Yes, partial**: CPU/Mem columns and sparklines from `metrics.k8s.io`; a capacity strip above Nodes (count, ready, CPU and memory used and requested). The rest is [#308](https://github.com/Shman4ik/kubeNimbus/issues/308) | Free tier lists "metrics"; Prometheus/VictoriaMetrics auto-detected (2026.9.1). **Cost monitor per namespace is Plus (paid)** | **Prometheus-gated**; still its top-reacted issues | Yes, metrics-server or Prometheus | Yes | `:pulses` | **Metrics Viewer** (v1.9.0-beta.21, pre-release) | Not checked |
| **Understand permissions** | **2–3**: access review from the palette, binding provenance, who-can scan, "Signed in as" (who am I) | Not found | Not found | Not found | ServiceAccount page lists bindings (v0.44) | Not checked | Not found | "Clear RBAC warnings" when it cannot see something ([review](https://alexandre-vazquez.com/kubernetes-desktop-clients-2026/)) |
| **GitOps state** | **1–2**: Applications mode; live Argo CD dashboard, also across the fleet; sync (prune asks first), refresh, terminate sync; ApplicationSet and AppProject panes. **No Flux, no Argo Rollouts** | **1–2**, Argo CD and Flux, plus Argo Rollouts (2026.11.1) — **all Plus (paid)** | Not found | **1–2**, Flux and Argo; Argo sync with optional Prune (1.21.5) | Plugins; an Argo CD plugin is WIP ([#5260](https://github.com/kubernetes-sigs/headlamp/issues/5260)) | Plugins | Crossplane managed-resource diff (v1.5.0) | Auto-detects Argo CD and Flux, sync state and drift |
| **Helm releases** | **1–2**, read-only by decision: values, manifest, notes, revision history. No revision diff | Yes | Yes (bundles Helm) | **Upgrade (`U`) and Rollback (`R`)** in the background, rollback modal compares values (1.21.5); uninstall in the background (1.22.2) | Read + rollback/upgrade; failed-release bugs ([#8128](https://github.com/kubernetes-sigs/headlamp/issues/8128)) | `:helm` incl. rollback; downloads every revision on refresh ([#4375](https://github.com/derailed/k9s/issues/4375)) | Not found | Helm management with revision diffs |
| **Browse CRDs with their own columns** | **1–2**, discovery-driven, printer columns honoured | Yes | Yes; v2.0.0 lists custom resources even without CRD read access, from discovery | Yes; VPA, MutatingAdmissionPolicy, CSRs first-class (1.21.3–1.22.2) | Yes; DRA Devices (v0.46) | Yes | Yes | Not checked |
| **Find anything fast** (palette, search, keys) | Ctrl/Cmd+K palette, Ctrl/Cmd+P cluster switcher, `/` row search, k9s-style row letters | Hotbar, search; **recent and favourite searches** on every list (2026.11.1, free) | Search now ignores dashes/underscores (v2.0.0) | Palette with app actions; `G`-then-key jumps; regex filter in `/…/` (1.21.3–1.22.0) | Search | Native | Not found | Not checked |
| **Several clusters at once** | Tabs + aggregated fleet lists | One cluster per view; **Lens Studio** split view and tabs in their own window — **Plus (paid)** (2026.10.2) | One cluster per view | "As if it was one big cluster"; Shift+click opens a new window | Multi-cluster in core | One context at a time | Multi-cluster, multi-window docking | Fleet views in the paid Cloud |
| **Talk to the cluster through an AI agent** (MCP) | **No**, and no AI feature (see the deep-theme note in the 2026-11-14 research) | **Built-in MCP server, ~90 tools**, changes open in Lens for review — **Plus (paid)** (2026.11.1) | No; a third-party "freelens-for-claude" extension exists ([#2705](https://github.com/freelensapp/freelens/issues/2705)) | No AI listed | No | No | Optional MCP server; a Host/Origin validation hole fixed in v1.6.1 | Built-in MCP server is its headline |
| **Install and update** | Windows through the **Microsoft Store** only (also `winget --source msstore`); unsigned macOS and Linux downloads (`.dmg`, `.deb`, `.AppImage` with zsync, `.tar.gz`), no in-app update by decision | In-app update | Flatpak; auto-update an open ask ([#552](https://github.com/freelensapp/freelens/issues/552)); v2.0.0 needs macOS 13+ | In-app update; ~30% smaller downloads (1.21.6: 11.5 MB on Windows) | Electron desktop | Package managers | Signed, Velopack auto-update, a new Update Available view (v1.8.0) | Single ~30 MB binary or Helm in-cluster |
| **Cost, licence, telemetry** | **Free, MIT, no telemetry** | Personal free; **organisations above $10M revenue or funding must pay**; Plus $25–30/month, Pro $25–30/seat, Enterprise $50–60/seat ([pricing](https://lenshq.io/pricing)) | Free, MIT | **Free up to 5 nodes per cluster, every feature**; Personal $7/month, Team $5/seat/month ([pricing](https://aptakube.com/pricing)) | Free, Apache-2.0 | Free, Apache-2.0 | Free, MIT, telemetry on by default (September evidence, not re-checked) | OSS Apache-2.0; Cloud $99/cluster/month |
| **Stack / startup / memory** | NativeAOT, ~156 ms to first window (measured) | Electron; "more than twice as fast" start in 2026.11.1, no number given | Electron; v2.0.0 moves to Vite and React 19; 199 MB AppImage | Tauri; ~300 MB PSS, lightest of six tested ([review](https://alexandre-vazquez.com/kubernetes-desktop-clients-2026/)) | Electron desktop | TUI | **ReadyToRun, not NativeAOT** (`KubeUI.Desktop.csproj` on 2026-11-14) | Go; ~610 MB PSS, FreeLens level ([review](https://alexandre-vazquez.com/kubernetes-desktop-clients-2026/)) |

## Change log

- **2026-09-22 (v0.4.0)** — seeded from `docs/research/` (August 2026) and updated with
  the delta since 2026-08-15: Aptakube 1.19.4–1.20.5, Headlamp v0.45.0, Lens 2026.8/2026.9,
  KubeUI v1.1.0–v1.2.0; FreeLens and k9s have not released since July and June. Two rows
  are new with this survey's deep theme: *rollout history / rollback* and *what changed
  recently*. Rows other than triage, change history, logs, GitOps, palette and install
  carry August evidence that was not re-checked.
- **2026-11-14 (after 1.1.0)** — the kubeNimbus column brought up to 1.1.0 from
  `CHANGELOG.md` 0.5.0–1.1.0 (Applications mode, Unhealthy only, multi-select and bulk
  actions, Service port-forward and the forward list, capacity strip, who am I, live and
  fleet Argo CD, open/new YAML, exec in your own terminal, debug containers, JSON lines and
  Clear in logs). Competitor delta since 2026-09-22: Lens 2026.9.1–2026.11.1 and its current
  tiers, FreeLens v2.0.0, Aptakube 1.21.1–1.22.3 and its new free tier, Headlamp v0.46.0,
  KubeUI v1.3.0–v1.8.1 and the v1.9.0 betas; k9s has still not released since June. Radar
  added as a column. Three rows are new: *edit a Secret's values*, *guard against acting
  on the wrong cluster*, *talk to the cluster through an AI agent*. Rows "find why one pod
  is broken" and "browse CRDs" for Lens and Headlamp carry August evidence.
- **2026-12-06 (delta since 2026-11-14, partial; not re-verified in the rows above)** —
  FreeLens [v2.1.0](https://github.com/freelensapp/freelens/releases/tag/v2.1.0) (2026-11-21):
  combined logs per workload, ephemeral-container Debug, Secret certificate details, copy
  buttons for values, themes, cluster icon label/colour, Helm releases read from the API,
  Google Managed Prometheus metrics. Aptakube
  [1.23.0/1.23.1](https://github.com/aptakube/aptakube/releases) (2026-11-18/26): Files tab
  (browse, preview, tail-follow, tar download of a container's files), Workspaces (a saved set of
  contexts connected at once), requests/limits columns, Windows ARM64. KubeUI
  [v1.9.0](https://github.com/IvanJosipovic/KubeUI/releases) (2026-12-02). Kunobi 2.0.0-rc.16
  to rc.20 (pre-releases, November). Headlamp: no release after v0.46.0 (2026-10-15); k9s none
  after v0.51.0. Lens not re-checked. Pod file browser is the first job where two competitors
  now ship it (kubeNimbus: [#205](https://github.com/Shman4ik/kubeNimbus/issues/205), open).

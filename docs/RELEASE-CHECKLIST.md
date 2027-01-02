# Release checklist

The list to walk before every public release, kept current as releases teach us
things. [`PRE-LAUNCH-CHECKLIST.md`](PRE-LAUNCH-CHECKLIST.md) was the one-time list for
going public; this one is for every release after it. It is adapted from pgNimbus's
`docs/RELEASE-CHECKLIST.md`, and the two should keep the same shape so that someone who
releases both walks one list twice rather than two lists.

How to use it: copy the checkbox sections into the release PR description (or tick them
in a scratch copy), walk them top to bottom, and add a row to the
[release log](#release-log) at the end. When a release finds something this list would
have caught earlier, change the list in the same PR. A step that nobody can do in the
time a release allows gets automated or deleted, not skipped silently.

How it relates to the release train: `/release-train`'s HARDEN phase already runs most
of section 2 (the regression sweep and the performance gate) on the train branch, and
its RELEASE phase does section 5. What the train cannot do from a cloud session is
section 3, the manual pass on a real window against a real cluster. So a train release
walks sections 1, 3, 4 and 6 here and points at the train's `verification.md` for the
rest; a release cut by hand, outside a train, walks all of it.

Most of the manual pass can be handed to Claude Code: "go through
docs/RELEASE-CHECKLIST.md for vX.Y.Z". The scripted steps (test runs, the hygiene
sweep, release-note drafting) suit a Sonnet subagent; the click-through suits `kn-qa`,
run inside the owner's Hyper-V QA VM and never on the owner's own desktop, for the checks
that have a plain expected state, and a model that can look at the
window for everything that needs visual judgement.

---

## 1. Scope and version

- [ ] `git fetch --all --prune`, then `git log --oneline <last-tag>..origin/main`.
      Nothing half-merged: a bundle or a train is either all in or all out, and no
      open PR is something this release's notes already describe.
- [ ] **Every `## [X.Y.Z]` heading in `CHANGELOG.md` has a tag.** A section that was
      written and never tagged is a release nobody received. 0.5.0 is the case that
      put this line here: its section, its `VersionPrefix` bump and its release PR
      (#98) all merged on 2026-09-26, and no `v0.5.0` tag was ever pushed, so the
      Applications mode sat on `main` unreleased. Check with
      `git tag -l "v*"` against `grep "^## \[" CHANGELOG.md`. An untagged section is
      folded into this release's section, not tagged after the fact from a later
      commit, because its binary would carry changes the section does not list.
- [ ] Pick the version. A new user-visible feature is a minor bump, fixes only a
      patch bump. The version is written in **one** place, `<VersionPrefix>` in
      `Directory.Build.props`; bump it in the release PR. A tagged build overrides it
      with the tag, so the two cannot disagree in a shipped binary, but a local
      publish uses the checked-in value, which is why it has to be bumped anyway.
- [ ] Rename `## [Unreleased]` to `## [X.Y.Z] - YYYY-MM-DD`, open a fresh empty
      `Unreleased` above it, and update the link references at the bottom of the file
      (`[Unreleased]` compares from the new tag; add a line for the new version). The
      release workflow lifts this section verbatim as the release body, so it is the
      release notes.
- [ ] Rewrite the section for users: grouped Added / Changed / Fixed, outcomes rather
      than implementation, and nothing about CI, agents or the build. Run it through
      the `humanizer` skill (no em or en dashes). Check the standing "Known
      limitations" list at the end of the file is still true.

## 2. Automated gates

- [ ] The release PR's `Build & test` is green, and so are `XAML smoke test` and
      `NativeAOT publish (linux-x64)`, which run on it but do not hold the merge:
      `gh pr checks <n>`. There is no CI run on `main` itself (see the `release`
      skill), so the release PR is where two PRs that each passed alone are first
      built together.
- [ ] No open bug that is a crash, data loss, broken install, an unintended write to
      a cluster, or a security issue: `gh issue list --state open`. Triage anything
      new since the last release.
- [ ] CodeQL is green on this `main`: `gh workflow run codeql.yml` (its schedule is monthly).
- [ ] No open security alerts: Dependabot
      (`gh api repos/Shman4ik/kubeNimbus/dependabot/alerts?state=open`) and secret
      scanning. No pending Dependabot PR marked as a security update. `NuGetAudit`
      already fails the build on a moderate or worse advisory.
- [ ] Both test suites pass **against a live cluster**, with the cluster-gated tests
      run and not skipped:
      ```powershell
      ./scripts/sandbox-up.ps1 -Recreate            # or -Wsl, see "The stand" below
      $env:KUBENIMBUS_TEST_KUBECONFIG = "$PWD/.sandbox/kubeconfig.yaml"
      ./scripts/test.ps1
      ```
      `scripts/test.ps1` rather than `dotnet test --project`, which on the local
      preview SDK reports "Zero tests ran" (see CLAUDE.md). Read the summary's
      **skipped** count: with the sandbox up, a skipped live test is a test that
      did not run, and each skip names its reason. A release that could not run
      them says so in its log row.
- [ ] The NativeAOT publish emits no warnings beyond the known DataGrid pair
      (IL2104/IL3053), and `dotnet build KubeNimbus.slnx` adds none of our own.
- [ ] The screenshot harness renders every scenario, including the `ux-` checks:
      `dotnet run --project tools/Screenshot -- <scratch>`. It is CI's XAML smoke
      test; locally it is also where the published screenshots come from (section 4).
- [ ] `docs/keyboard-shortcuts.md` is current: `ShortcutDocsTests` passes, which it
      did in the suite run above.
- [ ] The privacy claim in `SECURITY.md` still holds: the app connects to nothing but
      the API servers of the contexts you open (and a `proxy-url` they name).
      `grep -rnE "new HttpClient|WebRequest|HttpClientHandler|SocketsHttpHandler" --include=*.cs src`
      finds only comments and `KubeconfigProxy.cs`; any new hit is read before it
      ships. (The build itself sends Avalonia's build-time telemetry, see
      [known caveats](#known-caveats); that is not the app.)
- [ ] `PRIVACY.md` is still true of this build, because it is the page the Store
      listing links to. `grep -rn "Process.Start" --include=*.cs src` lists every
      address the app hands to a browser, and each one is named in the policy. The
      policy's table of stored files matches what `AppSettings`, `WorkspaceSettings`,
      `DiscoveryCache` and `TerminalLauncher` actually write.
- [ ] Performance: time to first frame and executable size against the last
      release's figures. `--smoke-test` 3×, median; more than 10% worse on either is
      explained in the release notes or fixed. The README says "opens in ~150 ms"
      and "~62 MB payload", so both have to stay true.

## 3. Manual pass on the shipping build

Test the NativeAOT publish, not a Debug build: trimming and AOT fail in ways the JIT
never shows (a reflection binding, a sync-over-async wait on the UI thread that only
NativeAOT's STA wait turns into a hang, an `avares://` resource).

- [ ] Publish it (from PowerShell; Git Bash fails at link on `vswhere.exe`):
      ```powershell
      $env:PATH = "C:\Program Files (x86)\Microsoft Visual Studio\Installer;" + $env:PATH
      dotnet publish src/KubeNimbus.App -c Release -r win-x64 -p:PublishAot=true -o publish/app
      publish/app/kubeNimbus.exe --smoke-test
      publish/app/kubeNimbus.exe --smoke-test=unreachable-cluster
      ```
      If `link.exe` is not found either, run it from a VC dev prompt as CLAUDE.md
      describes. Run both launch checks in a shell where `KUBENIMBUS_PROFILE_DIR` and
      `KUBECONFIG` are **not** set: the profile override narrows the kubeconfig search
      to `$KUBECONFIG`, which hides the kubeconfig the unreachable-cluster scenario
      seeds, and the check then fails with exit 67 on a binary that is fine (0.5.0's
      pass hit exactly this). Check `$LASTEXITCODE` through `Start-Process -Wait -PassThru`, not
      the call operator: the exe is a GUI-subsystem program and PowerShell does not
      wait for it.
- [ ] Run it on an **isolated profile**, never on your own:
      ```powershell
      $env:KUBENIMBUS_PROFILE_DIR = "$env:TEMP\kubenimbus-release"
      $env:KUBECONFIG = "$PWD\.sandbox\kubeconfig.yaml"
      publish/app/kubeNimbus.exe
      ```
      The profile directory takes the settings and the workspace, and the kubeconfig
      search is narrowed to `$KUBECONFIG` alone, so your own tabs and contexts never
      appear and a Delete or a Drain in the pass cannot land on a real cluster. The
      discovery cache still goes to `%LocalAppData%\kubeNimbus`; that is harmless.
      Delete the profile directory between runs that need a first launch.

**The stand.** The sandbox from `scripts/sandbox-up.ps1` is single-node k3s with the
demo manifests applied: `demo-shop`, `demo-data`, `demo-batch`, a `demo-broken`
namespace of crash-looping, unpullable, unschedulable and never-ready pods, three CRDs
(two of them a `Widget`), RBAC subjects, a three-revision Helm release, and Argo CD's
CRDs with Applications but no controller (so a Sync is accepted and nothing syncs).
k3s ships metrics-server. It needs Docker: Docker Desktop, or Docker Engine inside a
WSL2 distro with `-Wsl`. `wslc` **cannot** run it, because it has no `--privileged`
and k3s dies with `failed to evacuate root cgroup: mkdir /sys/fs/cgroup/init:
read-only file system`. For the fleet check (flow 20) bring up a second one with
`-Name kubenimbus-sandbox-2 -Port 6551 -Kubeconfig .sandbox/kubeconfig-2.yaml` and put
both files in `$KUBECONFIG`.

Walk each flow; the expected result is what "pass" means. Mutations happen in the
`demo-*` namespaces, which the next `sandbox-up.ps1` re-applies.

| # | Flow | Pass when |
|---|------|-----------|
| 1 | First launch with `KUBECONFIG` set to a missing file and a fresh profile | The empty state names every path it searched, Rescan is enabled, and "Explore demo cluster" opens a tab reading `Demo cluster` with the demo bar above the content |
| 2 | Demo cluster: open a pod's logs, Exec, and Edit YAML | Logs stream from the canned set; Exec and Apply say in place that they need a real cluster, and their commands are disabled |
| 3 | First launch against the sandbox | The kubeconfig's `current-context` opens on **Applications**, loading says what it is waiting for, and the `demo-broken` apps sort first with a one-line reason each |
| 4 | Enter on a crash-looping application | The page shows findings with the field each was read from, pods, linked Services and ConfigMaps, the timeline, and logs opened on the last run ending with its exit code |
| 5 | Restart and Sync on the application page | Restart arms the confirm strip and does nothing until confirmed, then rolls the pods; Sync fires on its click (UI rule 17, 2026-10-07) and is accepted by Argo, while Sync with prune and Terminate sync ask |
| 6 | Ctrl+Shift+R to Resources; sidebar filter `svc`, then `widget` | The mode switch is remembered on relaunch; `svc` finds Services, `widget` shows both groups' Widgets |
| 7 | Pods in all namespaces: Ctrl+F `api`, then the Unhealthy only chip (Ctrl+Z) | The list narrows by name and namespace, never by status; each narrowing that matches nothing has its own empty state naming the query |
| 8 | Namespace picker (Ctrl+Shift+N): type part of a name, Enter | Filters as you type, commits only on Enter, and the namespace shows first in Recent next time |
| 9 | L on a running pod, Shift+L, Esc | Logs follow; Shift+L opens them maximized; Esc returns to the split without leaving the list |
| 10 | Log search: a regex (Alt+R), `!healthz`, Levels, Alt+↑ | Matches highlight with "n of m", the exclusion says how many lines it hid, Levels keeps unleveled lines, Alt+↑ jumps to the latest error |
| 11 | P on a crash-looping pod | The previous run's log, ending where it exited; not a live follow |
| 12 | L on a Deployment, and Ctrl+Shift+L | One merged stream from every pod with a pod column; the palette lists the namespace's pods and workloads under `logs ` |
| 13 | S on a pod: `ls`, Tab, Ctrl+C on `sleep 100`, Ctrl+Shift+C/V | Output renders with colour, Tab completes, Ctrl+C interrupts, the clipboard pair copies and pastes |
| 14 | F on the `demo-shop` web pod, then open `http://localhost:<port>` | The pane reads local to pod, the page loads, Start and Stop are one slot |
| 15 | E on a ConfigMap: change a value, Apply | The dry-run preview shows the diff before anything is written; Apply writes it and the list updates live |
| 16 | E on a Secret: Reveal values | Values stay masked until Reveal; a TLS Secret shows its certificate's subject and expiry without a Reveal |
| 17 | S (scale) and R (rollout restart) on a Deployment, then Delete on a pod | Each arms the strip naming the object; after confirming, replicas change, pods roll, the pod is replaced |
| 18 | Nodes: open the node, Cordon, Uncordon, Drain | Detail shows allocatable and usage; cordon and uncordon flip the row; Drain shows its eviction plan and is **cancelled**, never run (it would evict CoreDNS) |
| 19 | CronJobs in `demo-batch`: Run now, Suspend, Resume | A Job appears and its pods open; Suspend and Resume flip the column |
| 20 | Fleet: two sandboxes connected, toggle the fleet view | One list with a Cluster column; each cluster's rows update from its own watch |
| 21 | Services in `demo-broken`, an Ingress, a NetworkPolicy | The typo'd selector, the not-ready endpoint and the ExternalName each read as their own sentence; the default deny reads as denying every pod |
| 22 | Events, Widgets (CRD printer columns), Helm, Argo, Access review | Events newest first with Last seen; the Widget columns and the no-columns CRD; the Helm release's three revisions; Argo sync and health pills; "who can" lists the RoleBinding-bound ClusterRole |
| 23 | Ctrl+P switcher, a second tab, drag to reorder, Ctrl+2, then quit and relaunch | Tabs reopen in order, each on the kind and namespace it showed, the front tab in front |
| 24 | Kubeconfig with a context pointed at `https://127.0.0.1:1` | The content area shows the failure view with the step and cause, not a blank list or a status-bar line |
| 25 | Preferences, theme toggle, F1, About, the ☰ menu | Both themes readable, every overlay closes on Esc and on the scrim, the ☰ tail is Preferences / Keyboard shortcuts / About |
| 26 | Every documented chord in F1 (`docs/keyboard-shortcuts.md`) | Each one does what the sheet says |
| 27 | **The round trip, as the editor does it**: open an existing object from the list (E) and change one value without retyping the manifest, for a ConfigMap, a Deployment and a Widget; preview, Apply, then reload and Force apply | The object opens with the server's own fields in it (`managedFields`, `uid`, `status`) and each of the three paths still goes through; the list shows the new value. Flow 15 is the ConfigMap half of this. Apply on an opened object was broken in 0.5.0 and nothing caught it, because the live tests only ever applied manifests they had written themselves, and those never carry the server's own fields. A pass that applies text it typed is not this check. `ApplyLiveTests.An_object_read_back_from_the_server_can_be_previewed_applied_and_force_applied` is its automated half |
| 28 | Preferences, Appearance: Interface font System, then Inter; Code font (pick an installed one, then back to the built-in one) | Every open view changes at once, the log, YAML and exec panes included. **On a Mac**, System is San Francisco (a Finder window beside it has the same letters) and its spacing at 13px is neither cramped nor loose (`NimbusFonts.MacSystemLetterSpacing`); the CPU and memory columns' digits stay one per column. Code text is JetBrains Mono and `->>` stays three characters. `FontChecks` (`ux-font-settings`) is the automated half; how San Francisco looks is the part only a Mac shows |

Driving it with Claude Code (inside the QA VM only, where `KUBENIMBUS_QA_VM=1`; the
scripts refuse elsewhere): `scripts/qa-app.ps1` and `kn-qa` do the same isolation for
a Debug build and are the cheap way through the flows with a plain expected state; the
AOT build is then driven by hand or with computer-use for the rest. With computer-use,
grant the exe by its **full path**, type in chunks of 15 characters or fewer (longer
strings go through the clipboard and skip completion triggers), and read small UI by
capturing the window region rather than the downscaled screenshot. **Don't report a
chord as broken on the strength of one input tool.** On 2026-09-28 pgNimbus's Ctrl+,
"did nothing" through computer-use (which cannot send it) and through `SendKeys`
(whose Ctrl never reaches Avalonia), yet opened Preferences at once when sent as real
`keybd_event` key presses. Check a failing chord that way, or by hand, before it goes
in the log. Escape sent by computer-use does not reach the app either; the harness's
`ux-` checks cover Esc.

## 4. Published media

- [ ] Screenshots: UI design rule 21 says a PR that changes a surface re-renders its
      screenshots in the same PR, so this is a check, not a job. Render the harness on
      **Windows** and compare against `design/screenshots/` and
      `design/store/screenshots/`; each directory's README maps files to scenarios and
      themes. Anything that drifted is re-rendered and committed in the release PR.
- [ ] README: the screenshots it shows, the install instructions for each channel,
      and the limitations it states are still true of this release.
- [ ] Landing page (<https://shman4ik.github.io/kubeNimbus/>): `website/index.html` names
      the release in its top line and repeats the install notes and limits, so update it
      in the release PR. After that PR merges, publish it from `main` with
      `scripts/website/publish-site.sh`, which copies the page and its images from
      `design/` to the root of the `gh-pages` branch. Publishing is manual.
- [ ] Microsoft Store listing text. The source is
      `design/store/listing/store-listing.md`; update its "What's new in this version"
      for this release and paste the changed fields into Partner Center, which is where
      the listing actually lives. "What's new" is English only. If the description, short
      description, features or search terms changed, update the six translations beside it
      (`store-listing.<lang>.md`) and paste them into their languages too. Check that the
      privacy policy URL in the listing opens the policy.
- [ ] Microsoft Store trailer and hero art: check the media in `design/store/`
      against the surfaces this release shows, rebuild when needed, and upload
      the MP4, thumbnail and 16:9 hero as separate fields. The sources, format
      checks and upload order are in `design/store/README.md`.

## 5. Ship

- [ ] Merge the release PR, then tag its merge commit and push the tag. Tags are
      immutable (the `Release tags` ruleset), so a wrong one cannot be undone: take the
      SHA from `gh pr view <n> --json mergeCommit`, check it is `origin/main` after a
      fetch, and do not tag an `origin/main` read before the merge landed (v0.5.0 once was):
      ```bash
      git tag -a vX.Y.Z <sha> -m "kubeNimbus vX.Y.Z"
      git push origin vX.Y.Z
      ```
- [ ] Watch `release.yml` (`gh run watch`). Every RID's binary is launched before it
      is archived (win-x64 is launched and packed as the MSIX, never archived), and every
      package (`.dmg`, `.deb`, `.AppImage`) is installed and launched through its own path, so a red smoke step is a real
      failure. A red leg is fixed forward as a patch release; the tag is never moved.
- [ ] The release page: the body is the CHANGELOG section plus the footer (Windows
      through the Store and winget, the macOS quarantine workaround), `SHA256SUMS.txt`
      is attached, no Windows file (`.zip`, `.msix`, `.msi`, `.exe`) is attached, each `.AppImage` (named `-x86_64` / `-aarch64`, no
      "linux") has its `.zsync` beside it and in `SHA256SUMS.txt`, no `.msix`, `.msi` or `.wixpdb` is attached, and the release
      carries the **Latest** label (a plain `vX.Y.Z` tag does; only a suffixed tag is
      a pre-release).
- [ ] Download one asset and check both the release attestation and the build
      provenance: `gh release verify-asset vX.Y.Z <file> --repo Shman4ik/kubeNimbus`
      and `gh attestation verify <file> --repo Shman4ik/kubeNimbus`.
- [ ] Microsoft Store: download the `windows-msix` artifact from the release run (kept
      14 days), upload it in Partner Center → kubeNimbus → Packages, and submit.
      The package identity is never edited to make an upload pass. Submit only once
      `PRIVACY.md` is on `main`: the listing's privacy URL points at it there, and 0.4.0's
      submission failed certification (policy 10.5.1) for want of a real policy.

## 6. After

- [ ] Install from the channels a user would: the Store update once certified (or
      `winget upgrade --id 9MZ3C28M65PB --source msstore`), and a macOS or Linux package
      from the release page. Launch each and check About shows the new version.
- [ ] If this release came from a train, `/release-train`'s RECORD step moves
      `TRAIN.md` into `docs/product-loop/history/`. Either way, record the pass in
      `docs/status-history.md` if it found anything worth keeping.
- [ ] Clean up merged branches and worktrees (global CLAUDE.md "Git housekeeping"),
      including `claude/*` and `train/*` branches the release merged.
- [ ] Add the release to the log below with anything the pass found.

---

## Known caveats

Things that are true, known, and not release blockers. Keep them honest; they are what
gets asked in a launch thread.

- **Build-time telemetry.** Building from source pulls in `Avalonia.BuildServices`,
  which reports anonymous build statistics to Avalonia at compile time. It does not
  run in the shipped app, which still makes no network connection except to the API
  servers of the clusters you open. pgNimbus's publish log states that an opt-out
  needs a paid Avalonia tier.
- **Unsigned direct downloads.** The Linux packages are unsigned and the `.dmg` is ad-hoc
  signed, so macOS quarantines the app; no certificate is bought (2026-10-24). Windows
  has no direct download: it ships only through the Store, whose package Microsoft signs.
- **macOS and Linux get less hands-on testing than Windows.** Every RID is launched in
  CI, but the manual pass above runs on Windows.
- **The sandbox needs Docker.** On a machine with only `wslc`, the live tests skip and
  the manual pass has no cluster; the release log row says so.

## Release log

| Version | Date | Pass by | What the pass found |
|---------|------|---------|---------------------|
| 0.5.0 | 2026-09-29 | Claude Code (Opus 5.5) + `kn-qa` | Folded the untagged 0.5.0 section and everything since into one release. Live suites green on the sandbox (Core 706, App 444; one Events test skips on a fresh cluster until the scheduler has written a series event). win-x64 first frame 357 ms median against 0.4.0's 374 ms, exe 61.6 MB against 59.0 MB. The unreachable-cluster launch check fails with exit 67 when the isolated-profile variables are set, now noted in section 3. A full harness run leaks the Config section's expansion into later scenarios; single-scenario renders match the published images. Store resubmission waits on `PRIVACY.md` reaching `main` (0.4.0 failed 10.5.1). Manual pass: the scripted flows on the AOT build by `kn-qa`; fleet (20) and the visual-judgement flows not walked. |
| 0.5.1 pre-release pass | 2026-10-01 | Claude Code (Sonnet 5.5) + `kn-qa` | **Blocker found and fixed: Apply on an object opened in the YAML editor was refused with `metadata.managedFields must be nil`** (preview, apply and force-apply alike), because the editor sends the server's own object back and every live test applied a manifest it had written itself; section 3 now has a round-trip row (27) for it. Also: Ctrl+S was on the F1 sheet with nothing bound to it (now bound, `ux-yaml-apply-key`); the preferences Theme drop-down went stale if the theme was toggled while the page was open; Windows UI Automation failed on the first application page opened in a session (the hidden `PageHost`); icon buttons, sidebar and Applications rows, preferences switches and the palette had no accessible names (names now come from tooltips, `AutomationChecks` gates it). Not defects: Alt+R is swallowed system-wide by another program on the test machine (a WinForms probe never received it; Alt+C and Alt+P arrive; the harness check passes), Ctrl+Z in the list's search box is that box's Undo (sheet wording fixed), CPU/Memory read dashes for at most one poll interval after a list opens (2 s to 12 s measured, ENG-55). Gates: Core 721/721 and App 464/464 against the live sandbox with 0 skipped (`Everything_already_queued_arrives_as_one_batch_in_order` failed 4 runs in 4 while the machine was busy with other work, on the baseline commit too, and passed on a quiet run); harness 356 PNGs and `--stress` green; NativeAOT win-x64 with only the DataGrid IL2104/IL3053 pair, both launch checks exit 0, exe 61.8 MB against 61.8 MB for the baseline commit, `--smoke-test` wall time median 452 to 457 ms baseline and 421 to 476 ms new when measured with `Start-Process -Wait` (no regression; the 357 ms of the 0.5.0 row is a different measurement). Manual pass on the AOT build by `kn-qa` plus by hand: flows 1, 4, 15, 16 (no TLS Secret in `demo-shop`, so the certificate half is unverified), 20 (two sandboxes: one list with a Cluster column, a delete on cluster 2 replaced only its own row), 24, 25, 26 (27 chords pass, Ctrl+S fixed, Ctrl+R, Ctrl+Shift+C and the Alt+Up/Down jump unobservable in the fixture) and the new 27. Not walked end to end: flows 2, 3, 5 to 9, 11 to 14, 17 to 19 and 21 to 23 (their chords were pressed under 26; flow 10 was walked, with Alt+R excluded). |
| 0.6.0 | 2026-10-04 | Claude Code (Sonnet 5.5) + `kn-qa` | Replaces the stale release PR #129 (it conflicted after the capsule, font and Windows zip work); the section now covers everything on `main` since 0.5.0. Live suites green on a fresh sandbox (Core 765/766 with the one known fresh-cluster Events skip, App 475/475). Harness 366 PNGs with every `ux-` check (0 dead tooltips, 0 unnamed controls, 0 font failures) and `--stress` green. NativeAOT win-x64 exe 62.4 MB against 61.8 MB for 0.5.1's pass, both launch checks exit 0, `--smoke-test` wall time 422 to 512 ms (median 438). Privacy greps unchanged: the only `HttpClient` is `KubeconfigProxy.cs`, `Process.Start` only opens addresses the policy names. No open issues, Dependabot or secret-scanning alerts. **Published screenshots had drifted**: 9 of the 10 README images were stale against the current look and Segoe UI, so all 10 and the 8 Store images are re-rendered on Windows in this PR. In the 1280×800 Applications hero the last row is clipped under a scroll bar with the system font (rows are taller than in the Inter render). Manual pass on the AOT build by `kn-qa` (flows 3 to 9, 17 to 19, 21, 22, 24, 25): no failures. Chords sent as keys (Ctrl+Shift+R, L, Shift+L, S, R) did nothing through UI Automation, so those gestures went through the menus and buttons and are not verified as keys; the mode being remembered across a relaunch was not checked (`workspace.json` held `ShellMode: Resources`); flow 6's and 9's other steps pass. Node cordon lasted about 40 s, not 1 s. Not walked: 1, 2, 10 to 16, 20, 23, 26 to 28 and the visual-judgement checks. |
| 0.7.0 | 2026-10-11 | Claude Code (Opus 5.5) + `kn-qa` in the QA VM | **Tagged `v0.7.0` on `c4ef788` (the merge of #322) on 2026-10-11, and the GitHub release published the same day.** The Microsoft Store certified it: Partner Center showed the product "In Microsoft Store" with Submission 7 live on 2026-10-12. **The QA VM run (2026-10-11, `main` at `6f71dd1`) gave 73 PASS, 5 FAIL and 32 UNSURE;** its report is the last comment on #259. The five failures were C-2 (a vertical wheel does not scroll the dock tab strip, #313), G-5 (`qa-ui.ps1` refused a click on a menu hanging below the window, a tooling failure), G-13 (a gated pod that starts is never picked up, #184), P-4c (a widened CRD column not kept; the drag was injected with `mouse_event`, so a human re-test is worthwhile) and M-4 (the capacity strip said "no node has reported usage yet" under a 403 on node metrics, a verdict the app did not have). **M-4 was fixed before the tag, by #322**; the other four shipped as they were, and the train that followed (#327) closed C-2 (#313) and G-13 (#184); G-5 was a failure of the QA tooling, not of the app, and #323 fixed it in `qa-ui.ps1` (the click point is now judged with `WindowFromPoint`); P-4c stays open on #167, waiting for a re-test with a human drag. Of the 32 UNSURE, most could not be decided in the VM (no Argo sandbox for batch A, 100 % scaling and one monitor for batch W, a dropped connection or a drain not allowed on the shared sandbox, judgement of a ring or a baseline from text). The section covers everything on `main` since 0.6.0: the security audit (blocks 1 to 6), wave 1 and wave 2 of the backlog sweep (#259). Release branch, before CI: `dotnet build KubeNimbus.slnx` clean apart from one CA1849 warning in `PortForwardRegistryTests` that is already on `main`; `scripts/test.ps1` against the sandbox gave Core 1062 total, 1053 passed, 8 skipped (the two file-mode tests and the six Argo live tests, for want of `.sandbox/argo-kubeconfig.yaml`; they passed against Argo CD v3.5.4 in #302) and 1 failed (`WorkloadLogsLiveTests.A_rollout_restart_reads_as_one_stream_across_old_and_new_pods`, which passed alone straight after; still intermittent after #279, see #311), and App 671 of 671. Published screenshots: seven re-rendered on Windows, the Age column having moved with the clock and nothing else. Not recorded by anyone: the NativeAOT exe size and first-frame figures of the tagged build (the only startup figure is #304's 347 ms median and 374 ms p90 at `f9b118f`, before the release PR), the privacy greps, and the open-issue and alert sweep. |
| 0.8.0 | 2026-10-19 | Claude Code (Sonnet 5.5), on a Mac | Covers everything on `main` since 0.7.0: the 2026-10 backlog bundles, the macOS 1.0 work (#392–#399) and the Avalonia 12.1.4, SvcSystems.UI.Terminal 2.3.0 and KubernetesClient.Aot 21.0.8 bumps (19.0.2 to 21.0.8, two majors). `dotnet build KubeNimbus.slnx` clean apart from one CA1849 warning already on `main`. **Live suites against a fresh k3s sandbox** (`sandbox-up.sh`, no Argo sandbox): four runs of `./scripts/test.sh`; three gave Core 1091 total, 0 failed, 12 skipped (nine Argo, three cert-manager) and App 841 of 841; the first gave Core 1 failed of 1091 with 13 skipped, a test whose name was not captured, and did not repeat in the next three runs (the live rollout and gated-pod tests are known intermittent, #311). NativeAOT osx-arm64 publish: only the DataGrid IL2104/IL3053 pair, exe 55.7 MB, `--smoke-test` exit 0 (766 ms to the first frame, a cold run) and `--smoke-test=unreachable-cluster` exit 0. CI on the release PR: all 12 checks green. **Not run:** the Windows and Linux AOT exe figures, the privacy greps, the open-issue and alert sweep and the QA VM run; the Windows and Linux binaries are launched by `release.yml` itself. **Manual pass on macOS after the tag (2026-10-19, `main` at `523bc6e`, the osx-arm64 `.app` built from the release commit, isolated profile, the k3s sandbox, real HID input from a CGEvent tool; the launch and every action by Claude Code, not `kn-qa`).** Section 3's flows 1 to 19 and 21 to 25 and 27 (ConfigMap and Widget) and 28 passed, with no crash report on any of six quits. Not walked: 20 (no second sandbox), 26 beyond the chords it touches (Cmd+K, P, T, W, 1, 2, Shift+N, Shift+R, Shift+L, [, Delete, comma, F1), 27's Deployment, the Drain plan in 18 (the harness policy refused it, the node was cordoned and uncordoned), flow 10's Levels and Alt+Up, flow 16's TLS Secret and flow 22's access review. Findings: the log pane stayed off the tail after Shift+L then Esc (#403), the first click on Force apply did nothing twice (#404, synthetic clicks, to re-check by hand), the sandbox tab was missing once after relaunch and did not recur (#405), the row menu's Delete shortcut label is clipped (#406). Flow 5's row said Sync arms a strip; it fires on its click since 2026-10-07, and the row now says so. |
| 1.0.0 | 2026-10-25 | Claude Code (Sonnet 5.5) + `kn-qa`, on the owner's desktop (one-time exception) | Covers everything on `main` since 0.8.0 plus the G-17 fix (#423). Live suites against the sandbox: Core 1110 total, 0 failed, 8 skipped (the two file-mode tests and six shell-script tests, all Linux/macOS only) and App 892 of 892. Harness: 562 PNGs, all four shards passed in 151 s; the ten README images are byte-identical to the fresh render, the Store images were not compared. NativeAOT win-x64: only the DataGrid IL2104/IL3053 pair, both launch checks exit 0, exe 69.0 MB against 68.9 MB for a v0.8.0 build made the same way, `--smoke-test` median 524 ms against 530 ms for 0.8.0 (seven runs each, back to back, with the k3s sandboxes running). Privacy greps unchanged since 0.8.0 (the only `SocketsHttpHandler` is in `ClusterClient`, `Process.Start` only opens the addresses `PRIVACY.md` names). No Dependabot or secret-scanning alerts. **Desktop QA (#422), the whole suite except batch W:** 141 PASS, 3 FAIL, 29 UNSURE. One real defect, G-17 (an empty range of a pod that has not started never loaded; fixed in #423, rechecked on the branch). G-11 and G-20 were stale check text and are corrected; Q-3, Q-5 and V-6 are gaps of `qa-ui.ps1` and the suite on Windows 11 build 26220; R-9 (#321) still reproduces. The machine's Russian keyboard layout kept `keys` chords from reaching the app until an en-US layout was posted to it. Not done: batch W (100 % scaling, one monitor), the macOS and Linux manual passes, the Store trailer. |
| 1.1.0 | 2026-11-09 | Claude Code (Opus 5.5) + `kn-qa`, on the owner's desktop (the owner's choice) | Covers everything on `main` since `v1.0.0`: #425, #426 and #433, which merged after the 1.0 tag, then #436 to #439, #444 and #445. The 1.1.0 section of `CHANGELOG.md` at first missed #425, #426 and #433, because they had added no lines of their own; they were found by `git log v1.0.0..` and written in, so walk that log against the section every time. **The launch check caught a regression from 1.1's HTTP/2 work.** `--smoke-test=unreachable-cluster` reported the failed connect 4.4 s after the first frame, against 2.4 s in 1.0 measured the same way. `SocketsHttpHandler` makes one HTTP/2 connection attempt at a time, and a failed attempt fails only one waiting request, so `/version` could wait for a second 2 s attempt. #445 fixed it before the tag: 2.1 s on the final AOT build. Live suites against the sandbox: Core 1128 total, 8 skipped (Linux/macOS only) and 1 failed. The failure was `GatedPodLogsLiveTests`: its last loop still listed only the 400 texts for a container that has not started, not the kubelet's relayed 404 that #438 had taught the panes to wait out. The loop is corrected in this PR and the test then passed 4 times in 4 alone. App 898 of 898, with one unobserved discovery 404 that the 1.0 suite does not show (#446; nothing a user sees). Harness: 562 PNGs over four shards. The 18 published images are byte-identical after 7eb2c41, which raised the pod detail fixture's wait to 10 s on Windows. NativeAOT win-x64: only the DataGrid IL2104/IL3053 pair, exe 69.1 MB (1.0: 69.0 MB), both launch checks exit 0. `--smoke-test` median wall time was 570 ms over three runs and 530 ms over seven runs earlier the same day (1.0: 524 ms). Privacy greps unchanged since 1.0. No Dependabot, secret-scanning or code-scanning alerts. **Desktop QA (#443), the whole suite except batch W:** 133 PASS, 6 FAIL, 43 UNSURE. V-1 and V-3 passed on re-check (check text), and so did H-3 (a stale threshold, corrected). G-17 failed once in three attempts on a pod recreated under the same name (#441). Q-3 is the driver gap of 1.0 and R-9 is still #321. The run also found the Events tabs' ×0 and UTC times (#439, fixed before the tag), and the owner found the Application page's buttons moving under the pointer (#440, fixed in #444). Driver follow-ups are #442. Not done: batch W, the macOS and Linux manual passes, and republishing the landing page. |
| 1.2.0 | 2026-12-10 | Claude Code (Sonnet 5.5), release PR only | Covers everything on `main` since `v1.1.0` (14 commits): the .NET 11 move (#451), the Store listing translations (#448), #452 and #453, Avalonia 12.2.1, TUnit 1.90.6, SvcSystems.UI.Terminal 2.3.5 and KubernetesClient.Aot 21.0.41, discovery and the log range of a recreated pod (#446, #441; #368 stays open), and read-only contexts (#464). YamlDotNet stays at 18.1.0 on purpose (#466). The 1.2.0 section of `CHANGELOG.md` was written from the PR bodies and checked against `git log v1.1.0..origin/main`. The version is bumped in `Directory.Build.props` and on the landing page, and "What's new" in the Store listing is rewritten (827 of 1,500 characters). The product-loop competitor matrix carries the 2026-12-06 delta. **Not done in this pass:** the live suites, the harness, the NativeAOT publish and both launch checks (CI runs them on this PR), the manual pass of section 3 and the desktop QA, which run only in the owner's QA VM (G-17 after a recreate, G-21 for #368 and the ten read-only checks are waiting there), the macOS and Linux manual passes, the performance figures, and publishing the landing page and the Store submission after the tag. |
| 1.2.1 | 2026-12-14 | Claude Code (Opus 5.5) | Covers everything on `main` since `v1.2.0`: #474 and the distant-cluster work (#475). Live Core suite on a fresh sandbox: 1164 passed, 21 skipped, 1 failed (a race in the discovery test's stub server, fixed in #475; the suite has since passed without a cluster). App 927 of 927, `--stress` green. NativeAOT win-x64: only the DataGrid IL2104/IL3053 pair, both launch checks exit 0, exe 72.3 MB, `--smoke-test` 716, 443 and 426 ms. **Restarting an existing k3s sandbox container failed on this machine's Docker Desktop** (the kubelet reports `kubepods` without its cgroup controllers) and a second one would not run beside another; a container created fresh works, so use `-Recreate`. The build was handed to the owner to check against a real cluster in Australia before tagging. Not run: the QA VM pass and the full harness locally. |
| 1.3.0 | 2027-01-02 | Claude Code (Opus 5.6) | Covers everything on `main` since `v1.2.1`: #478, #484, #485, #486, #488, #489 and #490, plus SvcSystems.UI.Terminal 2.3.9; `dotnet list package` then reports nothing outdated or vulnerable. Core 1082 passed and **111 skipped: the live suites did not run**, because Docker is no longer installed on this machine and the sandbox needs it. App 937 of 937, all four harness shards, `--stress`; all 18 published screenshots are byte-identical to the fresh render. NativeAOT win-x64: only the DataGrid IL2104/IL3053 pair, both launch checks exit 0, exe 72.5 MB against 72.3 MB in 1.2.1, `--smoke-test` 517, 346 and 411 ms to the first frame. CodeQL green on `main`, no Dependabot or secret-scanning alerts. **`ux-keyboard-walk-applications` failed twice under load**: the page's error button joined the walk when the log's lines arrived between Tab and Shift+Tab. The check now waits for the lines, and passed 12 of 12 with six running at once. Not run: the manual pass of section 3 and the QA VM checks. |

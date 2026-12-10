# Reading a log: find, levels, clear, local time, remembered display

> Part of the kubeNimbus engineering contract, moved out of `CLAUDE.md` so it loads only when relevant. Same discipline applies: keep it current in the PR that changes what it describes.

Both log panes — pod detail's Logs tab (`PodDetailTabViewModel`) and the one-stream
multi-pod pane (`WorkloadLogsTabViewModel`, which is also the Applications page's log view)
— share one set of reading tools. They came in one bundle (FEAT-33, FEAT-36, FEAT-37,
FEAT-38, FEAT-39, FEAT-40, ENG-38, ENG-45), all aimed at the same thing: fewer clicks from
"service X is broken" to the log line that says why. Each is the same in both panes, and
where the code is shared (`LogFind`, `LogLevelFilter`, `LogLineText`, `LogSearchGestures`)
that is so the two cannot drift apart.

## The search finds, and filters as its other mode (FEAT-33)

Typing in a log pane's search box used to hide every line that did not match. That answers
"how often", and it throws away the thing an incident needs: the lines around the match.
The box now **finds** by default: every line stays, each match is highlighted in place, the
box shows "3 of 17" and ↑/↓, and **Enter / Shift+Enter** step to the next (later) or
previous (earlier) match, wrapping at both ends. The funnel chip inside the box switches to
**filtering**, which is exactly the old behaviour. Esc in the box empties it.

Six things are load-bearing.

1. **Matches are lines, not occurrences.** A line that says "timeout" twice is one stop for
   next/previous and both occurrences are highlighted on it. A counter that stepped twice
   through one line would read as the pane not moving.
2. **A new query lands on the newest match.** The panes follow the bottom of the stream, and
   the first question in an incident is "when did this last happen"; Previous then walks
   back in time. After that the current match is kept across new lines, trims and
   level/pod changes for as long as it is still shown — a following stream must never drag
   the reader off the line they are on (`LogPaneTests`, "A_new_matching_line_does_not_move").
3. **The search matches the message, never the timestamp prefix.** `LogQuery` (through
   `LogLineViewModel.Matches`, which remembers the answer per query) is the one rule both
   modes, the highlight and the overview ruler use, and `LogLineText` skips the first
   `MessageOffset` characters of the displayed text — otherwise a search for "08:41" would
   light up text the counter does not count.
4. **The highlight is painted, not built from `Inlines`.** `Controls/LogLineText` is a
   `SelectableTextBlock` that fills the match rectangles from its own `TextLayout
   .HitTestTextRange` in `RenderTextLayout` (the hook `TextBlock`'s sealed `Render` calls
   with the text's origin), then lets the base class draw selection and glyphs over them.
   The text stays one bound string, so selection, Ctrl+C and the severity classes behave
   exactly as before, and the boxes follow wrapping and the font for free. It declares
   `StyleKeyOverride => typeof(SelectableTextBlock)`, which is what keeps the theme and the
   `.logError`/`.logWarn`/`.logInfo` selectors applying to it.
5. **The brushes are per theme, and translucent.** `LogMatchBrush` / `LogCurrentMatchBrush`
   in `Styles/Theme.axaml`'s theme dictionaries: a severity colour still reads through a
   match, and the current match is the same hue far stronger. A yellow that reads on the
   light card glares on the dark one, which is why there are two.
6. **Scrolling to a match is the view's job, and it is posted.** The view model exposes
   `CurrentLogMatch`; the view calls `ContainerFromItem(line).BringIntoView()` at Background
   priority when it changes (and when the view is re-attached), for the same reason the
   follow's scroll-to-end is posted: the container may not be measured yet in the tick the
   match moved. Moving to an older match takes the view off the bottom, which is what stops
   the follow yanking it back — the existing scroll lock, unchanged.
7. **A following pane stays on its last line when its height changes** (#403). The scroll
   lock (`Views/LogTail`, shared by the pod and workload log panes) asks "is the view at the
   bottom?" when a line arrives. A `ScrollViewer` keeps its top offset when its viewport
   shrinks, so the dock going back from maximized (Shift+L, then Esc) to the split left a
   following pane showing what used to be the top of the tall pane, and the next line found it
   "scrolled up" and the follow stopped for good — found once in the 0.8.0 macOS pass, and the
   same on every platform. `LogTail.KeepOnResize` answers a viewport change that took a pane
   off the tail it was on with a posted `ScrollToEnd`; a scroll by the reader, a pane the reader
   had scrolled up, and a pane that grew are left alone. `LogTailTests` pins the rule; returning
   false from `ResizeLeftTheTail` turns the shrink case red.

## A log viewer good enough not to leave (the log-viewer pass)

The owner's brief: nobody should copy a log into Notepad++ to find something in it. The
research behind what was built, with sources, is
[`docs/research/2026-09-28-log-viewers.md`](../research/2026-09-28-log-viewers.md). Everything
here is deterministic, works on the lines already in the pane, and needs no server change.
The shared half lives in `LogQuery`, `LogProjection`, `LogProblems`, `LogPins`, `LogSearch`,
`Controls/LogLineText` and `Controls/LogOverviewRuler`, so the two panes cannot drift; each
pane keeps only its own narrowing (pods, levels, Errors only) as `LogProjection`'s predicate.
`LogViewerTests` pins the behaviour.

- **Only the level keyword is coloured; errors and warnings mark the row.** See
  [log-severity-classes](log-severity-classes.md). Warnings get the bar without the wash:
  Dozzle took its amber wash away because a routine retry line was the noisiest thing in the
  stream. The timestamp prefix is dimmed (`LogLineText.PrefixBrush`).
- **Severity is read from what the logger printed.** The *earliest* level keyword wins, so
  `info: retrying after error` is an info line (it used to be red: the rule was "ERROR
  anywhere"); a structured level field (`"level":`, `level=`, `"LogLevel":`, `"@l":`) beats
  words in the message, and an explicit debug level is not an error; klog's `E0928 …` header
  is read; `fail:`/`crit:` and zerolog's `ERR`/`WRN`/`INF` count.
- **A stack trace takes the level of the line that threw it.** An unlevelled line that
  continues the one above it from the same pod (indented, `at `, `Caused by:`, `... N more`,
  Python's traceback header, a flush-left `x.y.SomeException:`) inherits an error or warning
  (`LogLineViewModel.InheritFrom`). The bar runs down the trace and Errors only keeps it
  whole; the error jump and the counts skip inherited lines, so a trace is one stop.
- **Regular expressions and match case,** as VS Code's find widget: `.*` and `Aa` in the box,
  Alt+R and Alt+C. The engine is `RegexOptions.NonBacktracking`, linear whatever is typed —
  the search runs on the UI thread over thousands of lines per keystroke, and a per-line
  timeout only bounds each line. Backreferences and lookarounds are refused in words; a
  pattern that does not parse filters nothing and says why in an error bar. **A match has no
  timeout** (#377): it had 100 ms, and a timeout counted as "no match", so on a loaded CI runner
  the first match on a new pattern (which builds the engine's automaton) ran past it and two
  `LogViewerTests` failed; in the app the same thing hid matching lines and said nothing. The
  linear engine and `BoundedLineReader`'s line cap already bound a match, so the timeout could
  only give a wrong answer; `Regex.InfiniteMatchTimeout` is passed explicitly, which also
  overrides a process-wide `REGEX_DEFAULT_MATCH_TIMEOUT`. A `LogViewerTests` test pins it, and
  fails with the 100 ms put back.
- **`!word` hides lines, in either mode** — k9s's `/!`, VS Code's output filter. Only when the
  box holds such a word is it split on spaces; otherwise the text is one phrase, as before.
  The counter adds "N hidden", so a pane that lost lines to an exclusion never looks quiet.
- **Filtering keeps context** — `grep -C`, the one thing a filter alone could not do, via the
  `Context` chip (0/2/5/10/25) that appears in filter mode. It is kept incrementally as lines
  stream in (`LogProjection`), context lines are dimmed, a gap between groups is a rule, and
  the counter counts matches, not the context around them.
- **A filtered line, double-clicked, is shown in the full log**: the filter comes off, the line
  becomes the current match with the cursor on it, and the query stays highlighted around it.
- **Errors and warnings are counted and jumped between, hiding nothing** (`LogProblems`): the
  `⊗ 3` / `▲ 12` chips in the bar, each only when not zero. A click lands on the latest, the
  next walks back (the find's order, for the find's reason); Alt+↑ / Alt+↓ anywhere in the
  pane. This is the counterpart of Levels and Errors only, which narrow the pane and so take
  away the lines that explain the error.
- **An overview ruler** beside the scrollbar (`LogOverviewRuler`) ticks every error, warning,
  match, pin and the cursor at the height its row sits — read from the rendered rows, so it is
  exact with wrapping on and a short log's ticks stay beside its lines. Rows are bucketed into
  pixel rows first, so four thousand lines cost as many rectangles as the strip is tall. A
  click scrolls to the nearest tick.
- **Pinned highlights** (Notepad++'s Mark, klogg's colour labels): the pin button or Alt+P
  keeps the current search as one of five colours, painted under the text and on the ruler,
  and empties the box for the next question. Chips above the log remove them. Not persisted.
- **A JSON line opens under itself**: a chevron on lines whose message is a JSON object shows
  it indented. A view, never a rewrite — the line, the search, Copy and Save keep the server's
  bytes (Headlamp's prettify rewrote its buffer and lost lines).

Not built, on the research's evidence: a histogram (only hosted tools with a stored log have
one), collapsing repeated lines (nobody asked), bookmarks (thin demand), and rendering the
application's own ANSI colours (they would compete with the level colour; see below).

## Levels: Error, Warn, Info — and the unleveled always shown (FEAT-36)

A **Levels** button in each pane's toolbar opens three checkboxes. Its own caption is the
filter's state — "Levels" when nothing is hidden, otherwise the levels still shown ("Error,
Warn", or "Unleveled only") — and it is drawn in the accent while it narrows
(`Button.chip.accentText`, a nimbusUi style since #249), because a filter whose state lives only in a closed flyout is a
trap. It is a `Button` with a flyout, not a `ToggleButton`: it has no checked state of its
own to fight the flyout over (UI rule 8b).

**A line with no level keyword is always shown.** Severity is read off a keyword in the
text (`LogLineViewModel.Severity`), and most real output carries none — nginx access logs,
Go's `log.Print`, anything JSON. Hiding them because they are "not Error" would turn "hide
the INFO noise" into "hide most of the log", and that population is exactly the one the
pane once made invisible by accident ([log-severity-classes](log-severity-classes.md)).
`LogLevelFilter.Admits` is the rule; `LogPaneTests` pins that a plain line survives all
three being off, and turning the unleveled case to `false` was run and turned it red.

A pane emptied by the level filter says so ("Every buffered line is at a hidden level") —
it must not read as a quiet container. The Applications page's embedded pane keeps its own
**Errors only** instead and does not show Levels: two severity controls side by side would
be two answers to one question, and Errors only is the stricter one that page wants (it
does hide unleveled lines, and says so in its tooltip).

## Clear keeps the stream (FEAT-40)

**Clear** (in the pane's `⋯` menu) empties the pane and leaves every stream running, so "clear, then
watch what happens next" no longer means stopping and restarting — which lost the follow
and fetched the tail again, bringing back the very lines being cleared. Lines received but
not yet drawn go too. Until something new arrives the pane says "Cleared N lines — still
following", not "no lines", which after a clear would be a verdict about the stream it has
no grounds for; once lines arrive, the status notice above them keeps saying they were
cleared (#319, below). It lives in the pane rather than only in the palette, as the backlog row
guessed: the palette has no notion of the focused inspector tab.

## The toolbar keeps what is read, and the `⋯` menu keeps the rest

The bar carries Range, Follow, Previous, Levels and Copy, plus the error and warning counts
when there are any and the Context chip while filtering. Everything else — Timestamps, UTC,
Wrap, Clear and Save — is in the `⋯` menu beside Copy, in both panes. The bar used to hold all
ten in one row of mixed icons and words, which read as noise at the moment someone is scanning
it for Previous. Copy stays out because it is the one gesture that gets a log into a bug report;
the three display toggles went in because they are set once and remembered (below). They are
CheckBoxes with a two-way `IsChecked` and no Command (UI rule 8b), and Copy, Clear and Save close
the menu as they run (`OnLogMenuActionClick`), which a `Flyout` does not do for a Button inside it.
**The hide is posted, never called in the Click handler** (#288). Hiding a flyout takes its
content out of the logical tree, and a `Button` reads its `Command` only after its `Click` event
has run; hidden synchronously, the item's `{Binding CopyLogsCommand}` had already lost its
DataContext, so the menu's Copy wrote nothing to the clipboard (and Clear and Save did nothing).
The harness's `ux-log-menu-copy-pod` opens ⋯ with a click at 960px, clicks Copy on the popup and
compares the clipboard with what the bar's Copy writes; with the hide made synchronous again it
reports "The ⋯ menu's Copy wrote nothing to the clipboard". The log view models reach the window
through `MainWindowAccess`, whose `Override` is how the harness, which cannot replace the
application lifetime, gives them one. **A source check keeps the shape from coming back
anywhere** (#298): `FlyoutHideOrderTests` (App.Tests) reads every view's XAML for an element with
both a `Command` and a `Click` handler and fails when that handler hides a flyout (`.Hide()`) or
closes a popup (`IsOpen = false`) outside a posted call (`Dispatcher.UIThread.Post`/`InvokeAsync`).
With `PodDetailView`'s hide made synchronous again it names `OnLogMenuActionClick` (Copy, Clear
and Save). It reads only the handler's own body, so a hide reached through a helper it calls is
not caught; the namespace pickers' `Flyout?.Hide()` calls sit in key and pointer handlers with no
`Command` beside them, outside its reach by design. The Range combo's tooltip mentions the demo only on the demo
cluster (`LogRange.Tooltip`, #290), where it is disabled; on a real cluster it says what the range is.

**At a narrow window the bar gives way rather than running off the pane (ENG-51).** Pod
detail's bar shares its row with the five-tab strip, and below about 1150px the right-hand end
— the `⋯` menu with Clear and Save first — was cut off. `Views/LogBarOverflow` now moves, in
order and only as many as the row needs, **Range**, **Levels**, the filter's **context** chip
and then **Copy** into the `⋯` menu, where a copy of each waits hidden; once all four have gone,
the search box narrows from 230px towards 160px. Search, the problem counts, Follow, Previous
(the CrashLoopBackOff gesture) and the menu never move. Copy is last to go because it is the
gesture that gets a log into a bug report, and it went at all because the first cut, without
it, fitted Segoe UI and overflowed Linux CI's DejaVu Sans by 19px. Measured at the window's 960px
minimum: pod detail's bar needed about 240px more than its row had; it now moves all four and
the box is 201px in Segoe UI and 169px in a DejaVu Sans or Verdana face; at 1100px only Range moves; the multi-pod pane fits at 960px with nothing
moved. Each movable control sits in a `Panel` slot and the slot is what is hidden, because the
controls carry visibility bindings of their own (the context chip only while filtering, Levels
not on the Applications page) that a value set from code would replace. The harness's
`ux-log-bar-*` scenarios (960px and 1100px, with the problem counts showing, the grep shot with
the context chip, and both 960px bars again in the wider face, which `-wide-face` forces for one
capture) run `LayoutChecks.LogBarFits`: every tool ends inside the pane, the
box is at least 160px and clear of the tools, and each control is on the bar or in the menu,
never both. Before the change the first of them failed with the search box overlapping the
tools by 240px. Not checkable in the harness: the menu opened, with a Range combo box inside
it (a popup inside a flyout).

## Local time, UTC one click away (FEAT-39)

With timestamps on, lines print `2026-07-20 10:41:02.114` in this machine's local time, no
offset (every line shares it). An **In UTC** box under Timestamps in the `⋯` menu is enabled only while timestamps
are shown; checked, the line prints the server's own RFC3339 token untouched, nanoseconds
and all, so it can be matched character for character against another system's log. Its
tooltip names the local offset. Local conversion is `DateTimeOffset.ToLocalTime()`
(through the `LogLineViewModel.ToLocal` seam the tests pin a zone with), never a
`TimeZoneInfo` lookup by id, which wants tzdata a NativeAOT binary on Linux may lack.
**Copy and Download always write `RawLine`** — the server's line, UTC — whatever the
display says; a converted timestamp pasted into an incident ticket is a second clock for the
next reader to reconcile.

## Terminal colour codes are removed, not drawn

A container's stdout is often written for a terminal that is not attached: .NET's console
logger, zap, Rails and most CLI tools colour their output with ANSI SGR sequences, and the
kubelet stores those bytes verbatim. The panes drew them as text — a box glyph for ESC, then
`[40m[32minfo[39m[22m[49m` — at the start of every line of a real ASP.NET pod, ahead of the
words and in the way of the search. `TerminalEscapes.Strip` removes every ECMA-48 escape
(CSI, OSC and the other string sequences, two-byte escapes) and every other control
character except tab, once, in `LogLineViewModel`'s constructor, so `RawLine` is already
clean: the display, the search, the severity keywords and Copy/Download all see the same
text. A line with no control character is returned as the same string, so an application
that does not colour its output costs nothing.

They are removed rather than rendered as colour, on purpose. The pane's own colour is the
severity, and it means the same on every line; an application's colours would compete with
it line by line. And a line drawn as one bound string is what keeps selection, Copy and the
search highlight simple (`Controls/LogLineText`) — rendering colour means `Inlines` of runs
and giving all three up. If that trade is ever wanted, this is the decision to revisit.

**Bidi and zero-width characters are shown as markers.** They are Unicode *format*
characters, not controls, so the stripping above let them through: a right-to-left override
(U+202E) reordered the rest of its line, so a log line could be made to read as a different
one, and a zero-width space made two different strings look the same. A container's stdout is
written by whatever runs in it. `InvisibleCharacters.Reveal` (Core) replaces each of them with
a visible `⟨U+202E⟩`, right after the escape stripping, so the display, the search, Copy and
Download all see the marker — what is found and copied is what is shown. The set is the bidi
embeddings, overrides, isolates and marks (U+061C, U+200E/F, U+202A–202E, U+2066–2069), the
zero-width space, the word joiner and U+FEFF. The zero-width joiner and non-joiner (U+200C/D)
are left alone: they shape Persian and Indic text and join emoji sequences, reorder nothing,
and marking them would turn ordinary text into noise. The same helper marks an Event's reason,
object and message (the Events list and every Events tab), a CRD's printer-column cells, Argo
CD's health, operation and condition messages, and the Applications page's findings, reason
line and timeline; the YAML editor and the Helm viewers draw the same characters as an amber
marker box through `Editing/InvisibleCharacterGenerator`, without changing the document.
`InvisibleCharactersTests`, `UntrustedTextTests` and the harness's `ux-yaml-editor-links` /
`ux-helm-editor-links` pin it.

**A line has a length cap.** The log stream is read by `BoundedLineReader`, not
`StreamReader.ReadLineAsync`, which would hold a line with no newline in memory for as long as
it kept coming. A line past 1 MiB (`ClusterClient.MaxLogLineBytes`) arrives as its head, cut on
a whole character, followed by ` … [line cut at 1 MiB by kubeNimbus]`, and the rest of it up to
its newline is read and dropped without being kept. Line endings are the ones `StreamReader`
used (`\n`, `\r`, `\r\n`), so a progress bar drawn with carriage returns still splits the way
it did.

**.NET's console-logger levels are severities.** `Microsoft.Extensions.Logging` prints
`info:`, `warn:`, `fail:`, `crit:`. The first two already matched the INFO/WARN keywords once
the escapes were gone; `fail:` and `crit:` are read as Error, and only with the colon, the
shape that logger prints, so "tests fail" in a sentence is not an error line.
`LogLineCleanupTests` pins all of this.

## What is remembered, and what deliberately is not (FEAT-37)

Timestamps, UTC and Wrap are preferences: `AppSettings.LogShowTimestamps` / `LogTimestampsUtc`
/ `LogWrapLines` in `settings.json`, read when a pane opens and written through `App.Update`
when changed, in either pane. The next pane opens the way the last one was left.

**Nothing that changes which lines are read is remembered.** Previous is the case that
proves the rule: Freelens persisted it and had to take it back (freelens#2095, #2096),
because it made a crashed run's logs the default view of every healthy pod. The search text,
its mode and the level filter are not persisted either — a filter carried silently into the
next pane is a pane that looks quiet. `LogPaneTests` pins both halves, the negative one by
asserting no such setting exists.

## Which container (FEAT-38)

Every pane that picks a container on its own — pod detail, the multi-pod pane's one source
per pod, S on a pod row, workload detail's Shell — goes through `PodDetails.DefaultContainer`:
the container named by `kubectl.kubernetes.io/default-container` when the pod has one by that
name (in any of the three arrays, as kubectl looks it up), otherwise the first of
`spec.containers`. A mesh or log-shipper sidecar injected ahead of the app is what the
annotation exists for, and opening on the proxy's access log was the wrong first screen. An
annotation naming a container the pod does not have is ignored, as kubectl ignores it.
Pod detail keeps its own older refinement past that: with no annotation it opens on the
first *app* container rather than an init container that has already exited.

## A pod that never started (ENG-45)

An unscheduled pod answers a follow request with an immediate **204 No Content** (read on
the k3s 1.33 sandbox, along with the pod's shape then: no `nodeName`, no container statuses,
`PodScheduled=False/Unschedulable`), so its stream "ends" at once — cleanly, not as an
error, unlike a scheduled pod whose container is still being created, which is a 400 and
the pane's existing Failed path. `LogStreamEnd.DescribePod` now says what that means — "has not started — the
pod is not scheduled onto a node yet (Unschedulable)" — and returns `NotStarted`, which puts
the multi-pod pane's chip in its own **not started** state rather than "ended", and makes the
body repeat the chips' sentence. The demo cluster says it through the same method about its
own unschedulable `fraud-detector` pods, so the demo cannot teach a different sentence for
the same state; before this the chip read "ended" with 0 lines beside a body that disagreed.

Both panes also pick such a container up once it runs: the multi-pod pane re-opens a
not-started source on the pod watch's next Modified that shows the container has a run, and
pod detail restarts its follow on the watch tick that shows it. Neither re-opens on every
status update of a still-pending pod.

**A refusal while the container comes up is a wait, not the end (#184, #309).** Once a gate is
released or a pod is scheduled, a follow asked before the container runs is refused with a 400
in the API server's words: `container "app" in pod "x" is not available` while the kubelet has
not reported the container, `… is waiting to start: ContainerCreating` while it is created.
The 0.7.0 QA run (G-13) found pod detail keeping that 400 for 100 s beside a pod that was
`1/1 Running`: its watch had restarted the follow on the first tick after scheduling (the pod
then had a node and no container status, which `DescribePod` does not call "not started"), the
request was refused, and the refusal path armed nothing. The multi-pod pane had the same hole
in a narrower form: it waited for the pod's next Modified, which under load had already come
and gone before the refusal arrived, so a running pod read "waiting to start" for good (#309,
found making `WorkloadLogsLiveTests` deterministic). Both now go through `LogFollowRetry` (Core):

- `IsNotStartedRefusal`: a 400 for a container that had not started when it was asked for, or
  the kubelet's 404 relayed for one, `the server could not find the requested resource ( pods/log
  x)` (#418). Under load, the API server forwards the request before the kubelet has the
  container; `GatedPodLogsLiveTests` met it in every full live run of 2026-11-08 and never alone.
  A 403, a 500, the API server's own 404 (`pods "x" not found`, the object is gone) or a refusal
  about a container that had run stays a failure, said as before.
- `HasStarted`: the container has a run whose log can be read (running, terminated, or waiting
  with a container id). The watch-driven retries wait for this, so a scheduled pod with no
  container status is no longer asked only to be refused.
- `ShouldFollowAgain(atStart, now)`: after a refusal the pane reads the pod again, as the Ended
  path already did, and follows at once if the container has started since the request. It
  cannot loop: a follow asked of a started container is never a not-started refusal.

The chip reads **not started** with the server's sentence, pod detail shows the sentence as a
wait rather than a problem, and whichever comes first — the pod read or a watch tick — re-opens
the stream; the other then finds a stream already running and does nothing. `LogFollowRetryTests`
(App) delivers the refusal after the last Modified and pins the rule; reverting the multi-pod
pane's watch retry to the old `DescribePod` test turns `A_refusal_whose_pod_has_still_not_started_waits_for_the_watch`
red (checked). `Live/GatedPodLogsLiveTests` (Core) runs the rule against a real gated pod: the
gated follow ends empty, every refusal while the pod comes up classifies as not started, and the
follow after the container runs reads its lines. The panes' own wiring — the `catch` that sends
a refusal to the wait, and its `Dispatcher` hop — is not driven by a test (the view-model tests
have no client), and stays a desktop check (G-13).

**The retry asks again what the reader asked (#331).** The first version of the retry always
opened a live follow, because the panes' start methods default to one. A Follow-off range load
refused the same way (a 400 for a container that has not started; the API server refuses a
snapshot exactly as it refuses a follow) was then turned into a live follow once the container ran,
behind the back of a reader who had turned Follow off. The reader's Follow choice is theirs, so:
pod detail keeps the refused request's own Follow flag with the container it waits for
(`_followWhenStarted`), and both the pod read and the watch tick re-open the stream with it — a
range load comes back as a range ("Selected range loaded — this is a snapshot."). The multi-pod
pane opens every automatic start — a new pod, a pod the watch finds started, a pod the read after a
refusal finds started — with the pane's `IsFollowing`, which nothing but the Follow button sets: a
pod that comes up while Follow is off is loaded as a range, as the range picker would load it. That
includes a pod a rollout adds while Follow is off, which used to be followed alone under "Log
streaming is stopped". `LogFollowRetryTests` pins both panes; reverting either retry to a bare
`StartLogs()` / `StartStream(source)` turns its test red (checked).

**An empty range of a pod that has not started is a wait too (1.0 QA run, G-17).** The #331 fix
covered a range load *refused* with a 400, but a pod that is not scheduled (a scheduling gate, or
Unschedulable) answers a range read the way it answers a follow, with an empty 204, so the read
ends cleanly with no lines. Pod detail then said "No lines in the last 5 minutes." and never looked
again; the multi-pod pane's chip read **loaded**, which no watch event re-opens. So both panes now
check an empty range against the watched pod (`LogStreamEnd.DescribePod`): a container that has not
started is said as a wait — pod detail's notice carries the not-started sentence and arms
`_followWhenStarted` with Follow off, the chip reads **not started** — and the range is loaded again,
as a range, once the container runs (`PodDetailTabViewModel.EndRangeLoad`,
`WorkloadLogsTabViewModel.RangeEndVerdict`). Pod detail also asks again at once when the container
started while the read was in flight. An empty range of a container that has run is still the range
being empty. `LogFollowRetryTests` pins both panes; turning either check off turns its test red
(checked). The `Dispatcher` hop that delivers the end is not driven by a test and stays desktop
check G-17.

**An empty range is judged against the pod the server has, not the pane's row (#441, 1.1.0 QA
run, G-17).** The check above read `_row.Resource.Raw`, and the row is only as fresh as the list
that delivers it: a list moved to another kind updates no pod pane (the known gap in
[aot-watch-and-discovery](aot-watch-and-discovery.md)). In an app that had been open for hours, an
earlier `qa-gated` pod, whose container had run, was deleted and recreated under the same name while
its pane stayed open; the range pick was judged against the old pod's started container and ended
"No lines in the last 5 minutes.", and no watch tick ever re-armed it. **A pod pane follows its pod
by name**, as its key already did, so pod detail now reads the pod once when a range comes back with
no lines (`ReadPodForVerdictAsync`) and `AdoptPodRead` decides: no pod by the name, and the pane says
"the pod is gone" and marks itself deleted; a new UID, and the pane takes the new pod into its row
(`ResourceRowViewModel.Update`, what the watch would have done) and forgets the old run, so a new pod
that already runs has its range asked again at once; the same pod whose container the server reports
started and the row does not, and the row is brought forward. Nothing else is taken from the read, so
a read that lost a race with the watch never sets a live row back. While the not-started wait is
armed, the pane also watches that one pod (`WatchUntilStartedAsync`: `WatchResourceAsync` with
`fieldSelector=metadata.name=<pod>` in its namespace, a selector watch, so it calls the client
directly), because the list's tick that would re-arm it may never come. It is not a poll: hard rule 2
leaves polling to `metrics.k8s.io`, which has no watch. Each event goes to the same method
(`ApplyWatchedPod`): a Deleted says the pod is gone and keeps watching, because a pod recreated under
the name arrives as an Added, which is adopted like a newer state of the pod. The watch reconnects the
way every watch does, and it ends with the wait, on the pane's log token: the container starting
opens a new generation, which cancels it, as do the reader moving on and the pane closing
(`StopLogs`). A failed read falls back on the row, as before. `LogFollowRetryTests` pins this with a
row of the old pod and reads and watch events of the new one
(`Pod_detail_judges_an_empty_range_by_the_pod_recreated_under_its_name_and_loads_it_once_it_runs`,
`Pod_detail_watch_says_a_deleted_pod_is_gone_and_picks_up_its_replacement` and three more). Ignoring
the read and the watch's pod turns four of them red (checked). The read and the watch themselves are
not driven by a test (the view-model tests have no client) and stay desktop check G-17.

**A 404 for a pod that is gone is its end, in both panes (#332, #341).** The one rule:
when a log request is answered 404, the pane reads the pod once, and
`LogFollowRetry.IsPodGone` decides. The pod is gone, or carries a `deletionTimestamp`: the
stream ended because the pod did, so the pane says "Pod deleted; its lines are kept." as an
ordinary end, never a problem, and keeps every line it had. The pod is still there and not being
deleted: the 404 is a failure and is shown as one, in the server's words. The read itself failing
leaves the 404 as the failure it is. Only a 404 counts; a 400 or a 403 is never read as a pod
going away. Bundle T gave the multi-pod pane this rule (the source ends `Gone`); pod detail
still showed "the server could not find the requested resource" as a problem over a pod a
rollout had replaced (#341), and now goes through the same method for its follow, its range
loads and Previous (`PodDetailTabViewModel.NotFoundAsync` / `EndNotFound`). Pod detail says the
sentence even when no line had arrived, where an ordinary end with no lines says the range was
empty: the cluster has just said the pod is gone, and "no lines in this range" would be a guess.
`LogFollowRetryTests` pins both panes (`A_404_for_a_pod_that_is_gone_or_being_deleted_ends_the_source_as_deleted`,
`Pod_detail_ends_a_404_for_a_deleted_pod_as_deleted_not_as_a_problem`); the `catch` that sends
pod detail's 404 there and its pod read are not driven by a test (the view-model tests have no
client) and are desktop check G-20.

## While the pane holds lines, its state is still said (#319)

The snapshot, Previous and Cleared messages, and how a stream ended, were drawn only as the
empty pane's placeholder, which a pane with lines never shows. A snapshot loaded over earlier
lines looked exactly like a live tail (found by the 0.7.0 QA run in G-7 and G-8; UI rules 9 and
18). Both panes now have a status notice, an `infoBar` above the lines (`warn` when the status is
a problem), from `LogNotice.Compose`: null while the buffer is empty, where the placeholder says
it (UI rule 20), and null while a stream is healthy, where there is nothing to say. Pod detail
shows its `LogStatus` ("Selected range loaded — this is a snapshot.", "Previous logs loaded —
…", "Stream ended — app exited.", "Log streaming is stopped…"); the multi-pod pane shows its own
`LogStatus`, or the snapshot sentence once every pod still listed has loaded one. After a Clear
the pane keeps "Cleared N lines; the lines shown arrived since." once new lines arrive
(`_clearedEarlier`, reset with the buffer). `LogStatusNoticeTests` pins both panes; scenarios
`cluster-tab-demo-pod-detail-previous` and `cluster-tab-workload-logs-stopped` render it. The
demo pod pane now also says "Demo cluster: the sample stream has finished…" above its lines,
which it always set and nobody saw. The harness's `PodDetail` fixture used to set Follow on
after its offline client had refused the stream, a state the old pane hid; it now leaves Follow
off and clears that refusal, so the published `pod-detail` images show the same pane as before.

## The log list and UI Automation (#321)

The 0.7.0 QA run saw every UI Automation read of the window fail for minutes with a fast pod
(`qa-chatty`, about 200 lines a second) open in a log tab, even at 200 lines of scrollback. The
question was whether the list's peer exposes every line. It does not: the stress mode's
`logs-automation-*` checks walk the whole window's peer tree with 5,000 lines buffered and find
about 1,000 peers (multi-pod pane) and 1,400 (pod detail), one set per realized row; un-virtualizing
the list makes it 24,953 and fails the check (checked). What a fast follow does raise is churn:
at 20 lines a 100 ms tick the visible rows turn over every tick, and each re-realized row raises
its own children-changed and name events, about 120 a tick in the multi-pod pane and 70 in pod
detail (1,200 and 700 a second), while the tick itself costs 20 to 75 ms of the UI thread's
100 ms headless, which is the thread a UIA call is answered on. Neither is a per-line cost, so
the scrollback setting does not help, which matches what QA saw. Bounding it (a peer for the list
that reports one structure change per flush, or rows that are not re-announced while Follow
moves them) is a change to how the list is exposed, not small, and is left for the backlog. The
checks keep today's numbers from growing: peers ≤ 2,500, events ≤ 250 a tick, the follow within
twice its own ticks. Not verified: what Windows' UIA provider makes of these events, which only
a desktop run can show.

## ENG-36 and ENG-38, briefly

- `LabelSelector.ForPodsOf` refuses a PersistentVolumeClaim (its selector picks volumes) and a
  prometheus-operator ServiceMonitor (its selector picks Services), so L, "Logs (all pods)" and
  the row logs icon are no longer offered on a claim. It is the one kind list in that file,
  and a refusal, so a mistake in it hides an action rather than offering a wrong one.
- Logs have one glyph, `LogsIconGeometry` (lines of text): the row icon, every palette Logs
  row, "Logs (all pods)", and the catalog's Logs / Previous logs / logs-palette commands. The
  clock stays where it means time — the timestamp toggle and the sidebar's Recent section.

## The last line clears the scroll bar

Fluent's scroll bars hide themselves and are drawn over the content rather than beside it, so
a pane scrolled to its end, which is where Follow keeps it, used to put the last line under
the horizontal bar, half hidden (reported by the owner, 2026-10-09). Both panes' scrolled
content has a 14px bottom margin, the bar's 10 (`ScrollBarSize`) and a gap, so the end of the
log always stops above the bar, whether or not the bar is showing. It is a margin on the
scrolled content and not padding on the card, because only space inside the scroll extent is
reached by scrolling to the end. The harness's `ux-log-end-gap-pod` and
`ux-log-end-gap-workload` scroll each pane to its end and fail if the last row ends closer to
the bottom edge than the bar is tall (`LayoutChecks.LogEndClearsScrollBar`); with the margin
removed both measured 0px.

## Verification

`LogPaneTests` (App tests) drives the real `Enqueue`/`Flush` of both panes: find vs filter,
next/previous wrap, the kept current match, the highlight ranges, levels with the unleveled
rule, clear in both panes, local/UTC display with a pinned zone and a real server's
nine-digit fraction, the persisted-and-not-persisted split, the default container, a PVC's
missing logs, and the never-started verdict on the demo's own pod. Mutation-checked: making
typing filter again (the pre-FEAT-33 behaviour), hiding unleveled lines, and ignoring the
annotation each turn their tests red. Screenshots: `cluster-tab-demo-pod-detail-find`,
`cluster-tab-demo-pod-detail-levels`, `cluster-tab-workload-logs-find`,
`cluster-tab-workload-logs-not-started`. Read from the sandbox: the 204 and the unscheduled
pod's shape. Not verified against a live cluster: the panes themselves on that pod, and the
pick-up once it is scheduled (the sandbox's one node was not made to accept it); the Levels
flyout open, which the harness cannot render; and the win-x64 NativeAOT publish, whose
trim/AOT analysis showed only the known DataGrid warnings but whose native link failed on a
full disk, so no `--smoke-test` of this change has run.

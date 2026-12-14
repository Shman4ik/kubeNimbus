# Startup performance: the connect path, its trace, and HTTP/2

What a user waits for between starting the app and seeing rows, how to measure it, and why
every request asks for HTTP/2 (2026-11-08).

## What a launch waits for

From process start to the first rows, in order. Each line is a phase `KUBENIMBUS_STARTUP_TRACE`
writes (see below), and the file and member that runs it.

1. `main`: `Program.Main`. Runtime start-up before it is included in the time.
2. `kubeconfig read`: `MainWindowViewModel.InitializeAsync` has read the kubeconfig chain.
   No network.
3. `window opened`: the main window's `Opened`. The connect below has already started; it
   does not wait for the window.
4. `connect`, then `credentials`: `ClusterTabViewModel.ConnectAsync` builds the client.
   This reads the kubeconfig again, loads the CA and runs the exec plugin once (#283). On
   EKS, `aws eks get-token` alone is often a second or more. The TCP connection is opened
   while it runs (`EarlyConnection`, below).
5. `version`: `GET /version`, the reachability check. A cluster that cannot be reached fails
   here once, with one report. Everything the first screen needs goes out with it, because
   none of it needs the answer, and under HTTP/2 it all shares the connection `/version` opens:
   - the namespace list (`namespaces`) and the Helm probe
     (`secrets?limit=1&fieldSelector=type=…`);
   - discovery (`catalog`);
   - the first lists (`ClusterTabViewModel.FirstLists`, through `ClusterClient.Preload`): the
     Applications mode's seven, when that mode is on screen for this tab, and the Pods of the
     restored namespace, when the tab opens on Pods;
   - one list whose path only discovery knows, at the version the last launch stored: Argo CD's
     Applications in the Applications mode, the restored kind in the Resources mode.

   When `/version` fails, they are stopped and their failures are read and dropped
   (`ObserveFailure`), so the report is still the one from `/version`. None of them runs the
   exec plugin; the build in step 4 did (#283), and a watch that hears a 401 before `/version`
   has answered ends instead of refreshing the credential.
6. `sidebar`: discovery and the Helm probe, which usually answer with `/version`.
7. `resources list`: the first list of the Resources mode. A restored Pods tab, or a tab with
   nothing restored, takes it as soon as the namespace list has answered, because the restored
   namespace is checked against that (`ApplyInitialView`). Any other restored kind waits for the
   sidebar.
8. `applications rows` and `applications read`: the Applications mode, the default first
   screen. `ApplicationsViewModel.StartAsync` takes its seven cluster-wide watches
   (Deployment, StatefulSet, DaemonSet, CronJob, Job, ReplicaSet and Pod) as soon as the tab
   is connected, at the versions every supported server serves (`WellKnown`). Discovery
   still decides Argo CD's `Application`, whose version is never assumed, and drops a
   built-in kind the server does not list (`DropKind`: CronJob's `batch/v1` before
   Kubernetes 1.21). Until discovery answers, the page still counts it as a read, so "No
   applications" waits for it. The first phase is the first rows on screen; the second is
   every watch listed.

**A preloaded list is a `WatchCache` entry with no subscriber yet** (`WatchCache.Preload`). The
view that wants it subscribes as it always did and finds it under way. A 403 that arrives
meanwhile is held for that first subscriber. What nobody took within five seconds of the connect
is stopped (`EndPreload`), so a wrong guess, such as a saved namespace deleted since, costs one
list.

**Discovery asks whether anything changed.** Aggregated discovery gives each endpoint's answer
an ETag. `DiscoveryCache` stores both with the catalog, and the next connect sends them as
`If-None-Match`; an unchanged server answers 304 with no body. An entry of any age is confirmed
or replaced, so it can be asked beside `/version`, the first launch of a day is as fast as the
second, and a CRD installed since shows at once. A server without ETags (no aggregated
discovery, or one that reports a group as stale) keeps the old rule: six hours, checked against
the server version.

## The trace: `KUBENIMBUS_STARTUP_TRACE`

`StartupTrace` (Core) writes one line per phase: milliseconds since the process started,
the phase, the subject (a context name) and sometimes a detail, separated by tabs.

```text
KUBENIMBUS_STARTUP_TRACE=C:\tmp\trace.tsv   append to that file
KUBENIMBUS_STARTUP_TRACE=stderr             write to standard error
```

Each phase is written once per subject, the first time it is reached, so the file is the
launch's timeline. A later kind switch or reconnect adds nothing to it. Unset, which is
every ordinary launch, each mark returns at its first check. A file that cannot be opened
turns the trace off rather than failing the launch. It is the one file the app writes
outside its own folders, and only where the variable says. `PRIVACY.md` says so.

Taking a trace means launching the app. Under `CLAUDE.md` that happens in the owner's QA VM
or on a user's own machine, never on the owner's desktop from a session. Ask a user who
reports a slow start for one.

## The benchmark: `ConnectLatencyLiveTests`

`tests/KubeNimbus.Core.Tests/Live/ConnectLatencyLiveTests.cs` runs the connect path's
requests in the app's order. It goes through `DelayingTcpRelay`, a loopback TCP relay to the
sandbox that adds half a round trip in each direction and a whole one per new connection,
standing in for the TCP handshake. The relay passes TLS through without looking at it, so
the client and k3s negotiate HTTP/2 or HTTP/1.1 between themselves as they would across a
network, and the relay counts the connections.

- `A_connect_travels_on_one_connection_under_http2` runs with every live run. It asserts one
  TCP connection for a whole connect under HTTP/2, the seven watches included, and at least
  seven under HTTP/1.1.
- `Large_cluster_over_a_long_link` is `[Explicit]` too. It is the same connect against a cluster
  the size of a busy production one, over a link of 300 ms and 20 Mbit/s paced like TCP slow
  start. `scripts/bench-cluster.ps1` makes that cluster (about a quarter of an hour), and it
  needs the sandbox stopped: two k3s containers do not run side by side under Docker Desktop.
  Point `KUBENIMBUS_TEST_KUBECONFIG` at `.sandbox/bench-kubeconfig.yaml`.
- `Connect_phases_by_round_trip_time` is `[Explicit]` and asserts nothing. It prints each
  phase's median over five cold connects, with no discovery cache, for round trips of 0, 50
  and 150 ms and both HTTP versions. Run it by its full name, because a wildcard filter skips
  an explicit test:

```bash
tests/KubeNimbus.Core.Tests/bin/Debug/net11.0/KubeNimbus.Core.Tests.exe --treenode-filter "/*/*/ConnectLatencyLiveTests/Connect_phases_by_round_trip_time" --output Detailed
```

Limits of the model:

- The small benchmark models delay, not bandwidth. The large one models both, but no packet loss.
- On Windows, `Task.Delay` rounds up to the 15.6 ms timer tick, which adds noise. The noise
  is the same for both versions.
- The sandbox is small: 47 pods, whose list is 290 KB of JSON.
- `credentials` is a client certificate here, with no exec plugin.

## A large cluster far away (2026-12-14)

`Large_cluster_over_a_long_link`: 300 ms, 20 Mbit/s with TCP slow start, 300 Deployments, 3,000
ReplicaSets and 1,500 pods. Milliseconds, medians of three cold connects with no stored catalog,
Release build.

| run | version | catalog | deployments | pods | applications read | received |
|---|---|---|---|---|---|---|
| 1.2 | 1038 | 2513 | 5919 | 28954 | 36063 | 77.5 MiB |
| 1.2 with gzip and nothing else | 1040 | 2396 | 2711 | 4731 | 6230 | 5.1 MiB |
| gzip, larger pages, lists with `/version` | 1199 | 1577 | 2902 | 4050 | 5299 | 3.8 MiB |

Compression is nearly all of it: the rest took another second off the whole read and 0.7 s off the
pods, and the Deployments, which now share the first round trips with every other list, came no
sooner. With no delay added, the same connect takes 1.2 s, which is the server and the parsing.

The objects are generated from one template, so they compress better (about 20 to 1 here) than a
real cluster's do. Expect a smaller ratio there, and a gain that depends on the link: the slower
it is, the more of the wait was size.

## The numbers (2026-11-08, k3s v1.33.4, Windows 11)

Milliseconds from before the client is built. Medians of five cold connects. Three runs:
1.0's order and HTTP/1.1, the same order with HTTP/2 (#436), and the order above (#437).

| RTT | run | connections | version | namespaces | catalog | sidebar | resources list | applications read |
|---|---|---|---|---|---|---|---|---|
| 0 ms | 1.0, HTTP/1.1 | 9 | 90 | 97 | 95 | 104 | 184 | 182 |
| 0 ms | HTTP/2 | 1 | 55 | 59 | 58 | 68 | 122 | 128 |
| 0 ms | HTTP/2, new order | 1 | 68 | 71 | 73 | 73 | 109 | 112 |
| 50 ms | 1.0, HTTP/1.1 | 9 | 262 | 457 | 399 | 498 | 636 | 638 |
| 50 ms | HTTP/2 | 1 | 244 | 340 | 341 | 425 | 444 | 443 |
| 50 ms | HTTP/2, new order | 1 | 231 | 231 | 321 | 321 | 335 | 345 |
| 150 ms | 1.0, HTTP/1.1 | 9 | 567 | 1054 | 889 | 1098 | 1428 | 1430 |
| 150 ms | HTTP/2 | 1 | 536 | 737 | 737 | 910 | 932 | 929 |
| 150 ms | HTTP/2, new order | 1 | 537 | 538 | 724 | 724 | 756 | 757 |

Against 1.0, the Applications list is read in about half the time at both distances: 1430 to
757 ms at 150 ms, and 638 to 345 ms at 50 ms. HTTP/2 gave the first third. The order gave the
rest, and it fills the namespace picker when `/version` answers rather than a round trip
later. The HTTP/2 rows use the 4 MiB stream window described below. Before it, the 150 ms
HTTP/2 row read `resources list` 1109 and `applications read` 1109. The benchmark follows
the app's order, so it only measures the order the code has: the first two runs were taken
before #437 changed it.

With the lists and discovery sent beside `/version` (2026-12-14, the same benchmark and a fresh
sandbox, both versions measured on the same day), HTTP/2:

| RTT | run | version | namespaces | catalog | sidebar | resources list | applications read |
|---|---|---|---|---|---|---|---|
| 0 ms | 1.2 | 49 | 55 | 54 | 55 | 71 | 70 |
| 0 ms | lists with `/version` | 47 | 59 | 52 | 60 | 78 | 78 |
| 50 ms | 1.2 | 232 | 233 | 325 | 325 | 340 | 350 |
| 50 ms | lists with `/version` | 233 | 243 | 240 | 250 | 263 | 263 |
| 150 ms | 1.2 | 529 | 530 | 739 | 739 | 741 | 743 |
| 150 ms | lists with `/version` | 536 | 539 | 539 | 539 | 544 | 544 |

On a small cluster the whole first screen now arrives with `/version`.

## Why every request asks for HTTP/2 (`ApiServerHttpVersion`)

kubectl and client-go use HTTP/2. kubeNimbus did not, without anyone deciding so.

- **How it was HTTP/1.1.** Every request is built by `ClusterClient.SendRequestAsync`, and a
  hand-built `HttpRequestMessage` is HTTP/1.1 unless it says otherwise.
  `HttpClient.DefaultRequestVersion` does not apply to one built by hand.
  `KubernetesClient.Aot` sets 2.0 only on its own typed calls, which kubeNimbus does not use.
- **What that cost.** Under HTTP/1.1 each request in flight needs its own connection, so a
  connect opened nine. Each paid a TCP and a TLS handshake, two round trips before its
  request went out. Each open watch then held its connection for good.
- **Version negotiation.** The request version is 2.0 with `RequestVersionOrLower`, chosen
  through TLS ALPN. A server or TLS-terminating proxy that offers only HTTP/1.1 gets
  HTTP/1.1 (`A_server_that_offers_only_http11_is_answered_in_http11`), as does a plain
  `http://` server.
- **`DISABLE_HTTP2`.** Any value asks for HTTP/1.1 everywhere. It is the variable client-go
  reads, so one setting covers kubectl and kubeNimbus for a user whose proxy mishandles
  HTTP/2. It is read when a client is built.
- **Pings, 30 s then 15 s.** One shared connection means a connection that dies silently (an
  expired NAT entry, a VPN changing networks) would stall every watch at once until TCP
  gives up, which can take hours. With requests open, the handler pings after 30 s without a
  frame and drops the connection when no answer comes within 15 s. Every watch then fails
  and reconnects through its usual path, which reports the loss (hard rule 2). These are
  client-go's `ReadIdleTimeout` and `PingTimeout`. HTTP/1.1 had no such check.
- **`EnableMultipleHttp2Connections`.** A server caps the streams on one connection; the Go
  HTTP/2 server's default is 250. Without this setting, a request past the cap would wait
  for a stream to end, and a watch never ends.
- **A 4 MiB stream window.** HTTP/2 lets a server send only as much of a response as the
  client's window for that stream allows. .NET starts it at 64 KiB and grows it with the
  measured round trip, so the 290 KB pod list waited for several window updates, a round
  trip each. That left HTTP/2's first pod list at 150 ms barely ahead of HTTP/1.1.
  `StreamWindow` is the window client-go's transport opens with
  (`transportDefaultStreamFlow`). It caps unread data per stream; it is not memory taken up
  front.

Exec and port-forward open WebSockets through `ApiServerWebSocketBuilder`, an HTTP/1.1
upgrade that this change does not touch.

## Avalonia's trace log is in Debug builds only

`Program.BuildAvaloniaApp` calls `LogToTrace` under `#if DEBUG` (2026-12). A shipped build's
trace output goes nowhere anyone reads, and the sink still formats every entry. On Linux
without a GPU, Avalonia logs the OpenGL attempt it gave up on with its exception, and
formatting the first stack trace of the process makes NativeAOT sort the names of every method
in the app. pgNimbus measured that at 12 ms of the UI thread and 4 MB (its
`docs/dev/design/startup-2026-12.md`), but no steady gain in the first frame from this change
alone. It was not measured on kubeNimbus. A machine with a working GPU logs no such entry.

## Compressed responses

Every request accepts gzip (`ApiServerHttpVersion.Configure`), as Go's transport makes kubectl's
do. `KubernetesClient.Aot` does not ask for it, and until 2026-12 nobody here had noticed, so
every list and the whole of discovery crossed the network as plain JSON.

- An API server compresses an answer above 128 KB and nothing else. Watches, log follows and
  small answers arrive as they are, so nothing is delayed by a compressor's buffer.
- It matters most over a long link. TCP starts with about 15 KB in flight and doubles it every
  round trip, so at 300 ms the first megabyte takes about two seconds whatever the bandwidth is.
- `disable-compression: true` on the kubeconfig's cluster entry turns it off, as for kubectl.

## Larger pages after the first

A list's pages cannot be asked for side by side, because each page's `continue` token is in the
one before. Each page is therefore a round trip. The first page stays at 500, which is what the
reader is waiting to see; the following ones ask for 2,500 (`FollowingPageSize`), so 3,000
ReplicaSets are two requests rather than six.

## The TCP connection opens while the credential plugin runs

`EarlyConnection` resolves the API server's name and connects to it as soon as the kubeconfig is
read, when there is an exec plugin to wait for, and the handler's `ConnectCallback` takes that
socket for its first connection. It saves the DNS lookup and one round trip. TLS stays with the
handler, which owns the certificate check and ALPN, and nothing is sent, so no unauthenticated
request reaches the server's audit log. It is skipped behind a proxy, and a connection nobody
took within 20 seconds (an SSO sign-in in a browser) is closed and opened again normally. It was
not measured: the sandbox signs in with a client certificate, which has no plugin.

## The first rows

`ApplicationsViewModel` rebuilds its rows at most every 200 ms while events arrive. Two changes
in 2026-12: the first completed list is shown at once rather than after that delay, and one
rebuild runs at a time. Each tick used to start its own and drop the result of one still
running, so where the assessment took longer than 200 ms every result was dropped until the
lists stopped arriving.

## What the numbers say next

- **The exec plugin** is still paid before anything goes out. `aws eks get-token` caches nothing
  itself, and hard rule 4 forbids the app to keep its token between launches.
- **ReplicaSets are the largest list** of the first screen, for ten old revisions per
  Deployment. Asking for them after the Deployments or after the Pods was tried on the large
  cluster: pods came about 0.3 s sooner, and with the second order the whole read ended a second
  later. Not worth a second order of events.
- **One connection means one slow start.** A second connection for the large lists would double
  the first round trips' share of the link. Not tried.
- **A hidden Resources list competes with the Applications page.** A tab left on ConfigMaps in
  every namespace reads them behind the Applications mode at once. Pods are shared and cost
  nothing.
- **A stale API group** (a metrics adapter that is down) still sends discovery to one request per
  group, where asking only for that group would do.

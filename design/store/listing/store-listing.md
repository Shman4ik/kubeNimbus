# Microsoft Store listing text

The text of the Store listing (Partner Center → kubeNimbus → the submission → Store listings →
English), kept in the repository so that the listing is reviewed like the rest of the project
instead of living only in a web form. Nothing in the release workflow uploads it: pasting it
into Partner Center is a manual step, described in
[`docs/RELEASE-CHECKLIST.md`](../../../docs/RELEASE-CHECKLIST.md).

Product ID `9MZ3C28M65PB`. Field limits are Partner Center's own: What's new 1,500 characters,
description 10,000, short description 1,000, 20 product features of 200 characters each, 7 search
terms. Every fenced block below is pasted as it stands.

The listing is also published in French, German, Italian, Portuguese (Brazil), Russian and
Spanish, the same six languages as pgNimbus's (added 2026-11-09). Each translation is a file beside
this one, `store-listing.<lang>.md`, with the short description, description, features, search
terms and screenshot captions; the product name and the eight screenshots are the English ones,
because the app's interface is English only. "What's new" is not translated, so that a release
changes one text, not seven. A change to any other translated field here changes the six files in
the same PR.

**"What's new" was written for 1.0.0** (2026-10-25) and describes the changes since 0.8.0 that a
Windows user sees; checked on 2026-10-26 against the v1.0.0 release notes, 1,174 of 1,500
characters. The rest of the listing was written for 0.7.0, with its closing line added on
2026-10-12 (the pgNimbus cross-mention; both listings carry one), and describes the whole app.
(0.4.0 was submitted and failed certification on policy 10.5.1, below,
which is why 0.6.0's text carried everything since 0.4.0.) Keep this file's date in step with the
release it describes.

On 2026-11-14 the short description, the description ("Connect with what you already use" and
the new "CPU and memory, with nothing to install") and the product features gained two things
the app already did and the listing did not say: usage read from metrics-server with no
Prometheus, and cloud sign-in that survives an expired session. The competitor survey of that
date ([`docs/research/2026-11-14-competitor-delta.md`](../../../docs/research/2026-11-14-competitor-delta.md))
found both among the most-reacted open requests in other clients' trackers.

## Product name

The reserved Store name is selected for both English and English (United States):

```text
kubeNimbus - Kubernetes Client
```

This is the Store display name, matching pgNimbus's descriptive title style.
The package identity and the app's own name remain kubeNimbus.

## Privacy policy URL

Partner Center → Properties → Privacy policy URL:

```text
https://github.com/Shman4ik/kubeNimbus/blob/main/PRIVACY.md
```

The submission of 2026-09-28 failed **10.5.1 Personal Information – Privacy Policy** with "The
privacy policy link provided resolves to a webpage that doesn't display a privacy policy", for
the URL `…/blob/main/SECURITY.md`. `SECURITY.md` is a security policy: it states what the app
does not do, and it says nothing about what is collected, why, where it is kept or how to have it
removed. [`PRIVACY.md`](../../../PRIVACY.md) is the page that answers those, and the same address
is linked from the app's About box (10.5.1 also wants the policy reachable from inside the
product). Do not point the field back at another file, and do not rename `PRIVACY.md` without
changing the field, the About box and the README together: the address has to keep resolving to a
page that reads as a privacy policy for as long as a listing points at it.

Also on the Properties page: the answer to "does this product access, collect or transmit personal
information" is **Yes** (Partner Center forces it for a `runFullTrust` package, and the policy
covers the kubeconfig the app reads); support contact `https://github.com/Shman4ik/kubeNimbus/issues`,
website `https://github.com/Shman4ik/kubeNimbus`, category **Developer tools**. Age rating and
data-collection answers stay as they are (no data is collected).

## What's new in this version

```text
1.1: Connecting takes about half as long over a slow link. kubeNimbus now talks to the cluster over HTTP/2, as kubectl does, so a connect and all of its live lists share one connection. The Applications list starts reading as soon as the cluster answers, and the namespace list arrives with that first answer. A connection that stops answering is now noticed within about 45 seconds, and its lists reconnect.

Fixed: the Events tab of a pod, node, Service or Ingress showed "×0" and a UTC time for an event that had happened many times. It now counts and dates the event as the Events list does. Logs of a pod opened as it starts now wait for it instead of showing an error. On an application's page, the Restart, Sync and Edit YAML buttons no longer move when the Open in Argo CD link appears.

If kubeNimbus starts slowly for you, set KUBENIMBUS_STARTUP_TRACE to a file path, and it writes how long each step of the start took.
```

## Short description

```text
A fast, free, open-source Kubernetes (K8s) GUI client for Windows. Find unhealthy applications, follow pod logs, see CPU and memory with no Prometheus to install, open container terminals and edit YAML. Signs in to AWS EKS, Google GKE and Azure AKS through your kubeconfig. Native, with no telemetry, no account and no subscription.
```

## Description

```text
kubeNimbus is a fast, free Kubernetes desktop client for Windows. Find the unhealthy application, see why it is failing, and open the logs you need, all in one native app. No telemetry, no account, no subscription.

Find the problem
Applications puts what needs attention first. Every Argo CD application, and every workload no application tracks, has a health verdict and a one-line reason from the cluster's own status. Open an app for the facts behind that verdict, its pods, a timeline, and the crashing pod's last run. The full Resources explorer is one click away.

Connect with what you already use
kubeNimbus reads every context in $KUBECONFIG and ~/.kube/config, including exec-plugin sign-in for AWS EKS, Google GKE and Azure AKS, and clusters behind a proxy. An expired sign-in is picked up again without closing the tab. With narrow permissions, kubeNimbus shows what you may read and says what it could not. Open several clusters in tabs, select several namespaces, or use a fleet list across connected clusters. Production, staging and development have distinct colours. Passwords, tokens and certificates are never copied into app storage.

CPU and memory, with nothing to install
kubeNimbus reads the metrics API your cluster already serves (metrics-server). Pod and node lists show live CPU and memory, pod detail graphs them over the last 30 minutes of your session, and the Nodes list shows used and requested capacity. No Prometheus and no in-cluster agent is needed. On a cluster without metrics-server those columns are hidden instead of showing errors.

Inspect without leaving the app
• Live resource lists for every kind your cluster serves, custom resources included. Lists update through Kubernetes watches, with search, sorting and column selection.
• Pod logs with follow, search, regular expressions, level filters, error jumps, previous-container logs for a CrashLoopBackOff, and all of a workload's pods merged into one colour-keyed stream.
• Pod detail: environment variables with ConfigMap values resolved and Secret values masked until you ask; conditions, probes and QoS; CPU and memory over time.
• A real terminal for exec: vi, top and mc draw properly, and Ctrl+C reaches the container. Open exec or a node shell in your own terminal when you prefer.
• Port-forward a Pod or Service, open the local address in a browser, and keep forwards running after their dock tab closes.
• Service, Ingress and NetworkPolicy panes that explain whether traffic can reach the pods.
• Node detail with allocatable-versus-requested headroom, events and measured usage. A capacity strip shows CPU and memory used and requested across nodes.

Review changes before they run
• YAML editing with server-side apply, strict field validation and a dry-run preview that asks the API server what a change would do before it does it.
• Paste a manifest to create a new resource. Select several resources for a bulk delete with one confirmation.
• Scale, rollout restart, delete, cordon and drain. A restart, a drain and a delete are armed and named before they fire, and a delete on a production cluster always asks; elsewhere you can turn the delete confirm off. Scale asks for the new count first. Make a cluster read-only, and every action that would change it is switched off.

Kubernetes tools, together
• Browse Helm releases, values, manifests and revision history straight from the cluster, with no Helm binary needed.
• Browse Argo CD Applications, ApplicationSets and AppProjects; sync, refresh or terminate a running sync over the Kubernetes connection, with no second sign-in.
• RBAC access review: what may I do here, where does a ServiceAccount's access come from, and who can do X?
• Ctrl+K finds a command; Ctrl+P switches clusters; F1 shows every shortcut. Light and dark themes are included.

Try it before connecting
Choose "Explore demo cluster" on the first screen. The app includes sample applications, pods, logs and resource details, with no cluster, credentials or network needed. Sample data is labelled throughout; exec, port-forward and YAML apply need a real cluster.

Your clusters stay yours
kubeNimbus is a self-contained NativeAOT app, with no .NET runtime to install. It connects only to the clusters you open, with no analytics, crash reporting or update checks of its own. The Microsoft Store handles app updates. Credentials stay in your kubeconfig chain; the privacy policy lists the local settings and session files.

kubeNimbus is free and open source under the MIT license: https://github.com/Shman4ik/kubeNimbus

Also from the same developer: pgNimbus, a PostgreSQL client built the same way, free and in the Store: https://apps.microsoft.com/detail/9N6SZT42XJ24
```

## Product features

One line per field.

```text
Opens on Applications: health and a one-line reason for every app
Native desktop app: no .NET runtime to install
No telemetry, no account; credentials are never stored
Every kind your cluster serves, custom resources included
CPU and memory from metrics-server: no Prometheus needed
AWS EKS, Google GKE and Azure AKS sign-in from your kubeconfig
Live pod logs: search, regex, level filters, error jump
All of a workload's pods in one merged log stream
A real terminal in the container (vi, top and mc work)
YAML editing with server-side apply and dry-run preview
Scale, restart, delete and drain; production deletes always ask
Service, Ingress and NetworkPolicy panes in plain words
Argo CD sync and Helm releases, read from the cluster
RBAC access review: what can I do, who can do X
Many clusters at once, prod/staging/dev colour, fleet lists
Built-in demo cluster: try it with no cluster at all
Free and open source (MIT)
```

## Search terms

At most seven. Product names of other companies do not go in Store metadata, which is also why
"kubernetes dashboard" is not one: it is the name of the Kubernetes project's own web UI.

Changed on 2026-11-07 from single generic words (`cluster`, `devops`, `containers`, `yaml`) to the
phrases someone looking for this kind of app types. Partner Center's acquisitions report showed that
55 of the listing's 69 page views since August came from inside the Store app (search and browsing,
which the report does not split) and 11 from links elsewhere, so the terms are the listing's main way in; the generic words compete with every container and DevOps tool in
the Store. Partner Center does not report the queries themselves, so compare the page views per
month after the change with the 30 to 32 of September and October.

```text
kubernetes
k8s
kubectl
kubernetes gui
kubernetes client
pod logs
helm
```

## Screenshots

From [`design/store/screenshots/`](../screenshots/README.md), in this order, half light and
half dark. Captions, where the field exists:

1. Applications: every app with a health verdict and a one-line reason
2. One Enter to the why: the facts behind a verdict, and the pod's last run
3. Pod detail docked along the bottom, with live logs
4. YAML editing with server-side apply
5. One list across several clusters
6. The cluster switcher, with prod, staging and dev colour
7. A real terminal in the container
8. RBAC: who can do what

The original set was uploaded on 2026-09-29, replacing an older 1280-wide set.
Use the captions above when updating the listing. Two screenshots carry the demo
cluster's banner, which says the data is sample data. Keep it in.

## Trailer and hero image

Partner Center → Store listings → English → Trailers and additional assets:

| Field | File or value |
|---|---|
| Trailer video | `design/store/trailer/kubenimbus-trailer.mp4` |
| Trailer thumbnail | `design/store/trailer/kubenimbus-trailer-thumbnail.png` |
| 16:9 Super hero art | `design/store/SuperHeroArt-16x9-1920x1080.png` |

Trailer title:

```text
Find the unhealthy app, see why, and open its logs
```

The 34.5-second trailer shows three real demo recordings: application findings,
the command palette and merged workload logs, then unhealthy pods and their logs.
It closes with the wordmark and the same free/open-source/privacy message as
pgNimbus. It has a silent stereo AAC track, so it works with autoplay muted.
The thumbnail is a frame from the first scene. Both images are 1920×1080 PNGs;
the video is 1920×1080 H.264 MP4.

The hero image uses pgNimbus's navy background and right-hand app placement,
with the left third clear for the Store's own title and install button. It has
no added wordmark or marketing text. See [the media README](../README.md) for
sources, generation commands and the upload checklist.

## Copyright and trademark info

```text
Copyright (c) 2026 Shman4ik. Released under the MIT license.
```

## Notes for certification

Partner Center → Submission options → Notes for certification:

```text
kubeNimbus is a Kubernetes client, and no Kubernetes cluster is needed to test it. On a machine with no kubeconfig the first screen offers "Explore demo cluster": press it. The demo is sample data built into the app; it makes no network connection and needs no credentials or account. In the demo, browse the Applications list and open an application with Enter, open Resources (top bar, next to Applications), open a Pod and its logs, and press Ctrl+K for the command palette. Exec, port-forward and YAML apply need a real cluster and say so in the demo.

The app makes no network connection other than to the Kubernetes API servers of the contexts the user opens, and collects and sends no data of its own. The privacy policy (Properties page, and About box → Privacy policy) describes what is stored on the device.

The package uses the runFullTrust capability because the app is a native desktop program (NativeAOT, no packaged-app runtime). It runs the credential programs a user's own kubeconfig names (for example aws or kubelogin) and can open the user's terminal, as kubectl does.
```

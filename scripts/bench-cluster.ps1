#!/usr/bin/env pwsh
<#
.SYNOPSIS
    Brings up a k3s cluster filled like a busy production one, for the startup benchmark.

.DESCRIPTION
    The sandbox is too small to show what a first screen costs on a real cluster: its whole pod
    list is 290 KB. This makes a second, separate container (kubenimbus-bench) with 300
    Deployments in 30 namespaces, ten revisions each (3,000 ReplicaSets) and 1,500 pods, which
    are about 60 MB of list JSON. The pods ask for a node that does not exist, so they stay
    Pending and cost no CPU. Filling it takes about a quarter of an hour.

    Two k3s containers do not run side by side under Docker Desktop: stop the sandbox first
    (docs/engineering/startup-performance.md says how to run the benchmark).

.EXAMPLE
    ./scripts/bench-cluster.ps1
.EXAMPLE
    ./scripts/sandbox-down.ps1 -Name kubenimbus-bench
#>
[CmdletBinding()]
param(
    [string]$Name = 'kubenimbus-bench',
    [int]$Port = 6552,
    [int]$Deployments = 300,
    [int]$Revisions = 10,
    [int]$Replicas = 5
)

$ErrorActionPreference = 'Stop'

& (Join-Path $PSScriptRoot 'sandbox-up.ps1') -Name $Name -Port $Port -SkipApps

function Get-Manifest([int]$Revision, [int]$ReplicaCount) {
    $items = [System.Collections.Generic.List[object]]::new()
    foreach ($n in 0..29) {
        $items.Add(@{ apiVersion = 'v1'; kind = 'Namespace'; metadata = @{ name = 'team-{0:d2}' -f $n } })
    }

    foreach ($i in 0..($Deployments - 1)) {
        $service = 'service-{0:d3}' -f $i
        $team = 'team-{0:d2}' -f ($i % 30)
        $labels = @{
            'app.kubernetes.io/name' = $service; 'app.kubernetes.io/instance' = $service
            'app.kubernetes.io/part-of' = $team; 'app.kubernetes.io/managed-by' = 'Helm'
        }
        $variables = @(0..19 | ForEach-Object {
            @{ name = "SETTING_${_}_$($service.ToUpperInvariant().Replace('-', '_'))"; value = "https://$service-$_.internal.example.com/api/v$_" }
        })
        $probe = @{ httpGet = @{ path = '/healthz'; port = 8080 }; periodSeconds = 10; timeoutSeconds = 3 }
        $containers = @('app', 'sidecar' | ForEach-Object {
            @{
                name = $_; image = "registry.example.com/team/$service/${_}:1.0.$Revision"; env = $variables
                livenessProbe = $probe; readinessProbe = $probe
                resources = @{ requests = @{ cpu = '1m'; memory = '1Mi' }; limits = @{ cpu = '1'; memory = '512Mi' } }
                volumeMounts = @(@{ name = 'cfg'; mountPath = '/etc/cfg' })
            }
        })
        $items.Add(@{
            apiVersion = 'apps/v1'; kind = 'Deployment'
            metadata = @{ name = $service; namespace = $team; labels = $labels }
            spec = @{
                replicas = $ReplicaCount; revisionHistoryLimit = $Revisions
                selector = @{ matchLabels = @{ 'app.kubernetes.io/name' = $service } }
                template = @{
                    metadata = @{ labels = $labels; annotations = @{ 'checksum/config' = '{0:d64}' -f $Revision } }
                    spec = @{
                        nodeSelector = @{ bench = 'none' }; containers = $containers
                        volumes = @(@{ name = 'cfg'; configMap = @{ name = $service } })
                    }
                }
            }
        })
    }

    @{ apiVersion = 'v1'; kind = 'List'; items = $items } | ConvertTo-Json -Depth 20 -Compress
}

function Wait-ForCount([string]$Resource, [int]$Count) {
    while ($true) {
        $found = @(docker exec $Name kubectl get $Resource -A --no-headers 2>$null | Select-String 'service-').Count
        if ($found -ge $Count) { return }
        Write-Host "    $found of $Count $Resource"
        Start-Sleep 10
    }
}

foreach ($revision in 1..$Revisions) {
    Write-Host "==> Revision $revision of $Revisions"
    $replicaCount = if ($revision -eq $Revisions) { $Replicas } else { 0 }
    Get-Manifest $revision $replicaCount |
        docker exec -i $Name kubectl apply --server-side --force-conflicts -f - | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "kubectl apply failed for revision $revision" }
    Wait-ForCount 'replicasets' ($Deployments * $revision)
}

Wait-ForCount 'pods' ($Deployments * $Replicas)
Write-Host 'The benchmark cluster is full.' -ForegroundColor Green

<#
.SYNOPSIS
  Runs the server test projects with several `dotnet test` processes at a time and prints one combined log.
.DESCRIPTION
  Safe side by side: every project creates its own HccTest_<time>_<guid> database, listens on port 0 and uses GUID temp folders.
  Needs a finished `dotnet build` (it runs with --no-build). Call it through Invoke-Serialized.ps1, which holds the heavy-job lock.
  Every project runs even when another one fails. Exit 0 only when every project exited 0 and wrote its own trx file.
.EXAMPLE
  pwsh -NoProfile -File tools\Run-ServerTests.ps1 -Prod "<repo>\08 Production" -OutDir "<repo>\.scratch\st" -Workers 3 -Projects Hcc.Invoices.Tests,Hcc.Billing.Tests
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Prod,
    [Parameter(Mandatory)][string]$OutDir,
    [ValidateRange(1, 4)][int]$Workers = 3,
    [string[]]$Projects = @()
)
$ErrorActionPreference = 'Stop'
$Projects = @($Projects | ForEach-Object { $_ -split '[,; ]+' } | Where-Object { $_ })   # -File passes a comma list as one string
$all = @(Get-ChildItem -LiteralPath (Join-Path $Prod 'tests') -Directory | Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName "$($_.Name).csproj") } | ForEach-Object Name)
foreach ($p in $Projects) { if ($p -notin $all) { throw "Unknown test project '$p'." } }
$todo = if ($Projects.Count) { @($Projects | Select-Object -Unique) } else { $all }
# The longest first, so that no long project is left running alone at the end.
$long = 'Integration', 'Counter', 'Invoices', 'Closing', 'Customers', 'Stays', 'Operations', 'Groups', 'Ota', 'Import', 'Accounting', 'Reporting', 'Documents', 'Yield', 'Compliance' | ForEach-Object { "Hcc.$_.Tests" }
$queue = [System.Collections.Generic.Queue[string]]::new()
@($long | Where-Object { $_ -in $todo }) + @($todo | Where-Object { $_ -notin $long }) | ForEach-Object { $queue.Enqueue($_) }
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$running = [System.Collections.Generic.List[object]]::new()
$bad = [System.Collections.Generic.List[string]]::new()
$start = Get-Date
try {
    while ($queue.Count -or $running.Count) {
        while ($queue.Count -and $running.Count -lt $Workers) {
            $n = $queue.Dequeue()
            $log = Join-Path $OutDir "$n.log"
            $trx = Join-Path $OutDir "$n.trx"
            if (Test-Path -LiteralPath $trx) { Remove-Item -LiteralPath $trx }   # an old result must never count as this run's
            $a = "test `"tests\$n\$n.csproj`" --no-build -maxcpucount:1 -nologo --logger `"trx;LogFileName=$n.trx`" --results-directory `"$OutDir`""
            $proc = Start-Process dotnet -ArgumentList $a -WorkingDirectory $Prod -NoNewWindow -PassThru -RedirectStandardOutput $log -RedirectStandardError "$log.err"
            $null = $proc.Handle   # keeps ExitCode readable after the process ends
            $running.Add([pscustomobject]@{ Name = $n; Proc = $proc; Log = $log; Trx = $trx; At = Get-Date })
        }
        Start-Sleep -Milliseconds 500
        foreach ($r in @($running | Where-Object { $_.Proc.HasExited })) {
            $r.Proc.WaitForExit()
            Get-Content -LiteralPath $r.Log
            Get-Content -LiteralPath "$($r.Log).err"
            $code = $r.Proc.ExitCode
            $hasTrx = Test-Path -LiteralPath $r.Trx
            if ($code -ne 0 -or -not $hasTrx) { $bad.Add($r.Name) }
            '== {0} exit {1}{2} after {3:n0}s' -f $r.Name, $code, $(if ($hasTrx) { '' } else { ' (NO TRX)' }), ((Get-Date) - $r.At).TotalSeconds
            [void]$running.Remove($r)
        }
    }
}
finally { foreach ($r in $running) { try { $r.Proc.Kill($true) } catch { } } }
'== {0} project(s), {1} failed{2}, {3:n0}s with {4} worker(s)' -f $todo.Count, $bad.Count, $(if ($bad.Count) { ': ' + ($bad -join ', ') } else { '' }), ((Get-Date) - $start).TotalSeconds, $Workers
exit $(if ($bad.Count) { 1 } else { 0 })

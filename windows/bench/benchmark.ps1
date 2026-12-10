param(
    [int] $Trials = 5,
    [Parameter(Mandatory)] [string] $Media,
    [string] $SerialPort
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type -Namespace Bench -Name User32 -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern System.IntPtr GetForegroundWindow();
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern bool PostMessage(System.IntPtr hwnd, uint message, System.IntPtr wparam, System.IntPtr lparam);
'@

$script:serial = if ($SerialPort) { [IO.Ports.SerialPort]::new($SerialPort, 115200) }
function Report($message) {
    $message | Write-Host
    if ($script:serial) { $script:serial.WriteLine("BENCH: " + $message) }
}
$repo = (Resolve-Path -LiteralPath $Media).Path
$work = 'C:\Mantis QA'
$fixture = Join-Path $repo 'REFERENCE.DB'
$native = Join-Path $work 'win-x64\Mantis.Desktop.exe'
$legacy = Join-Path $env:ProgramFiles 'Mantis 2.0\Mantis.exe'
$node = Join-Path (Split-Path $legacy) 'node.exe'
$nativeData = Join-Path $env:LOCALAPPDATA 'Mantis Windows Native\Archivi'
$legacyData = Join-Path $env:LOCALAPPDATA 'Mantis 2.0\data'
$stages = Join-Path $work 'stages.csv'
$samples = Join-Path $work 'samples.csv'
$sentinel = Join-Path $work 'qa-owned.txt'

function Reset-Database($directory, $name) {
    [void] (New-Item $directory -ItemType Directory -Force)
    $target = Join-Path $directory $name
    foreach ($suffix in @('-wal','-shm','-journal')) {
        if (Test-Path -LiteralPath ($target + $suffix)) {
            throw "Unexpected SQLite sidecar after application exit: $suffix"
        }
    }
    Copy-Item -LiteralPath $fixture -Destination $target -Force
    (Get-Item -LiteralPath $target).IsReadOnly = $false
}
function Find-Element($root, $property, $value) {
    $condition = [Windows.Automation.PropertyCondition]::new($property, $value)
    $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
}
function Find-Id($root, $id) {
    Find-Element $root ([Windows.Automation.AutomationElement]::AutomationIdProperty) $id
}
function Find-Name($root, $name) {
    Find-Element $root ([Windows.Automation.AutomationElement]::NameProperty) $name
}
function Wait-Until($description, [scriptblock] $check) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        $value = & $check
        if ($value) { return $value }
        Start-Sleep -Milliseconds 120
    } while ($timer.Elapsed.TotalSeconds -lt 30)
    throw "Timeout: $description"
}
function Write-Stage($trial, $phase) {
    $line = 'native,{0},{1},{2}' -f $trial,$phase,([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds())
    [IO.File]::AppendAllText($stages, $line + [Environment]::NewLine)
}
function Start-Native {
    $script:mantis = Start-Process $native -PassThru
    Wait-Until 'operational native window' {
        $script:mantis.Refresh()
        if ($script:mantis.HasExited) { throw "Native launcher exited $($script:mantis.ExitCode)" }
        if ($script:mantis.MainWindowHandle -ne [IntPtr]::Zero) {
            $window = [Windows.Automation.AutomationElement]::FromHandle($script:mantis.MainWindowHandle)
            $list = Find-Id $window 'TournamentList'
            if ($list -and $list.Current.IsEnabled) {
                if (Find-Name $list 'Swiss sintetico') { $window }
            }
        }
    }
}
function Stop-Native {
    if ($script:mantis -and !$script:mantis.HasExited) {
        [void] $script:mantis.CloseMainWindow()
        if (!$script:mantis.WaitForExit(10000)) { throw 'Native app failed to close' }
    }
}
function Select-Tournament($window) {
    $item = Find-Name (Find-Id $window 'TournamentList') 'Swiss sintetico'
    $walker = [Windows.Automation.TreeWalker]::ControlViewWalker
    $pattern = $null
    while ($item) {
        if ($item.TryGetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern, [ref]$pattern)) { break }
        $item = $walker.GetParent($item)
    }
    if (!$pattern) { throw 'Tournament list item is not selectable' }
    $pattern.Select()
    [void] (Wait-Until 'native matches displayed' {
        Find-Name (Find-Id $window 'MatchesGrid') 'Delta Test'
    })
}
function Assert-Standings($window) {
    [void] (Wait-Until 'Delta in native standings' {
        Find-Name (Find-Id $window 'StandingsGrid') 'Delta Test'
    })
}
function Run-Native($trial) {
    $script:mantis = $null
    Write-Stage $trial 'start'
    try {
        $window = Start-Native
        Write-Stage $trial 'idle'
        Start-Sleep -Milliseconds 3200
        Write-Stage $trial 'open'
        Select-Tournament $window
        Start-Sleep -Milliseconds 2400
        Write-Stage $trial 'result'
        $grid = Find-Id $window 'MatchesGrid'
        $condition = [Windows.Automation.PropertyCondition]::new(
            [Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::DataItem)
        $rows = $grid.FindAll([Windows.Automation.TreeScope]::Descendants, $condition)
        if ($rows.Count -ne 2) { throw "Expected two matches, got $($rows.Count)" }
        $rows.Item(1).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $button = Wait-Until 'winner command' {
            $control = Find-Id $window 'SecondWinnerButton'
            if ($control.Current.IsEnabled) { $control }
        }
        $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        $confirm = Wait-Until 'native result confirmation' {
            $handle = [Bench.User32]::GetForegroundWindow()
            if ($handle -ne [IntPtr]::Zero) {
                $dialog = [Windows.Automation.AutomationElement]::FromHandle($handle)
                if ($dialog.Current.ProcessId -eq $script:mantis.Id -and $dialog.Current.Name -eq 'Risultato Swiss') {
                    $handle
                }
            }
        }
        if (![Bench.User32]::PostMessage($confirm, 0x0111, [IntPtr]6, [IntPtr]::Zero)) {
            throw 'Cannot confirm native result'
        }
        Assert-Standings $window
        Start-Sleep -Milliseconds 2400
        Write-Stage $trial 'standings'
        Assert-Standings $window
        Start-Sleep -Milliseconds 2400
        Write-Stage $trial 'closing'
        Stop-Native
        Write-Stage $trial 'reopen'
        $window = Start-Native
        Select-Tournament $window
        Assert-Standings $window
        Start-Sleep -Milliseconds 2400
    } finally {
        Write-Stage $trial 'end'
        Stop-Native
    }
}
function Report-Artifact($name, $file) {
    if (!$script:serial -or !(Test-Path -LiteralPath $file)) { return }
    $bytes = [IO.File]::ReadAllBytes($file)
    $script:serial.WriteLine("BENCH_FILE " + $name + ' ' + [Convert]::ToBase64String($bytes))
}

$job = $null
if ($script:serial) { $script:serial.Open() }
try {
    $os = Get-CimInstance Win32_OperatingSystem
    Report ("OS " + $os.Caption + ' ' + $os.Version + ' ' + $os.BuildNumber + ' ' + $os.OSArchitecture)
    if (!(Test-Path -LiteralPath $sentinel)) {
        if ((Test-Path $nativeData) -or (Test-Path $legacyData)) { throw 'Profiles are not disposable' }
        [void](New-Item $work -ItemType Directory -Force)
        Copy-Item -LiteralPath (Join-Path $repo 'win-x64') -Destination $work -Recurse
        $options = @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/TASKS=desktopicon,startmenuicon')
        $install = Start-Process -FilePath (Join-Path $repo 'SETUP.EXE') -Verb RunAs -Wait -PassThru -ArgumentList $options
        if ($install.ExitCode -ne 0) { throw "Reference installer exited $($install.ExitCode)" }
        Set-Content -LiteralPath $sentinel -Value 'Disposable synthetic benchmark'
    }
    Report ("Fixture SHA-256 " + (Get-FileHash -LiteralPath $fixture).Hash)
    Set-Content -LiteralPath $stages -Value 'variant,trial,phase,unix_ms' -Encoding ASCII
    if (Test-Path -LiteralPath $samples) { Remove-Item -LiteralPath $samples }
    $job = Start-Job -ArgumentList $samples -ScriptBlock {
        param($output)
        $ErrorActionPreference = 'Stop'
        while ($true) {
            $time = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
            $processes = @(Get-CimInstance Win32_Process -Property Name,ProcessId,ParentProcessId)
            $root = $processes | Where-Object Name -In 'Mantis.exe', 'Mantis.Desktop.exe' | Select-Object -First 1
            if ($root) {
                $ids = @([int]$root.ProcessId)
                do {
                    $descendants = @($processes | Where-Object {
                        $_.ProcessId -notin $ids -and $_.ParentProcessId -in $ids
                    })
                    $ids += @($descendants | ForEach-Object { [int]$_.ProcessId })
                } while ($descendants.Count -gt 0)
                $map = @{}
                foreach ($entry in $processes) { $map[[int]$entry.ProcessId] = $entry.Name }
                Get-CimInstance Win32_PerfFormattedData_PerfProc_Process |
                    Where-Object IDProcess -In $ids | ForEach-Object {
                        [pscustomobject]@{
                            unix_ms = $time; root = $root.Name; pid = $_.IDProcess
                            process = $map[[int]$_.IDProcess]; private_ws = $_.WorkingSetPrivate; private_bytes = $_.PrivateBytes
                        }
                    } | Export-Csv -LiteralPath $output -Append -NoTypeInformation
            }
            Start-Sleep -Milliseconds 350
        }
    }
    Start-Sleep -Seconds 2
    for ($trial = 1; $trial -le $Trials; ++$trial) {
        Report "trial $trial native"
        Reset-Database $nativeData 'fixture.db'
        [IO.File]::WriteAllText((Join-Path $nativeData 'archivio-attivo.txt'), 'fixture.db')
        Run-Native $trial
        Report "trial $trial legacy"
        Reset-Database $legacyData 'mantis.db'
        & $node (Join-Path $PSScriptRoot 'legacy.mjs') $legacy $legacyData $stages $trial
        if ($LASTEXITCODE -ne 0) { throw "Legacy scenario exited $LASTEXITCODE" }
        if ($job.State -ne 'Running') {
            Receive-Job $job
            throw "Collector terminated unexpectedly"
        }
    }
    Report "PASS $Trials full trials per variant"
} catch {
    Report ('ERROR ' + ($_ | Out-String).Trim().Replace([Environment]::NewLine, ' '))
    throw
} finally {
    if ($job) { Stop-Job $job; Remove-Job $job }
    Report-Artifact 'stages.csv' $stages
    Report-Artifact 'samples.csv' $samples
    if ($script:serial) { $script:serial.Close() }
}

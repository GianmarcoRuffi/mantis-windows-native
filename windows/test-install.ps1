param(
    [Parameter(Mandatory)] [string] $Setup,
    [Parameter(Mandatory)] [string] $Fixture,
    [string] $InstallDir
)

$ErrorActionPreference = 'Stop'
$root = Join-Path $env:LOCALAPPDATA 'Mantis Windows Native'
$data = Join-Path $root 'Archivi'
$setup = (Resolve-Path -LiteralPath $Setup).Path
$fixture = (Resolve-Path -LiteralPath $Fixture).Path
$os = Get-CimInstance Win32_OperatingSystem
if (Get-NetAdapter -ErrorAction SilentlyContinue | Where-Object Status -eq 'Up') {
    throw 'Disabilita la rete nella VM prima del collaudo.'
}
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

$custom = ![string]::IsNullOrWhiteSpace($InstallDir)
if (!$custom) { $InstallDir = Join-Path $env:LOCALAPPDATA 'Programs\Mantis Windows Native' }
$exe = Join-Path $InstallDir 'Mantis.Desktop.exe'
if (Test-Path -LiteralPath $InstallDir) { throw 'Scegli una directory di installazione pulita.' }
if (Test-Path -LiteralPath $root) { throw 'Serve un profilo di collaudo senza dati nativi.' }

New-Item -ItemType Directory -Path $data -Force | Out-Null
$database = Join-Path $data 'collaudo.db'
Copy-Item -LiteralPath $fixture -Destination $database
(Get-Item -LiteralPath $database).IsReadOnly = $false
Set-Content -LiteralPath (Join-Path $data 'archivio-attivo.txt') -Value 'collaudo.db' -Encoding ASCII
$hash = (Get-FileHash -LiteralPath $database).Hash

function Install-App {
    $options = @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/TASKS=desktopicon')
    if ($custom) { $options += ('/DIR="' + $InstallDir + '"') }
    $run = Start-Process -FilePath $setup -PassThru -Wait -ArgumentList $options
    if ($run.ExitCode -ne 0 -or !(Test-Path -LiteralPath $exe)) { throw "Installazione fallita ($($run.ExitCode))." }
}
function Find-Id($rootElement, $id) {
    $condition = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    $rootElement.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
}
function Open-And-Close {
    $process = Start-Process -FilePath $exe -PassThru
    try {
        $timer = [Diagnostics.Stopwatch]::StartNew()
        $ready = $false
        $navigationInvoked = $false
        do {
            $process.Refresh()
            if ($process.HasExited) { throw "Avvio terminato ($($process.ExitCode))." }
            if ($process.MainWindowHandle -ne [IntPtr]::Zero) {
                $window = [Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
                if (!$navigationInvoked) {
                    $navigation = Find-Id $window 'NavTournaments'
                    if ($navigation -and $navigation.Current.IsEnabled) {
                        $navigation.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
                        $navigationInvoked = $true
                    }
                }
                if ($navigationInvoked) {
                    $list = Find-Id $window 'TournamentList'
                    $ready = $list -and $list.Current.IsEnabled
                }
            }
            if (!$ready) { Start-Sleep -Milliseconds 150 }
        } while (!$ready -and $timer.Elapsed.TotalSeconds -lt 30)
        if (!$ready) { throw 'La finestra del torneo non è diventata operativa.' }

        $tree = Get-CimInstance Win32_Process -Property Name,ProcessId,ParentProcessId
        $ids = @($process.Id)
        do {
            $children = @($tree | Where-Object { $_.ParentProcessId -in $ids -and $_.ProcessId -notin $ids })
            if ($children | Where-Object Name -In 'node.exe', 'msedgewebview2.exe') {
                throw 'Il processo nativo ha avviato Node o WebView2.'
            }
            $ids += @($children | ForEach-Object ProcessId)
        } while ($children.Count -gt 0)
    } finally {
        if (!$process.HasExited) {
            [void] $process.CloseMainWindow()
            if (!$process.WaitForExit(10000)) { throw 'La finestra non si è chiusa.' }
        }
    }
}
function Assert-Data {
    if ($hash -ne (Get-FileHash -LiteralPath $database).Hash) { throw 'Archivio di collaudo alterato.' }
}

Install-App
Open-And-Close
Assert-Data
Install-App
Open-And-Close
Assert-Data
$uninstall = Join-Path $InstallDir 'unins000.exe'
$result = Start-Process -FilePath $uninstall -Wait -PassThru -ArgumentList @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART')
if ($result.ExitCode -ne 0 -or (Test-Path -LiteralPath $exe)) { throw 'Disinstallazione fallita.' }
Assert-Data
"PASS $($os.Caption) $($os.Version), installazione/reinstallazione/disinstallazione offline, dati preservati"

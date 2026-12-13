param(
    [Parameter(Mandatory = $true)][string]$Native,
    [Parameter(Mandatory = $true)][string]$Fixture
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type -Namespace MantisQa -Name User32 -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern System.IntPtr GetForegroundWindow();
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern bool PostMessage(System.IntPtr hwnd, uint message, System.IntPtr wparam, System.IntPtr lparam);
'@

$profile = Join-Path $env:LOCALAPPDATA 'Mantis Windows Native\Archivi'
$selection = Join-Path $profile 'archivio-attivo.txt'
$filename = 'qa-enrollment-' + [Guid]::NewGuid().ToString('N') + '.db'
$database = Join-Path $profile $filename
$priorSelection = if (Test-Path -LiteralPath $selection) { [IO.File]::ReadAllBytes($selection) } else { $null }
$process = $null
$management = $null

function Wait-Until($description, [scriptblock] $check) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    do {
        $value = & $check
        if ($value) { return $value }
        Start-Sleep -Milliseconds 150
    } while ($clock.Elapsed.TotalSeconds -lt 45)
    throw "Timeout: $description"
}
function Find-Id($root, $id) {
    $condition = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
}
function Find-Name($root, $name) {
    $condition = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::NameProperty, $name)
    $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
}
function Find-RowByName($root, $name) {
    $condition = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::DataItem)
    foreach ($row in $root.FindAll([Windows.Automation.TreeScope]::Descendants, $condition)) {
        if (Find-Name $row $name) { return $row }
    }
}

try {
    if (Get-Process Mantis.Desktop -ErrorAction SilentlyContinue) {
        throw 'Chiudere le altre istanze native prima del test.'
    }
    if (!(Test-Path -LiteralPath $Native -PathType Leaf) -or !(Test-Path -LiteralPath $Fixture -PathType Leaf)) {
        throw 'Eseguibile o fixture mancanti.'
    }
    [void] (New-Item $profile -ItemType Directory -Force)
    Copy-Item -LiteralPath $Fixture -Destination $database
    (Get-Item -LiteralPath $database).IsReadOnly = $false
    [IO.File]::WriteAllText($selection, $filename)

    $script:process = Start-Process -FilePath $Native -PassThru
    $window = Wait-Until 'apertura della finestra principale' {
        $script:process.Refresh()
        if ($script:process.HasExited) { throw "App terminata: $($script:process.ExitCode)" }
        if ($script:process.MainWindowHandle -ne [IntPtr]::Zero) {
            [Windows.Automation.AutomationElement]::FromHandle($script:process.MainWindowHandle)
        }
    }
    $window.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState(
        [Windows.Automation.WindowVisualState]::Maximized)
    $navigation = Find-Id $window 'NavTournaments'
    if (!$navigation) { throw 'Navigazione tornei non trovata.' }
    $navigation.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    $list = Wait-Until 'apertura lista tornei' {
        $candidate = Find-Id $window 'TournamentList'
        if ($candidate -and $candidate.Current.IsEnabled -and (Find-Name $candidate 'Swiss sintetico')) {
            $candidate
        }
    }
    $row = Find-RowByName $list 'Swiss sintetico'
    $manage = Find-Name $row 'Gestisci torneo'
    if (!$manage) { throw 'Azione Gestisci non disponibile nella lista tornei.' }
    $manage.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    $script:management = Wait-Until 'apertura della finestra iscritti' {
        $handle = [MantisQa.User32]::GetForegroundWindow()
        if ($handle -ne [IntPtr]::Zero) {
            $candidate = [Windows.Automation.AutomationElement]::FromHandle($handle)
            if ($candidate.Current.ProcessId -eq $script:process.Id -and $candidate.Current.Name -eq 'Swiss sintetico') {
                $candidate
            }
        }
    }
    $roster = Find-Name $management 'Giocatori iscritti'
    if (!$roster) { throw 'Elenco iscritti non disponibile.' }
    $playerRow = Find-RowByName $roster 'Test Alfa'
    if (!$playerRow) { throw 'Riga di Test Alfa non disponibile.' }
    $drop = Find-Name $playerRow 'Drop Test Alfa'
    if (!$drop -or !$drop.Current.IsEnabled) {
        throw 'Azione Drop contestuale assente o disabilitata nella riga dell’iscritto.'
    }
    $drop.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    $confirmation = Wait-Until 'conferma drop' {
        $handle = [MantisQa.User32]::GetForegroundWindow()
        if ($handle -ne [IntPtr]::Zero -and $handle -ne $script:management.Current.NativeWindowHandle) {
            $candidate = [Windows.Automation.AutomationElement]::FromHandle($handle)
            if ($candidate.Current.ProcessId -eq $script:process.Id -and (Find-Name $candidate 'No')) {
                $candidate
            }
        }
    }
    if (![MantisQa.User32]::PostMessage($confirmation.Current.NativeWindowHandle, 0x0111, [IntPtr]7, [IntPtr]::Zero)) {
        throw 'Annullamento del drop di prova non riuscito.'
    }
    [void] (Wait-Until 'annullamento del drop senza modifiche' {
        $candidate = Find-RowByName (Find-Name $script:management 'Giocatori iscritti') 'Test Alfa'
        if ($candidate -and (Find-Name $candidate 'Drop Test Alfa')) { $candidate }
    })
    Write-Output 'PASS: azione Drop per iscritto e annullamento della conferma.'
} catch {
    Write-Host $_.ScriptStackTrace
    throw
} finally {
    if ($management) {
        try { $management.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close() } catch {}
    }
    if ($process -and !$process.HasExited) {
        [void] $process.CloseMainWindow()
        if (!$process.WaitForExit(10000)) { Stop-Process -Id $process.Id -Force }
    }
    if ($null -eq $priorSelection) { Remove-Item -LiteralPath $selection -Force -ErrorAction SilentlyContinue }
    else { [IO.File]::WriteAllBytes($selection, $priorSelection) }
    foreach ($suffix in @('', '-wal', '-shm', '-journal')) {
        Remove-Item -LiteralPath ($database + $suffix) -Force -ErrorAction SilentlyContinue
    }
}

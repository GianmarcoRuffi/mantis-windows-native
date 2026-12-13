param(
    [Parameter(Mandatory = $true)][string]$Native,
    [Parameter(Mandatory = $true)][string]$Fixture
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms
Add-Type -Namespace MantisQa -Name User32 -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern System.IntPtr GetForegroundWindow();
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern bool PostMessage(System.IntPtr hwnd, uint message, System.IntPtr wparam, System.IntPtr lparam);
'@

$profile = Join-Path $env:LOCALAPPDATA 'Mantis Windows Native\Archivi'
$selection = Join-Path $profile 'archivio-attivo.txt'
$filename = 'qa-correction-' + [Guid]::NewGuid().ToString('N') + '.db'
$database = Join-Path $profile $filename
$priorSelection = if (Test-Path -LiteralPath $selection) { [IO.File]::ReadAllBytes($selection) } else { $null }
$process = $null
$manager = $null
$dialog = $null

function Wait-Until($description, [scriptblock]$check) {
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

function Find-MatchResult($window, $result) {
    $grid = Find-Id $window 'MatchesGrid'
    if ($grid) { Find-Name $grid $result }
}

function Find-Button($root, $pattern) {
    $condition = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Button)
    $buttons = $root.FindAll([Windows.Automation.TreeScope]::Descendants, $condition)
    foreach ($button in $buttons) {
        if ($button.Current.Name -like $pattern) { return $button }
    }
}

function Find-Window($name, $processId) {
    $condition = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Window)
    $windows = [Windows.Automation.AutomationElement]::RootElement.FindAll(
        [Windows.Automation.TreeScope]::Descendants, $condition)
    foreach ($candidate in $windows) {
        if ($candidate.Current.ProcessId -eq $processId -and $candidate.Current.Name -eq $name) {
            return $candidate
        }
    }
}

function Find-CompletedMatch($window) {
    $grid = Find-Id $window 'MatchesGrid'
    $condition = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::DataItem)
    $rows = $grid.FindAll([Windows.Automation.TreeScope]::Descendants, $condition)
    foreach ($row in $rows) {
        if ((Find-Name $row 'Test Alfa') -and (Find-Name $row 'Test Beta')) { return $row }
    }
}

function Open-Correction($window) {
    $row = Find-CompletedMatch $window
    if (!$row) { throw 'Incontro Test Alfa - Test Beta non trovato.' }
    $row.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $button = Wait-Until 'azione Correggi' {
        $candidate = Find-Button $window '*Correggi*'
        if ($candidate -and $candidate.Current.IsEnabled) { $candidate }
    }
    $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    $script:dialog = Wait-Until 'dialogo Correggi esito' { Find-Window 'Correggi esito' $script:process.Id }
    $script:dialog
}

function Select-SecondWinner($correction) {
    $condition = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::ComboBox)
    $combo = $correction.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
    if (!$combo) { throw 'Selettore del vincitore non trovato.' }
    $combo.SetFocus()
    [Windows.Forms.SendKeys]::SendWait('{HOME}{DOWN}')
    [void] (Wait-Until 'dialogo Correggi esito dopo la selezione' {
        Find-Window 'Correggi esito' $script:process.Id
    })
}

function Confirm-Message($title, $excludedHandle = [IntPtr]::Zero) {
    $handle = Wait-Until "conferma $title" {
        $candidateHandle = [MantisQa.User32]::GetForegroundWindow()
        if ($candidateHandle -ne [IntPtr]::Zero -and $candidateHandle -ne $excludedHandle) {
            $candidate = [Windows.Automation.AutomationElement]::FromHandle($candidateHandle)
            if ($candidate.Current.ProcessId -eq $script:process.Id -and $candidate.Current.Name -eq $title) {
                $candidateHandle
            }
        }
    }
    if (![MantisQa.User32]::PostMessage($handle, 0x0111, [IntPtr]6, [IntPtr]::Zero)) {
        throw "Conferma $title non riuscita."
    }
}

function Close-Window($window) {
    if ($window) { $window.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close() }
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

    $process = Start-Process -FilePath $Native -PassThru
    $main = Wait-Until 'finestra principale' {
        $process.Refresh()
        if ($process.HasExited) { throw "App terminata: $($process.ExitCode)" }
        if ($process.MainWindowHandle -ne [IntPtr]::Zero) {
            $window = [Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
            $navigation = Find-Id $window 'NavTournaments'
            if ($navigation -and $navigation.Current.IsEnabled) { $window }
        }
    }
    $navigation = Find-Id $main 'NavTournaments'
    $navigation.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    [void] (Wait-Until 'fixture Swiss' {
        $list = Find-Id $main 'TournamentList'
        if ($list -and $list.Current.IsEnabled -and (Find-Name $list 'Swiss sintetico')) { $list }
    })
    [Windows.Forms.SendKeys]::SendWait('%i')
    $focused = [Windows.Automation.AutomationElement]::FocusedElement
    $walker = [Windows.Automation.TreeWalker]::ControlViewWalker
    while ($focused -and $focused.Current.AutomationId -ne 'TournamentList') { $focused = $walker.GetParent($focused) }
    if (!$focused) { throw 'La scorciatoia Alt+I non porta alla lista tornei.' }
    [Windows.Forms.SendKeys]::SendWait('{DOWN}')

    [void] (Wait-Until 'risultato iniziale 1-0' { Find-MatchResult $main '1–0' })
    $dialog = Open-Correction $main
    $cancel = Find-Button $dialog '*Annulla*'
    if (!$cancel) { throw 'Azione Annulla non trovata nel dialogo di correzione.' }
    $cancel.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    $dialog = $null
    [void] (Wait-Until 'chiusura dopo annullamento' { !(Find-Window 'Correggi esito' $process.Id) })
    [void] (Wait-Until 'risultato invariato dopo annullamento' { Find-MatchResult $main '1–0' })

    $dialog = Open-Correction $main
    Select-SecondWinner $dialog
    $confirm = Find-Button $dialog '*Conferma*'
    if (!$confirm) { throw 'Azione Conferma non trovata nel dialogo di correzione.' }
    $confirm.SetFocus()
    $correctionHandle = [IntPtr]$dialog.Current.NativeWindowHandle
    [void] [MantisQa.User32]::PostMessage($correctionHandle, 0x0100, [IntPtr]13, [IntPtr]::Zero)
    [void] [MantisQa.User32]::PostMessage($correctionHandle, 0x0101, [IntPtr]13, [IntPtr]::Zero)
    Confirm-Message 'Risultato'
    $dialog = $null
    [void] (Wait-Until 'risultato corretto 0-1' { Find-MatchResult $main '0–1' })

    $manage = Find-Button $main '*Gestisci torneo*'
    if (!$manage -or !$manage.Current.IsEnabled) { throw 'Gestisci torneo non disponibile.' }
    $manage.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    $manager = Wait-Until 'finestra di gestione' { Find-Window 'Swiss sintetico' $process.Id }
    $undo = Find-Button $manager '*Annulla ultima azione*'
    if (!$undo -or !$undo.Current.IsEnabled) { throw 'Annulla ultima azione non disponibile.' }
    $managerHandle = [IntPtr]$manager.Current.NativeWindowHandle
    $undo.SetFocus()
    [void] [MantisQa.User32]::PostMessage($managerHandle, 0x0100, [IntPtr]32, [IntPtr]::Zero)
    [void] [MantisQa.User32]::PostMessage($managerHandle, 0x0101, [IntPtr]32, [IntPtr]::Zero)
    Confirm-Message 'Swiss sintetico' $managerHandle
    $manager.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()
    $manager = $null
    [void] (Wait-Until 'ripristino del risultato 1-0' { Find-MatchResult $main '1–0' })
    Write-Output 'PASS: modifica risultato, annullamento della modifica e undo.'
} catch {
    Write-Host $_.ScriptStackTrace
    throw
} finally {
    Close-Window $dialog
    Close-Window $manager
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

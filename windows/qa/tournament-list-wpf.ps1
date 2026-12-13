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
$filename = 'qa-list-' + [Guid]::NewGuid().ToString('N') + '.db'
$database = Join-Path $profile $filename
$priorSelection = if (Test-Path -LiteralPath $selection) { [IO.File]::ReadAllBytes($selection) } else { $null }
$process = $null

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
function Stop-Native {
    if ($script:process -and !$script:process.HasExited) {
        [void] $script:process.CloseMainWindow()
        if (!$script:process.WaitForExit(10000)) { throw 'Chiusura della nativa non riuscita' }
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
    if ($window.Current.Name -ne 'Mantis 2.0') {
        throw "Titolo della finestra non conforme: $($window.Current.Name)"
    }
    $window.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState(
        [Windows.Automation.WindowVisualState]::Maximized)
    $navigation = Find-Id $window 'NavTournaments'
    if (!$navigation) { throw 'Navigazione tornei non trovata.' }
    $navigation.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    $list = Wait-Until 'apertura lista e caricamento fixture' {
        $candidate = Find-Id $window 'TournamentList'
        if ($candidate -and $candidate.Current.IsEnabled -and (Find-Name $candidate 'Swiss sintetico')) {
            $candidate
        }
    }

    $range = Find-Id $window 'TournamentPaginationRange'
    $page = Find-Id $window 'TournamentPageLabel'
    $previous = Find-Id $window 'TournamentPreviousPage'
    $next = Find-Id $window 'TournamentNextPage'
    if (!$range -or !$page -or !$previous -or !$next) {
        throw 'Controlli di paginazione tornei non disponibili.'
    }
    if ($range.Current.Name -notmatch '^1\D+25 di 26$' -or $page.Current.Name -ne 'Pagina 1 di 2') {
        throw "Prima pagina non conforme: '$($range.Current.Name)', '$($page.Current.Name)'."
    }
    if ($previous.Current.IsEnabled -or !$next.Current.IsEnabled) {
        throw 'Stato dei comandi della prima pagina non conforme.'
    }
    $next.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    [void] (Wait-Until 'navigazione alla seconda pagina' {
        $label = Find-Id $window 'TournamentPageLabel'
        if ($label -and $label.Current.Name -eq 'Pagina 2 di 2') { $label }
    })
    if ((Find-Id $window 'TournamentPaginationRange').Current.Name -notmatch '^26\D+26 di 26$' -or
        !(Find-Name (Find-Id $window 'TournamentList') 'Paginazione 25')) {
        throw 'La seconda pagina non mostra l’ultima voce della fixture.'
    }
    if (!$previous.Current.IsEnabled -or $next.Current.IsEnabled) {
        throw 'Stato dei comandi della seconda pagina non conforme.'
    }
    $previous.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    [void] (Wait-Until 'ritorno alla prima pagina' {
        $label = Find-Id $window 'TournamentPageLabel'
        if ($label -and $label.Current.Name -eq 'Pagina 1 di 2') { $label }
    })
    $list = Find-Id $window 'TournamentList'
    $delete = Find-Name $list 'Elimina torneo'
    if (!$delete -or !$delete.Current.IsEnabled) { throw 'Azione Elimina non disponibile nella lista tornei.' }
    $delete.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    $confirmation = Wait-Until 'conferma eliminazione' {
        $handle = [MantisQa.User32]::GetForegroundWindow()
        if ($handle -ne [IntPtr]::Zero) {
            $dialog = [Windows.Automation.AutomationElement]::FromHandle($handle)
            if ($dialog.Current.ProcessId -eq $script:process.Id -and $dialog.Current.Name -eq 'Elimina torneo') {
                $handle
            }
        }
    }
    if (![MantisQa.User32]::PostMessage($confirmation, 0x0111, [IntPtr]7, [IntPtr]::Zero)) {
        throw 'Annullamento della conferma eliminazione non riuscito.'
    }
    [void] (Wait-Until 'chiusura della conferma senza eliminazione' {
        if ([MantisQa.User32]::GetForegroundWindow() -eq $script:process.MainWindowHandle) { $true }
    })
    if ((Find-Id $window 'TournamentPaginationRange').Current.Name -notmatch '^1\D+25 di 26$') {
        throw 'L’annullamento ha modificato la lista tornei.'
    }

    $next = Find-Id $window 'TournamentNextPage'
    $next.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    [void] (Wait-Until 'riapertura della seconda pagina' {
        $label = Find-Id $window 'TournamentPageLabel'
        if ($label -and $label.Current.Name -eq 'Pagina 2 di 2') { $label }
    })
    $row = Find-RowByName (Find-Id $window 'TournamentList') 'Paginazione 25'
    if (!$row) { throw 'Riga di prova della seconda pagina non trovata.' }
    $delete = Find-Name $row 'Elimina torneo'
    if (!$delete) { throw 'Azione Elimina assente nella riga della seconda pagina.' }
    $delete.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    $confirmation = Wait-Until 'conferma eliminazione della riga di prova' {
        $handle = [MantisQa.User32]::GetForegroundWindow()
        if ($handle -ne [IntPtr]::Zero) {
            $dialog = [Windows.Automation.AutomationElement]::FromHandle($handle)
            if ($dialog.Current.ProcessId -eq $script:process.Id -and $dialog.Current.Name -eq 'Elimina torneo') {
                $handle
            }
        }
    }
    if (![MantisQa.User32]::PostMessage($confirmation, 0x0111, [IntPtr]6, [IntPtr]::Zero)) {
        throw 'Conferma eliminazione della riga sintetica non riuscita.'
    }
    [void] (Wait-Until 'aggiornamento della lista dopo eliminazione' {
        $label = Find-Id $window 'TournamentPageLabel'
        $range = Find-Id $window 'TournamentPaginationRange'
        if ($label -and $range -and $label.Current.Name -eq 'Pagina 1 di 1' -and
            $range.Current.Name -match '^1\D+25 di 25$') { $label }
    })
    if (Find-Name (Find-Id $window 'TournamentList') 'Paginazione 25') {
        throw 'La riga eliminata resta nella lista.'
    }
    Stop-Native
    Write-Output 'PASS: paginazione 25/26, conferma/annullamento Elimina e aggiornamento della lista.'
} catch {
    Write-Host $_.ScriptStackTrace
    throw
} finally {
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

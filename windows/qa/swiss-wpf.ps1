param(
    [Parameter(Mandatory = $true)][string]$Native,
    [Parameter(Mandatory = $true)][string]$Fixture,
    [int]$ExpectedTournamentCount = 1
)
# Run only in a dedicated Windows test profile. The selection file and all
# files created below are restored/removed when the test ends.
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
$filename = 'qa-' + [Guid]::NewGuid().ToString('N') + '.db'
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
function Find-MatchResult($window, $result) {
    $grid = Find-Id $window 'MatchesGrid'
    if ($grid) { Find-Name $grid $result }
}
function Open-Native {
    $script:process = Start-Process -FilePath $Native -PassThru
    Wait-Until 'finestra operativa e fixture caricata' {
        $script:process.Refresh()
        if ($script:process.HasExited) { throw "App terminata: $($script:process.ExitCode)" }
        if ($script:process.MainWindowHandle -ne [IntPtr]::Zero) {
            $window = [Windows.Automation.AutomationElement]::FromHandle($script:process.MainWindowHandle)
            $navigation = Find-Id $window 'NavTournaments'
            if ($navigation -and $navigation.Current.IsEnabled) { $window }
        }
    }
}
function Select-Fixture($window) {
    $navigation = Find-Id $window 'NavTournaments'
    $navigation.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    [void] (Wait-Until 'lista dei tornei' {
        $list = Find-Id $window 'TournamentList'
        if ($list -and $list.Current.IsEnabled) { Find-Name $list 'Swiss sintetico' }
    })
    if (!(Find-Name (Find-Id $window 'TournamentList') 'SWISS - CONSTRUCTED')) {
        throw 'Tipo e formato del torneo non presenti nella lista.'
    }
    $list = Find-Id $window 'TournamentList'
    $badge = Find-Id $list 'TournamentStatusBadge'
    if (!$badge) {
        $elements = $list.FindAll(
            [Windows.Automation.TreeScope]::Descendants,
            [Windows.Automation.Condition]::TrueCondition
        )
        foreach ($element in $elements) {
            $current = $element.Current
            if ($current.AutomationId -or $current.Name) {
                Write-Output "$($current.ControlType.ProgrammaticName) id='$($current.AutomationId)' name='$($current.Name)' height=$($current.BoundingRectangle.Height)"
            }
        }
        throw 'Badge stato torneo non disponibile in UI Automation.'
    }
    if ($badge.Current.BoundingRectangle.Height -ge 32) {
        throw 'Il badge stato torneo supera l’altezza compatta prevista.'
    }
    $manage = Find-Name (Find-Id $window 'TournamentList') 'Gestisci torneo'
    if (!$manage -or !$manage.Current.IsEnabled) { throw 'Azione Gestisci non disponibile nella lista tornei.' }
    $manage.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    [void] (Wait-Until 'incontri del turno' { Find-MatchResult $window 'Test Delta' })
}
function Stop-Native {
    if ($script:process -and !$script:process.HasExited) {
        [void] $script:process.CloseMainWindow()
        if (!$script:process.WaitForExit(10000)) { throw 'Chiusura della nativa non riuscita' }
    }
}
try {
    if (Get-Process Mantis.Desktop -ErrorAction SilentlyContinue) { throw 'Chiudere le altre istanze native prima del test.' }
    if (!(Test-Path -LiteralPath $Native -PathType Leaf) -or !(Test-Path -LiteralPath $Fixture -PathType Leaf)) {
        throw 'Eseguibile o fixture mancanti.'
    }
    [void] (New-Item $profile -ItemType Directory -Force)
    Copy-Item -LiteralPath $Fixture -Destination $database
    (Get-Item -LiteralPath $database).IsReadOnly = $false
    [IO.File]::WriteAllText($selection, $filename)
    $window = Open-Native
    if ($window.Current.Name -ne 'Mantis 2.0') {
        throw "Titolo della finestra non conforme: $($window.Current.Name)"
    }
    [void] (Wait-Until 'conteggi della dashboard' {
        $players = Find-Id $window 'DashboardPlayersCount'
        $tournaments = Find-Id $window 'DashboardTournamentsCount'
        if ($players -and $tournaments -and $players.Current.Name -eq '4' -and
            $tournaments.Current.Name -eq $ExpectedTournamentCount.ToString()) { $true }
    })
    $transform = $window.GetCurrentPattern([Windows.Automation.TransformPattern]::Pattern)
    $transform.Resize(780, 590)
    $playersButton = Find-Id $window 'NavPlayers'
    $bounds = $window.Current.BoundingRectangle
    $navBounds = $playersButton.Current.BoundingRectangle
    if ($navBounds.Left -lt $bounds.Left -or $navBounds.Right -gt $bounds.Right -or
        $navBounds.Top -lt $bounds.Top -or $navBounds.Bottom -gt $bounds.Bottom) {
        throw 'Navigazione fuori dalla finestra alla dimensione minima.'
    }
    $window.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState(
        [Windows.Automation.WindowVisualState]::Maximized)
    $playersButton.SetFocus()
    [Windows.Forms.SendKeys]::SendWait(' ')
    $playersWindow = Wait-Until 'apertura anagrafica' {
        $candidate = Find-Name ([Windows.Automation.AutomationElement]::RootElement) 'Anagrafica giocatori'
        if ($candidate -and $candidate.Current.ProcessId -eq $script:process.Id) { $candidate }
    }
    [void] (Wait-Until 'giocatori nella fixture' {
        $list = Find-Id $playersWindow 'PlayerList'
        if ($list) { Find-Name $list 'Alfa' }
    })
    $playersWindow.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()
    [Windows.Forms.SendKeys]::SendWait('%g')
    $ratingWindow = Wait-Until 'apertura della classifica generale da tastiera' {
        $condition = [Windows.Automation.PropertyCondition]::new(
            [Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Window)
        $windows = [Windows.Automation.AutomationElement]::RootElement.FindAll(
            [Windows.Automation.TreeScope]::Descendants, $condition)
        foreach ($candidate in $windows) {
            if ($candidate.Current.ProcessId -eq $script:process.Id -and $candidate.Current.Name -eq 'Classifica generale') {
                return $candidate
            }
        }
        $null
    }
    $ratingWindow.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()
    Select-Fixture $window
    $grid = Wait-Until 'incontri disponibili' {
        $control = Find-Id $window 'MatchesGrid'
        if ($control -and $control.Current.IsEnabled) { $control }
    }
    $condition = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::DataItem)
    $rows = $grid.FindAll([Windows.Automation.TreeScope]::Descendants, $condition)
    if ($rows.Count -ne 2) { throw "Attesi due incontri, trovati $($rows.Count)." }
    $rows.Item(1).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $button = Wait-Until 'azione secondo vincitore' {
        $control = Find-Id $window 'SecondWinnerButton'
        if ($control -and $control.Current.IsEnabled) { $control }
    }
    $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    $confirm = Wait-Until 'conferma del risultato' {
        $handle = [MantisQa.User32]::GetForegroundWindow()
        if ($handle -ne [IntPtr]::Zero) {
            $dialog = [Windows.Automation.AutomationElement]::FromHandle($handle)
            if ($dialog.Current.ProcessId -eq $script:process.Id -and $dialog.Current.Name -eq 'Risultato Swiss') { $handle }
        }
    }
    if (![MantisQa.User32]::PostMessage($confirm, 0x0111, [IntPtr]6, [IntPtr]::Zero)) { throw 'Conferma non riuscita.' }
    [void] (Wait-Until 'classifica aggiornata' { Find-Name (Find-Id $window 'StandingsGrid') 'Test Delta' })
    Stop-Native
    $window = Open-Native
    Select-Fixture $window
    [void] (Wait-Until 'classifica dopo riapertura' { Find-Name (Find-Id $window 'StandingsGrid') 'Test Delta' })
    Stop-Native

    $window = Open-Native
    Select-Fixture $window
    $timerNavigation = Find-Id $window 'NavTimer'
    if (!$timerNavigation) { throw 'Navigazione timer non trovata.' }
    $timerNavigation.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    $timerPage = Wait-Until 'pagina timer integrata' {
        $time = Find-Id $window 'TimerRemaining'
        if ($time -and !$time.Current.IsOffscreen) { $window }
    }
    $remaining = Wait-Until 'conto alla rovescia ampio' {
        $control = Find-Id $timerPage 'TimerRemaining'
        if ($control -and $control.Current.BoundingRectangle.Height -ge 180) { $control }
    }
    $windowBounds = $window.Current.BoundingRectangle
    if ($windowBounds.Width -lt 1000 -or $windowBounds.Height -lt 650) {
        throw 'La pagina timer non usa lo spazio disponibile della finestra.'
    }
    $tournamentName = Find-Id $timerPage 'TimerTournamentName'
    if (!$tournamentName -or $tournamentName.Current.Name -ne 'Swiss sintetico') {
        throw 'Il timer non mostra il torneo selezionato.'
    }
    $start = Find-Id $timerPage 'TimerStartButton'
    $back = Find-Id $timerPage 'TimerReturnButton'
    if (!$start -or !$back -or $back.Current.Name -ne 'Torna al torneo') {
        throw 'Avvio timer o ritorno al torneo mancante.'
    }
    $start.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    [void] (Wait-Until 'timer in corso' {
        $state = Find-Id $timerPage 'TimerStateLabel'
        if ($state -and $state.Current.Name -eq 'Timer in corso') { $state }
    })
    $beforeReturn = $remaining.Current.Name
    $back.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    [void] (Wait-Until 'ritorno alla console torneo' {
        $matches = Find-Id $window 'MatchesGrid'
        if ($matches -and !$matches.Current.IsOffscreen) { $matches }
    })
    $timerNavigation.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    $timerPage = Wait-Until 'riapertura timer persistente' {
        $time = Find-Id $window 'TimerRemaining'
        if ($time -and !$time.Current.IsOffscreen) { $window }
    }
    [void] (Wait-Until 'timer continua dopo il ritorno' {
        $state = Find-Id $timerPage 'TimerStateLabel'
        $time = Find-Id $timerPage 'TimerRemaining'
        if ($state -and $state.Current.Name -eq 'Timer in corso' -and
            $time -and $time.Current.Name -ne $beforeReturn) { $time }
    })
    $stop = Find-Id $timerPage 'TimerStopButton'
    if (!$stop -or !$stop.Current.IsEnabled) { throw 'Arresto timer non disponibile.' }
    $stop.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    Stop-Native
    Write-Output 'PASS: dashboard, anagrafica, risultato Swiss, timer a pagina intera e continuità.'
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

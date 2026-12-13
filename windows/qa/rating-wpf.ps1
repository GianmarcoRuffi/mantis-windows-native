param(
    [Parameter(Mandatory = $true)][string]$Native,
    [Parameter(Mandatory = $true)][string]$Fixture,
    [switch]$ConflictOnce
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

$profile = Join-Path $env:LOCALAPPDATA 'Mantis Windows Native - Collaudo\Archivi'
$selection = Join-Path $profile 'archivio-attivo.txt'
$filename = 'qa-' + [Guid]::NewGuid().ToString('N') + '.db'
$database = Join-Path $profile $filename
$priorSelection = if (Test-Path -LiteralPath $selection) { [IO.File]::ReadAllBytes($selection) } else { $null }
$process = $null
$tokenPath = Join-Path (Split-Path $profile -Parent) 'classifica.dpapi'
$priorToken = if (Test-Path -LiteralPath $tokenPath) { [IO.File]::ReadAllBytes($tokenPath) } else { $null }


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
    [Windows.Forms.SendKeys]::SendWait('%i')
    $focused = [Windows.Automation.AutomationElement]::FocusedElement
    $walker = [Windows.Automation.TreeWalker]::ControlViewWalker
    while ($focused -and $focused.Current.AutomationId -ne 'TournamentList') { $focused = $walker.GetParent($focused) }
    if (!$focused) { throw 'La scorciatoia Alt+I non porta alla lista tornei.' }
    [Windows.Forms.SendKeys]::SendWait('{DOWN}')
    [void] (Wait-Until 'incontri del turno' { Find-Name (Find-Id $window 'MatchesGrid') 'Test Delta' })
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
    Remove-Item -LiteralPath $tokenPath -Force -ErrorAction SilentlyContinue
    Copy-Item -LiteralPath $Fixture -Destination $database
    (Get-Item -LiteralPath $database).IsReadOnly = $false
    [IO.File]::WriteAllText($selection, $filename)
    $window = Open-Native
    $banner = Find-Id $window 'TestModeBanner'
    if (!$banner -or $banner.Current.IsOffscreen) { throw 'Usare esclusivamente la build di collaudo rating.' }
    [void] (Wait-Until 'conteggi della dashboard' {
        $players = Find-Id $window 'DashboardPlayersCount'
        $tournaments = Find-Id $window 'DashboardTournamentsCount'
        if ($players -and $tournaments -and $players.Current.Name -eq '4' -and $tournaments.Current.Name -eq '1') { $true }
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
    $manage = Wait-Until 'gestione torneo' { $x = Find-Name $window 'Gestisci torneo'; if ($x -and $x.Current.IsEnabled) { $x } }
    $manage.SetFocus(); [Windows.Forms.SendKeys]::SendWait(' ')
    $manager = Wait-Until 'finestra torneo' {
        $x = Find-Name ([Windows.Automation.AutomationElement]::RootElement) 'Swiss sintetico'
        if ($x -and $x.Current.ProcessId -eq $script:process.Id -and $x.Current.ControlType -eq [Windows.Automation.ControlType]::Window) { $x }
    }
    $close = Find-Name $manager 'Chiudi torneo'; $close.SetFocus(); [Windows.Forms.SendKeys]::SendWait(' ')
    $dialog = Wait-Until 'conferma chiusura' {
        $handle = [MantisQa.User32]::GetForegroundWindow()
        if ($handle -ne [IntPtr]::Zero -and $handle.ToInt64() -ne $manager.Current.NativeWindowHandle) { $handle }
    }
    [void] [MantisQa.User32]::PostMessage($dialog, 0x0111, [IntPtr]6, [IntPtr]::Zero)
    [void] (Wait-Until 'torneo chiuso' { $x = Find-Id $manager 'Feedback'; if ($x.Current.Name -eq 'Torneo chiuso.') { $true } })
    $publish = Find-Name $manager 'Pubblica risultati'; $publish.SetFocus(); [Windows.Forms.SendKeys]::SendWait(' ')
    [void] (Wait-Until 'token' { Find-Name ([Windows.Automation.AutomationElement]::RootElement) 'Token classifica' })
    [Windows.Forms.SendKeys]::SendWait('wrong{ENTER}')
    [void] (Wait-Until 'data pubblicazione' { Find-Name ([Windows.Automation.AutomationElement]::RootElement) 'Pubblica risultati' })
    [Windows.Forms.SendKeys]::SendWait('{ENTER}')
    [void] (Wait-Until 'token rifiutato' { Find-Name ([Windows.Automation.AutomationElement]::RootElement) 'Aggiorna token classifica' })
    [Windows.Forms.SendKeys]::SendWait('test{ENTER}')
    [void] (Wait-Until 'token aggiornato' { $x = Find-Id $manager 'Feedback'; if ($x.Current.Name -like 'Token aggiornato*') { $true } })
    $publish.SetFocus(); [Windows.Forms.SendKeys]::SendWait(' ')
    if ($ConflictOnce) {
        [void] (Wait-Until 'conflitto rating' { $x = Find-Id $manager 'Feedback'; if ($x.Current.Name -like 'La revisione online*') { $true } })
        $publish.SetFocus(); [Windows.Forms.SendKeys]::SendWait(' ')
        $confirmRevision = Wait-Until 'conferma revisione' {
            $handle = [MantisQa.User32]::GetForegroundWindow()
            if ($handle -ne [IntPtr]::Zero -and $handle.ToInt64() -ne $manager.Current.NativeWindowHandle) { $handle }
        }
        [void] [MantisQa.User32]::PostMessage($confirmRevision, 0x0111, [IntPtr]7, [IntPtr]::Zero)
        [void] (Wait-Until 'conflitto in attesa dopo annullamento' {
            $x = Find-Id $manager 'Feedback'
            if ($x.Current.Name -like 'La revisione online*') { $true }
        })
        $publish.SetFocus(); [Windows.Forms.SendKeys]::SendWait(' ')
        $confirmRevision = Wait-Until 'seconda conferma revisione' {
            $handle = [MantisQa.User32]::GetForegroundWindow()
            if ($handle -ne [IntPtr]::Zero -and $handle.ToInt64() -ne $manager.Current.NativeWindowHandle) { $handle }
        }
        [void] [MantisQa.User32]::PostMessage($confirmRevision, 0x0111, [IntPtr]6, [IntPtr]::Zero)
    }
    [void] (Wait-Until 'ricevuta rating' { $x = Find-Id $manager 'Feedback'; if ($x.Current.Name -eq 'Risultati pubblicati.') { $true } })
    Write-Output 'PASS: token rifiutato, sostituzione e invio al Worker isolato.'
    $manager.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()
    Stop-Native
    $window = Open-Native
    Select-Fixture $window
    [void] (Wait-Until 'classifica dopo riapertura' { Find-Name (Find-Id $window 'StandingsGrid') 'Test Delta' })
    Stop-Native
    Write-Output 'PASS: dashboard, anagrafica, dimensione minima, risultato Swiss e riapertura.'
} catch {
    Write-Host $_.ScriptStackTrace
    throw
} finally {
    if ($process -and !$process.HasExited) {
        [void] $process.CloseMainWindow()
        if (!$process.WaitForExit(10000)) { Stop-Process -Id $process.Id -Force }
    }
    if ($null -eq $priorToken) { Remove-Item -LiteralPath $tokenPath -Force -ErrorAction SilentlyContinue }
    else { [IO.File]::WriteAllBytes($tokenPath, $priorToken) }
    if ($null -eq $priorSelection) { Remove-Item -LiteralPath $selection -Force -ErrorAction SilentlyContinue }
    else { [IO.File]::WriteAllBytes($selection, $priorSelection) }
    foreach ($suffix in @('', '-wal', '-shm', '-journal')) {
        Remove-Item -LiteralPath ($database + $suffix) -Force -ErrorAction SilentlyContinue
    }
}

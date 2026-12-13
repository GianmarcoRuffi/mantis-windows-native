param(
    [Parameter(Mandatory = $true)][string]$Native,
    [Parameter(Mandatory = $true)][string]$Fixture
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms

$profile = Join-Path $env:LOCALAPPDATA 'Mantis Windows Native\Archivi'
$selection = Join-Path $profile 'archivio-attivo.txt'
$filename = 'qa-manual-' + [Guid]::NewGuid().ToString('N') + '.db'
$database = Join-Path $profile $filename
$priorSelection = if (Test-Path -LiteralPath $selection) { [IO.File]::ReadAllBytes($selection) } else { $null }
$process = $null
$manager = $null
$manualWindow = $null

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

function Find-List($root, $name) {
    $typeCondition = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::List)
    $nameCondition = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::NameProperty, $name)
    $condition = [Windows.Automation.AndCondition]::new($typeCondition, $nameCondition)
    $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
}

function Find-Button($root, $pattern) {
    $condition = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Button)
    $buttons = $root.FindAll([Windows.Automation.TreeScope]::Descendants, $condition)
    foreach ($button in $buttons) {
        if ($button.Current.Name -like $pattern) { return $button }
    }
}

function Get-ListItems($list) {
    $condition = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::ListItem)
    $list.FindAll([Windows.Automation.TreeScope]::Descendants, $condition)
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

function Invoke-Button($root, $pattern, $description) {
    $button = Wait-Until $description { Find-Button $root $pattern }
    $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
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
            [Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
        }
    }
    $navigation = Wait-Until 'navigazione tornei' {
        $control = Find-Id $main 'NavTournaments'
        if ($control -and $control.Current.IsEnabled) { $control }
    }
    $navigation.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    [void] (Wait-Until 'fixture Swiss sintetico' {
        $list = Find-Id $main 'TournamentList'
        if ($list -and $list.Current.IsEnabled -and (Find-Name $list 'Swiss sintetico')) { $list }
    })
    [Windows.Forms.SendKeys]::SendWait('%i')
    $focused = [Windows.Automation.AutomationElement]::FocusedElement
    $walker = [Windows.Automation.TreeWalker]::ControlViewWalker
    while ($focused -and $focused.Current.AutomationId -ne 'TournamentList') {
        $focused = $walker.GetParent($focused)
    }
    if (!$focused) { throw 'La scorciatoia Alt+I non porta alla lista tornei.' }
    [Windows.Forms.SendKeys]::SendWait('{DOWN}')

    Invoke-Button $main '*Gestisci torneo*' 'azione Gestisci torneo'
    $manager = Wait-Until 'finestra di gestione' { Find-Window 'Swiss sintetico' $process.Id }
    Invoke-Button $manager '*Abbinamenti man*uali*' 'azione abbinamenti manuali'
    $manualWindow = Wait-Until 'dialogo Abbinamenti manuali' { Find-Window 'Abbinamenti manuali' $process.Id }

    $pairings = Find-List $manualWindow 'Abbinamenti'
    if (!$pairings) { throw 'Lista degli abbinamenti non trovata.' }
    $available = Find-List $manualWindow 'Giocatori senza avversario / BYE'
    if (!$available) { throw 'Lista dei giocatori senza avversario non trovata.' }
    $split = Find-Button $manualWindow '*Split*'
    $pair = Find-Button $manualWindow '*Abbina*'
    $clear = Find-Button $manualWindow '*Svuota selezione*'
    if (!$split -or !$pair -or !$clear) { throw 'Azioni Split, Abbina o Svuota selezione mancanti.' }
    if (!$clear.Current.IsEnabled) { throw 'Svuota selezione deve restare disponibile anche senza selezioni.' }
    $emptyMessage = Find-Name $manualWindow 'Nessun giocatore da abbinare.'
    if (!$emptyMessage -or $emptyMessage.Current.IsOffscreen) { throw 'Messaggio di lista vuota mancante.' }
    if ((Get-ListItems $pairings).Count -ne 2 -or (Get-ListItems $available).Count -ne 0) {
        throw 'Stato iniziale inatteso per gli abbinamenti sintetici.'
    }

    $pairingItems = Get-ListItems $pairings
    $row = $pairingItems[0]
    $row.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $split.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    [void] (Wait-Until 'primo split' {
        (Get-ListItems $pairings).Count -eq 1 -and (Get-ListItems $available).Count -eq 2
    })
    $emptyMessage = Find-Name $manualWindow 'Nessun giocatore da abbinare.'
    if ($emptyMessage -and !$emptyMessage.Current.IsOffscreen) { throw 'Il messaggio di lista vuota non sparisce con i giocatori disponibili.' }

    $pairingItems = Get-ListItems $pairings
    $row = $pairingItems[0]
    $row.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $split.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    [void] (Wait-Until 'secondo split' {
        (Get-ListItems $pairings).Count -eq 0 -and (Get-ListItems $available).Count -eq 4
    })

    $availableItems = Get-ListItems $available
    $availableItems[0].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $availableItems[1].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).AddToSelection()
    if (!$clear.Current.IsEnabled) { throw 'Svuota selezione non si abilita dopo una selezione.' }
    if (!$pair.Current.IsEnabled) { throw 'Abbina non si abilita con due selezioni.' }
    $clear.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    [void] (Wait-Until 'svuotamento selezione' { !$pair.Current.IsEnabled })

    function Add-Pair($firstName, $secondName) {
        $items = Get-ListItems $available
        $first = $null
        $second = $null
        foreach ($item in $items) {
            if ($item.Current.Name -like "*$firstName*") { $first = $item }
            if ($item.Current.Name -like "*$secondName*") { $second = $item }
        }
        if (!$first -or !$second) { throw "Giocatori non trovati: $firstName, $secondName." }
        $first.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $second.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).AddToSelection()
        [void] (Wait-Until 'selezione di due giocatori' { $pair.Current.IsEnabled })
        $pair.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    }

    Add-Pair 'Test Alfa' 'Test Gamma'
    [void] (Wait-Until 'nuovo abbinamento' {
        (Get-ListItems $pairings).Count -eq 1 -and (Get-ListItems $available).Count -eq 2
    })

    Invoke-Button $manualWindow '*Salva ed esci*' 'azione Salva ed esci'
    [void] (Wait-Until 'chiusura del dialogo manuale' { !(Find-Window 'Abbinamenti manuali' $process.Id) })
    Invoke-Button $manager '*Abbinamenti man*uali*' 'riapertura abbinamenti manuali'
    $manualWindow = Wait-Until 'dialogo riaperto' { Find-Window 'Abbinamenti manuali' $process.Id }
    $pairings = Find-List $manualWindow 'Abbinamenti'
    $available = Find-List $manualWindow 'Giocatori senza avversario / BYE'
    $labels = (Get-ListItems $pairings) | ForEach-Object { $_.Current.Name }
    if ($labels.Count -ne 3 -or
        !($labels -match 'Test Alfa.*Test Gamma') -or !($labels -match 'Test Beta.*BYE') -or
        !($labels -match 'Test Delta.*BYE') -or
        (Get-ListItems $available).Count -ne 0) {
        throw 'Gli abbinamenti salvati non sono stati mantenuti alla riapertura.'
    }
    Invoke-Button $manualWindow '*Annulla*' 'azione Annulla'
    $manualWindow = $null
    Write-Output 'PASS: split, nuovi abbinamenti, salvataggio, riapertura e annullamento.'
} finally {
    Close-Window $manualWindow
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

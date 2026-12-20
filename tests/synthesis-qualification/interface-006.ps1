param([string]$LogName = 'interface-final.jsonl', [switch]$ModesOnly)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$scratch = (New-Item -ItemType Directory -Force (Join-Path $root ('.qualification-synthese-interface-' + [Guid]::NewGuid().ToString('N')))).FullName
$release = Join-Path $root 'Release\OpenDarkAI.Studio.exe'
$log = Join-Path $scratch ([IO.Path]::GetFileName($LogName))
$corpus = Get-Content -Encoding UTF8 -Raw (Join-Path $PSScriptRoot 'corpus-004.json') | ConvertFrom-Json

# Reuse the repository's Windows test primitives with this isolated suite's own scenarios.
$existing = Get-Content -Encoding UTF8 -Raw (Join-Path $root 'tests\studio-synthese.ps1')
$start = $existing.IndexOf('Add-Type -AssemblyName')
$end = $existing.IndexOf('$root=Split-Path')
. ([ScriptBlock]::Create($existing.Substring($start, $end - $start)))
$types = [Windows.Automation.ControlType]
$tree = [Windows.Automation.TreeScope]::Descendants
$start = $existing.IndexOf('function Wait-For')
$end = $existing.IndexOf('function Launch')
. ([ScriptBlock]::Create($existing.Substring($start, $end - $start)))

function Assert-Desktop {
    $current = Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops'
    if ($current.VirtualDesktopIDs.Length -lt 32 -or
        [Convert]::ToBase64String($current.CurrentVirtualDesktop) -ne
        [Convert]::ToBase64String([byte[]]$current.VirtualDesktopIDs[16..31])) { throw 'Bureau 2 inactif.' }
}
function Click($Window, $Name) {
    Assert-Desktop
    $item = Wait-For { Match $Window $Name $types::Button } $Name
    if (!$item.Current.IsEnabled) { throw "Action indisponible $Name" }
    $item.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Write-Proof($Name, $State, $Evidence) {
    @{ case = $Name; state = $State; evidence = $Evidence } | ConvertTo-Json -Compress -Depth 10 | Add-Content -LiteralPath $log -Encoding UTF8
    Write-Host "$Name $State"
}
function Check($Name, [scriptblock]$Action) {
    try { Assert-Desktop; $proof = & $Action; Write-Proof $Name 'PASS' $proof }
    catch { Write-Proof $Name 'FAIL' $_.Exception.Message }
}
function Norm([string]$Text) { $Text.Replace("`r`n", "`n") }
function Read-Main($Window) { Norm (Input $Window 'Réponse ou proposition').Current.Value }
function Summary-Mode($Window) {
    if (Match $Window 'Résumé rédigé et extraits signalés' $types::Text) { return 'mixte' }
    $method = All $Window | Where-Object { $_.Current.ControlType -eq $types::Text -and $_.Current.Name -like 'Rédigé avec Ollama*' } | Select-Object -First 1
    if ($method) {
        if ($method.Current.Name -match 'portion\(s\) présentée') { return 'mixte' }
        return 'rédigé'
    }
    [void](Text-Like $Window 'Extraits sélectionnés dans le texte, sans reformulation.*')
    return 'extractif'
}
function Wait-Result($Window, $Control, $Previous, [int]$Seconds = 120) {
    Wait-For {
        $value = Norm (Input $Window $Control).Current.Value
        if ($value -and $value -cne $Previous -and
            ((Match $Window 'Synthèse prête.' $types::Text) -or (Match $Window 'Synthèse incomplète.' $types::Text))) { $value }
    } "nouveau résultat $Control" $Seconds
}
function Assert-Facts($Text, $Facts) {
    foreach ($fact in $Facts) { if (!$Text.Contains($fact)) { throw "Fait absent $fact" } }
}
function Check-Clipboard($Window, $Action, [scriptblock]$Matches) {
    $prior = [Windows.Forms.Clipboard]::GetDataObject()
    try {
        Click $Window $Action
        Wait-For { $actual = Norm ([Windows.Forms.Clipboard]::GetText()); if (& $Matches $actual) { $actual } } $Action 10
    } finally {
        if ($prior) { [Windows.Forms.Clipboard]::SetDataObject($prior, $true) }
        else { [Windows.Forms.Clipboard]::Clear() }
    }
}
function Close-TestStudio($Process) {
    if ($Process -and !$Process.HasExited) { [void]$Process.CloseMainWindow(); [void]$Process.WaitForExit(9000) }
}
function Fresh-Port {
    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    $listener.Start()
    try { return $listener.LocalEndpoint.Port } finally { $listener.Stop() }
}
function Select-RealModel($Window) {
    Click $Window 'Assistant'
    try { [void](Text-Like $Window 'Ollama · connecté' 20) }
    catch {
        $status = All $Window | Where-Object { $_.Current.Name -match 'Ollama|Core|connexion|modèle' } |
            ForEach-Object { $_.Current.Name } | Select-Object -Unique
        Write-Proof 'configuration-ollama-reel' 'FAIL' $status
        throw
    }
    $combo = Wait-For { Match $Window 'Modèle conversationnel' $types::ComboBox } 'sélecteur de modèle'
    $popup = $combo.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern)
    [void](Wait-For {
        Assert-Desktop
        $popup.Expand()
        Start-Sleep -Milliseconds 160
        $choice = Match $Window 'qwen2.5:1.5b' $types::ListItem
        if ($choice) {
            $choice.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
            if ($popup.Current.ExpandCollapseState -eq [Windows.Automation.ExpandCollapseState]::Expanded) { $popup.Collapse() }
            return $true
        }
        if ($popup.Current.ExpandCollapseState -eq [Windows.Automation.ExpandCollapseState]::Expanded) { $popup.Collapse() }
    } 'modèle qwen2.5:1.5b vérifié dans Studio' 20)
    Write-Proof 'configuration-ollama-reel' 'PASS' @{ selected = 'qwen2.5:1.5b'; provider = 'Ollama'; modelSelectedInWindow = $true }
}

$p = $null
$down = $null
try {
    Assert-Desktop
    $profile = (New-Item (Join-Path $scratch 'profil-reel') -ItemType Directory -Force).FullName
    '{"Language":"fr","Draft":false}' | Set-Content -Encoding ASCII (Join-Path $profile 'studio-options.json')
    '{"ReadingSize":16,"ActionLabels":true}' | Set-Content -Encoding ASCII (Join-Path $profile 'appearance.json')
    '{"ChatModel":"qwen2.5:1.5b","AutoStart":false}' | Set-Content -Encoding ASCII (Join-Path $profile 'local-ai.json')
    $env:ODAI_STUDIO_QUALIFICATION = $profile
    $env:ODAI_PORT = (Fresh-Port).ToString()
    Remove-Item Env:ODAI_TOKEN -ErrorAction SilentlyContinue
    $p = Start-Process -FilePath $release -ArgumentList '--qualification-isolated' -PassThru
    $w = Ui-Window $p 'OpenDarkAI Studio'
    $valmont = ($corpus | Where-Object id -eq 'valmont').source
    $montbrun = ($corpus | Where-Object id -eq 'pluripage').source
    $atlas = ($corpus | Where-Object id -eq 'technique').source
    $expectedModes = @{ pluripage = 'mixte'; admin_portail = 'rédigé' }
    Select-RealModel $w
    Click $w 'Assistant'
    if ($ModesOnly) {
        Check 'extraction-volontaire-clavier' {
            $entry = $corpus | Where-Object id -eq 'admin_portail'
            (Input $w 'Votre texte').SetValue($entry.source)
            Click $w 'Synthèse'
            $written = Wait-Result $w 'Réponse ou proposition' ''
            if ((Summary-Mode $w) -ne 'rédigé') { throw 'Le candidat initial de Marivelle est extractif.' }
            Foreground $w
            $combo = Match $w 'Type de synthèse' $types::ComboBox
            $combo.SetFocus()
            Assert-Desktop
            [Windows.Forms.SendKeys]::SendWait('{F4}{HOME}{DOWN}{ENTER}')
            $method = Text-Like $w 'Extraits sélectionnés dans le texte, sans reformulation.*'
            $faithful = Read-Main $w
            if ($faithful -ceq $written) { throw 'Le mode est resté identique.' }
            foreach ($part in ($faithful -split '\n\n')) {
                if (!$entry.source.Contains($part)) { throw 'Extrait différent du texte original.' }
            }
            @{ priorMode = 'rédigé'; mode = 'extractif choisi'; method = $method.Current.Name; result = $faithful }
        }
        return
    }
    foreach ($entry in $corpus) {
        Check ("assistant-" + $entry.id) {
            $before = Read-Main $w
            $source = Norm $entry.source
            (Input $w 'Votre texte').SetValue($source)
            $timer = [Diagnostics.Stopwatch]::StartNew()
            Click $w 'Synthèse'
            $result = Wait-Result $w 'Réponse ou proposition' $before
            $timer.Stop()
            if ((Norm (Input $w 'Votre texte').Current.Value) -cne $source) { throw 'Source modifiée.' }
            $mode = Summary-Mode $w
            if ($mode -eq 'extractif') {
                foreach ($part in ($result -split '\n\n')) {
                    if (!$source.Contains($part)) { throw 'Extrait différent de la source.' }
                }
            }
            switch ($entry.id) {
                'valmont' { Assert-Facts $result @('48 000 visiteurs','420 000 €','2027','subvention') }
                'pluripage' { Assert-Facts $result @('18 600 visiteurs','21 200 visiteurs','dans ce budget','procédures de commande','extension envisagée') }
                'technique' { Assert-Facts $result @('24 V','65 °C','Ce contrôle reste à effectuer') }
                'narratif' { Assert-Facts $result @('une écolière est revenue','lui a rendu le carnet') }
                'dossier_long' { Assert-Facts $result @('accès par la cour','32 000 €','18 novembre 2027') }
                'chiffres_negations' { Assert-Facts $result @('restent à instruire','750 €','900 €') }
            }
            @{ mode = $mode; expectedMode = $expectedModes[$entry.id]; timeMs = $timer.ElapsedMilliseconds; clicks = 1;
               sourceLength = $source.Length; resultLength = $result.Length; originalIdentical = $true; result = $result }
        }
    }
    Check 'sources-et-copie' {
        $result = Read-Main $w
        $details = (Match $w 'Sources et passages exacts').GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern)
        if ($details.Current.ExpandCollapseState -ne [Windows.Automation.ExpandCollapseState]::Collapsed) { throw 'Sources déjà ouvertes.' }
        $details.Expand()
        $ref = Wait-For { All $w | Where-Object {$_.Current.ControlType -eq $types::ListItem -and $_.Current.Name -like '[[]1[]]*'} | Select-Object -First 1 } 'premier passage'
        $ref.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
        Click $w 'Ouvrir le passage source'
        $dialog = Ui-Window $p 'Passage dans le texte source'
        $preview = Norm (Input $dialog 'Passage dans le texte source').Current.Value
        $quote = ($preview -split '\n\n', 2)[-1].Trim()
        $source = Norm (Input $w 'Votre texte').Current.Value
        if (!$quote -or !$source.Contains($quote)) { throw 'Passage ouvert différent de la source.' }
        Click $dialog 'Fermer'
        $plain = Check-Clipboard $w 'Copier' { param($value) $value -ceq $result }
        $withSources = Check-Clipboard $w 'Copier avec les sources' { param($value) $value.Contains($result) -and $value.Contains($quote) }
        @{ exactQuote = $quote; defaultCollapsed = $true; plainMatches = $plain -ceq $result;
           sourcePresentInClipboard = $withSources.Contains($quote); clipboardWithSources = $withSources }
    }
    Check 'document-fichier-sans-index' {
        Click $w 'Documents'
        $profile = Join-Path $scratch 'profil-reel'
        $document = Join-Path $profile 'Valmont.txt'
        [IO.File]::WriteAllText($document, $valmont)
        Click $w 'Ouvrir un texte'
        $picker = Ui-Window $p 'Ouvrir un texte UTF-8'
        Foreground $picker
        $name = Wait-For { All $picker | Where-Object { $_.Current.ControlType -eq $types::Edit -and
            ($_.Current.AutomationId -eq '1148' -or $_.Current.Name -like 'Nom du fichier*') } | Select-Object -First 1 } 'nom du fichier'
        $name.SetFocus()
        $name.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($document)
        Assert-Desktop
        [Windows.Forms.SendKeys]::SendWait('{ENTER}')
        [void](Text-Like $w 'Document ouvert. Vous pouvez le synthétiser directement.')
        $timer = [Diagnostics.Stopwatch]::StartNew()
        Click $w 'Synthèse'
        $result = Wait-Result $w 'Résultat de synthèse' ''
        $timer.Stop()
        Assert-Facts $result @('48 000 visiteurs','420 000 €','2027','subvention')
        $documents = Match $w 'Documents de session' $types::List
        $indexed = if ($documents) { @(All $documents | Where-Object {$_.Current.ControlType -eq $types::ListItem}).Count } else { -1 }
        if ($indexed -ne 0) { throw "Nombre d'éléments de l'index $indexed." }
        if ((Norm (Input $w 'Texte du document').Current.Value) -cne (Norm $valmont)) { throw 'Source modifiée.' }
        @{ clicks = 1; indexedDocuments = $indexed; timeMs = $timer.ElapsedMilliseconds; result = $result }
    }

    Check 'extraction-volontaire' {
        Click $w 'Assistant'
        $before = Read-Main $w
        $entry = ($corpus | Where-Object id -eq 'admin_portail')
        (Input $w 'Votre texte').SetValue($entry.source)
        Click $w 'Synthèse'
        [void](Wait-Result $w 'Réponse ou proposition' $before)
        Choose-SummaryMode $w 'Synthèse fidèle'
        $method = Text-Like $w 'Extraits sélectionnés dans le texte, sans reformulation.*'
        $faithful = Read-Main $w
        foreach ($part in ($faithful -split '\n\n')) {
            if (!$entry.source.Contains($part)) { throw 'Extrait non littéral.' }
        }
        @{ mode = 'extractif choisi'; method = $method.Current.Name; result = $faithful }
    }
    Check 'annulation-reelle' {
        Click $w 'Assistant'
        $previous = Read-Main $w
        $long = (1..5 | ForEach-Object { "Dossier de la série $_.`n`n$montbrun" }) -join "`n`n"
        (Input $w 'Votre texte').SetValue($long)
        $timer = [Diagnostics.Stopwatch]::StartNew()
        Click $w 'Synthèse'
        [void](Text-Like $w 'Réponse en cours' 10)
        Click $w 'Arrêter'
        [void](Text-Like $w 'Traitement arrêté*' 15)
        $timer.Stop()
        Start-Sleep -Seconds 3
        if ((Read-Main $w) -cne $previous) { throw 'Résultat modifié après annulation.' }
        @{ started = $true; stopped = $true; previousIntact = $true; timeMs = $timer.ElapsedMilliseconds }
    }
    Close-TestStudio $p

    Assert-Desktop
    $profile = (New-Item (Join-Path $scratch 'profil-indisponible') -ItemType Directory -Force).FullName
    '{"Language":"fr","Draft":false}' | Set-Content -Encoding ASCII (Join-Path $profile 'studio-options.json')
    '{"ReadingSize":16,"ActionLabels":true}' | Set-Content -Encoding ASCII (Join-Path $profile 'appearance.json')
    $closedPort = Fresh-Port
    @{ ChatModel = 'qwen2.5:1.5b'; AutoStart = $false; OllamaAddress = "http://127.0.0.1:$closedPort" } |
        ConvertTo-Json -Compress | Set-Content -Encoding ASCII (Join-Path $profile 'local-ai.json')
    $env:ODAI_STUDIO_QUALIFICATION = $profile
    $env:ODAI_PORT = (Fresh-Port).ToString()
    Remove-Item Env:ODAI_TOKEN -ErrorAction SilentlyContinue
    $down = Start-Process -FilePath $release -ArgumentList '--qualification-isolated' -PassThru
    $d = Ui-Window $down 'OpenDarkAI Studio'
    Check 'ollama-indisponible' {
        (Input $d 'Votre texte').SetValue($atlas)
        Click $d 'Synthèse'
        $result = Wait-Result $d 'Réponse ou proposition' ''
        $status = Text-Like $d '*Synthèse fidèle affichée.*Aucun modèle conversationnel vérifié.*'
        Assert-Facts $result @('24 V','65 °C','Ce contrôle reste à effectuer')
        @{ localEndpointWithoutListener = $true; mode = (Summary-Mode $d); method = $status.Current.Name; result = $result }
    }
    Check 'resultat-incomplet-et-copie' {
        $before = Read-Main $d
        $long = 'Le portail est accessible à 9 h. ' + ('Les notices sont publiées en ligne. ' * 3500) +
            'Avant toute intervention, une consignation électrique est obligatoire.'
        if ($long.Length -le 120000) { throw 'Document de test trop court.' }
        (Input $d 'Votre texte').SetValue($long)
        Click $d 'Synthèse'
        $result = Wait-Result $d 'Réponse ou proposition' $before
        $status = Text-Like $d '*Synthèse partielle. Seul le début du texte a été traité.*'
        if (!$result.StartsWith('Synthèse incomplète.') -or $result.Contains('consignation électrique')) { throw 'Périmètre incomplet mal signalé.' }
        $plain = Check-Clipboard $d 'Copier' { param($value) $value -ceq $result }
        @{ sourceLength = $long.Length; method = $status.Current.Name; result = $result; clipboardStartsWithWarning = $plain.StartsWith('Synthèse incomplète.') }
    }
} finally {
    Close-TestStudio $p
    Close-TestStudio $down
}

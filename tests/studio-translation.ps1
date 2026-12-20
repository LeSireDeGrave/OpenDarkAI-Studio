param([ValidateSet('avant','temoin','reel')][string]$Mode = 'reel')
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$root = Split-Path -Parent $PSScriptRoot
$scratch = Join-Path (Join-Path $root '.qualification-traduction') ($Mode + '-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $scratch -Force | Out-Null
$types = [Windows.Automation.ControlType]
$any = [Windows.Automation.Condition]::TrueCondition
$tree = [Windows.Automation.TreeScope]::Descendants
$desktop = [Windows.Automation.AutomationElement]::RootElement

function Wait-For($Check, $Description, [int]$Seconds = 25) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    do {
        try { $value = & $Check; if ($value) { return $value } }
        catch [Windows.Automation.ElementNotAvailableException] { }
        catch [Runtime.InteropServices.COMException] { if ($_.Exception.HResult -ne -2147467259) { throw } }
        Start-Sleep -Milliseconds 100
    } while ($clock.Elapsed.TotalSeconds -lt $Seconds)
    throw "Non observé : $Description"
}
function Free-Port {
    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    $listener.Start()
    try { return $listener.LocalEndpoint.Port } finally { $listener.Stop() }
}
function Find($Name, $Type) {
    $window.FindAll($tree, $any) | Where-Object {
        $_.Current.Name -eq $Name -and (!$Type -or $_.Current.ControlType -eq $Type) -and !$_.Current.IsOffscreen
    } | Select-Object -First 1
}
function Click($Name) {
    $item = Wait-For {
        $button = Find $Name $types::Button
        if ($button -and $button.Current.IsEnabled) { $button }
    } $Name
    $item.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Edit($Name) {
    $item = Wait-For { Find $Name $types::Edit } $Name
    $item.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
}
function Target-Language($Name) {
    $combo = Wait-For { Find 'Langue cible de traduction' $types::ComboBox } 'sélecteur de traduction'
    $popup = $combo.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern)
    $option = Wait-For {
        if ($popup.Current.ExpandCollapseState -ne [Windows.Automation.ExpandCollapseState]::Expanded) { $popup.Expand() }
        Find $Name $types::ListItem
    } $Name
    $option.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    if ($popup.Current.ExpandCollapseState -eq [Windows.Automation.ExpandCollapseState]::Expanded) { $popup.Collapse() }
}
function Trace($File) {
    $path = Join-Path $scratch "$File.jsonl"
    if (Test-Path -LiteralPath $path) { Get-Content -LiteralPath $path -Encoding UTF8 | ConvertFrom-Json }
}
function Send-Text($Action, $Text, $ExpectedLanguage, [double]$Temperature, $ExpectedInstruction) {
    $count = @(Trace 'core-result').Count
    (Edit 'Votre texte').SetValue($Text)
    Click $Action
    [void](Wait-For { @(Trace 'core-result').Count -eq ($count + 1) } "$Action · trame finale" 80)
    $sent = @(Trace 'studio')[-1]
    $request = @(Trace 'ollama')[-1]
    $provider = @(Trace 'ollama-result')[-1]
    $core = @(Trace 'core-result')[-1]
    $result = Wait-For {
        $button = Find $Action $types::Button
        $answerBox = Find 'Réponse ou proposition' $types::Edit
        if ($button -and $button.Current.IsEnabled -and $answerBox) {
            $answer = $answerBox.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value
            if ($answer -and $answer -ceq $core.text) { $answer }
        }
    } "$Action · sortie affichée"
    if ($sent.model -ne 'qwen2.5:1.5b' -or $sent.provider -ne 'ollama-local' -or $sent.language -cne $ExpectedLanguage -or
        $sent.context -ne 4096 -or $sent.thinking -ne 'off' -or $sent.temperature -ne $Temperature -or
        $sent.messages.Count -ne 1 -or $sent.messages[0].role -ne 'user' -or $sent.messages[0].content -cne $Text) {
        throw "Paramètres Studio inattendus pour $Action."
    }
    if ($ExpectedInstruction -and $sent.system -notmatch $ExpectedInstruction) { throw "Instruction Studio inattendue pour $Action." }
    if (($Action -eq 'Envoyer') -and $sent.system) { throw "Instruction de transformation dans la conversation." }
    if ($request.model -ne $sent.model -or $request.think -ne $false -or $request.options.num_ctx -ne 4096 -or
        $request.options.temperature -ne $Temperature -or $request.messages.Count -ne 2 -or
        $request.messages[0].role -ne 'system' -or $request.messages[1].role -ne 'user' -or
        $request.messages[1].content -cne $Text -or $request.messages[0].content -notmatch "Langue de réponse : $ExpectedLanguage\." -or
        ($sent.system -and -not $request.messages[0].content.EndsWith($sent.system))) {
        throw "Paramètres reçus par Ollama inattendus pour $Action."
    }
    if ($core.reason -ne 'stop' -or $provider.reason -ne 'stop' -or $provider.text -cne $result -or
        (Edit 'Votre texte').Current.Value -cne $Text) { throw "Flux ou saisie modifié pour $Action." }
    if ($Action -ne 'Envoyer') {
        $original = Wait-For { Find 'Texte original' $null } 'historique de la saisie originale'
        $original.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
        if ((Edit 'Texte original').Current.Value -cne $Text) { throw "Original modifié pour $Action." }
    }
    return $result
}

$env:ODAI_PORT = Free-Port
$env:ODAI_TOKEN = [Guid]::NewGuid().ToString('N') + [Guid]::NewGuid().ToString('N')
$providerPort = Free-Port
$env:ODAI_STUDIO_QUALIFICATION = Join-Path $scratch 'profile'
New-Item -ItemType Directory -Path $env:ODAI_STUDIO_QUALIFICATION | Out-Null
$prefs = Join-Path $env:ODAI_STUDIO_QUALIFICATION 'settings.json'
$creativity = if ($Mode -eq 'temoin') { 0.4 } else { 0 }
$responseLanguage = if ($Mode -eq 'reel') { 'fr' } else { 'de' }
@{ Model = 'qwen2.5:1.5b'; Language = $responseLanguage; Context = 4096; Temperature = $creativity; TranslationLanguage = 'fr' } |
    ConvertTo-Json | Set-Content -Encoding ASCII $prefs
@{ Language = 'fr'; Draft = $false } | ConvertTo-Json |
    Set-Content -Encoding ASCII (Join-Path $env:ODAI_STUDIO_QUALIFICATION 'studio-options.json')
@{ ChatModel = 'qwen2.5:1.5b'; OllamaAddress = "http://127.0.0.1:$providerPort/"; AutoStart = $false } |
    ConvertTo-Json | Set-Content -Encoding ASCII (Join-Path $env:ODAI_STUDIO_QUALIFICATION 'local-ai.json')
$prefsHash = (Get-FileHash $prefs).Hash
$simulation = if ($Mode -eq 'temoin') { 'simulate' } else { 'real' }
$fixture = Start-Process (Get-Command python.exe).Source -WindowStyle Hidden -PassThru -ArgumentList (
    "-B `"$root\tests\studio-translation-probe.py`" `"$scratch`" $env:ODAI_PORT $providerPort $simulation")
$studio = $null
try {
    $credential = @{ Authorization = "Bearer $env:ODAI_TOKEN" }
    [void](Wait-For {
        try { Invoke-RestMethod "http://127.0.0.1:$env:ODAI_PORT/v1/instance" -Headers $credential -TimeoutSec 1 } catch { $false }
    } 'Core de recette')
    $studio = Start-Process (Join-Path $root 'Release\OpenDarkAI.Studio.exe') -ArgumentList '--qualification-isolated' -PassThru
    $window = Wait-For {
        $desktop.FindAll([Windows.Automation.TreeScope]::Children, $any) | Where-Object {
            $_.Current.ProcessId -eq $studio.Id -and $_.Current.Name -eq 'OpenDarkAI Studio'
        } | Select-Object -First 1
    } 'fenêtre Studio'
    [void](Wait-For { Find 'Ce modèle ne propose pas de Thinking.' $types::Text } 'modèle de recette')
    Target-Language 'Anglais'
    $reported = "Comment allez-vous aujourd'hui ?"
    if ($Mode -eq 'avant') {
        $answer = Send-Text 'Traduire' $reported 'en' 0 'Traduis dans la langue demandée'
        [pscustomobject]@{ action = 'Traduire'; langue = 'en'; texte = $reported; resultat = $answer } | ConvertTo-Json -Compress
    } else {
        $translationPattern = 'Translate .* into English'
        if ($Mode -eq 'temoin') {
            $text = 'Les portes du musée ferme à 18 heures.'
            $null = Send-Text 'Envoyer' 'Message fictif pour créer un historique.' 'de' $creativity $null
            $null = Send-Text 'Corriger' $text 'de' 0 'correcteur de copie'
            $null = Send-Text 'Reformuler' $text 'de' $creativity '^Reformule'
            $null = Send-Text 'Traduire' $text 'en' $creativity $translationPattern
            Click 'Paramètres'
            Target-Language 'Français'
            Click 'Assistant'
            $null = Send-Text 'Traduire' 'The doors close at 6 p.m.' 'fr' $creativity 'Translate .* into French'
            foreach ($target in @(@('Allemand','de','German'),@('Espagnol','es','Spanish'),@('Italien','it','Italian'))) {
                Target-Language $target[0]
                $null = Send-Text 'Traduire' $text $target[1] $creativity ('Translate .* into ' + $target[2])
            }
            "Témoin : cinq langues cibles, séparation des trois actions, absence d’historique, réglages et original vérifiés."
        } else {
            $cases = @(
                @('Anglais','en','English',$reported,'^How are you today\?$'),
                @('Anglais','en','English','La réunion commence à 9 heures dans la salle Atlas.','(?=.*meeting)(?=.*\b9\b)(?=.*Atlas)'),
                @('Anglais','en','English','Ne fermez pas la fenêtre : Camille arrive à midi.',"(?=.*(don't|do not) close)(?=.*window)(?=.*Camille)(?=.*noon)"),
                @('Français','fr','French','The train leaves at 7:15 tomorrow morning.','(?=.*train)(?=.*part)(?=.*7\s*[h:]\s*15)(?=.*demain matin)'),
                @('Français','fr','French','Emma left the keys on the table.','(?=.*Emma)(?=.*laissé)(?=.*clés)(?=.*sur la table)'),
                @('Français','fr','French','The library is closed on Sundays.','(?=.*bibliothèque)(?=.*fermée)(?=.*dimanche)'),
                @('Français','fr','French','Do not open the door before noon.',"(?=.*n[e’'])(?=.*ouvr)(?=.*pas)(?=.*porte)(?=.*avant midi)")
            )
            $previous = 'Anglais'
            foreach ($case in $cases) {
                if ($case[0] -ne $previous) { Target-Language $case[0]; $previous = $case[0] }
                $answer = Send-Text 'Traduire' $case[3] $case[1] 0 ('Translate .* into ' + $case[2])
                [pscustomobject]@{ action = 'Traduire'; langue = $case[1]; texte = $case[3]; resultat = $answer } | ConvertTo-Json -Compress
                if ($answer -notmatch $case[4]) { throw "Éléments attendus absents de la traduction : $($case[3])" }
            }
            foreach ($action in @(@('Corriger','correcteur de copie'),@('Reformuler','^Reformule'))) {
                $answer = Send-Text $action[0] 'La bibliotèque ferme à midi.' $responseLanguage 0 $action[1]
                [pscustomobject]@{ action = $action[0]; langue = $responseLanguage; resultat = $answer } | ConvertTo-Json -Compress
            }
        }
    }
    if ((Get-FileHash $prefs).Hash -ne $prefsHash) { throw 'Les préférences ont changé sans enregistrement.' }
    "Traces : $scratch"
} finally {
    if ($studio -and !$studio.HasExited) { [void]$studio.CloseMainWindow(); [void]$studio.WaitForExit(7000) }
    New-Item -ItemType File -Path (Join-Path $scratch 'stop') -Force | Out-Null
    if (!$fixture.WaitForExit(12000)) { $fixture.Kill(); $fixture.WaitForExit() }
}

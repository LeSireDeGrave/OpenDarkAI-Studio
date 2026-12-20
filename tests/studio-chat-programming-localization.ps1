param([Parameter(Mandatory=$true)][string]$QualificationSession)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$root=if($PSScriptRoot){(Resolve-Path (Join-Path $PSScriptRoot '..')).Path}else{(Get-Location).Path}
$session=(Resolve-Path -LiteralPath $QualificationSession).Path
if (!$session.StartsWith((Join-Path $root '.qualification-chat-programming\'),[StringComparison]::OrdinalIgnoreCase) -and
    !$session.StartsWith((Join-Path $root '.qualification-premium-003\'),[StringComparison]::OrdinalIgnoreCase)) {
    throw 'Use the disposable qualification session under the project.'
}
if (Get-Process OpenDarkAI.Studio -ErrorAction SilentlyContinue) { throw 'Close Studio before this qualification.' }
$languages=@(
    @('fr','Programmation','Entrée pour envoyer','Joindre un fichier'),
    @('en','Programming','Enter to send','Attach file'),
    @('de','Programmierung','Eingabe zum Senden','Datei anhängen'),
    @('es','Programación','Intro para enviar','Adjuntar archivo'),
    @('it','Programmazione','Invio per inviare','Allega file')
)
$env:ODAI_STUDIO_QUALIFICATION=$session
$options=Join-Path $session 'studio-options.json'
$exe=Join-Path $root 'Release\OpenDarkAI.Studio.exe'
$desc=[Windows.Automation.TreeScope]::Descendants
$button=[Windows.Automation.ControlType]::Button
function Launch {
    $script:process=Start-Process -FilePath $exe -ArgumentList '--qualification-isolated' -PassThru
    $timer=[Diagnostics.Stopwatch]::StartNew()
    do { Start-Sleep -Milliseconds 250; $process.Refresh() }
    until ($process.MainWindowTitle -eq 'OpenDarkAI Studio' -or $timer.Elapsed.TotalSeconds -gt 30)
    if ($process.MainWindowTitle -ne 'OpenDarkAI Studio') { throw 'Release window missing' }
    $script:window=[Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
}
function All { $window.FindAll($desc,[Windows.Automation.Condition]::TrueCondition) }
function Has($pattern) {
    try { @(All|Where-Object {$_.Current.Name -match $pattern}).Count -gt 0 } catch { $false }
}
function Wait-Until($condition,[string]$error,[int]$seconds=20) {
    $timer=[Diagnostics.Stopwatch]::StartNew()
    do { if (& $condition) { return }; Start-Sleep -Milliseconds 250 }
    until ($timer.Elapsed.TotalSeconds -gt $seconds)
    throw $error
}
function Close-App {
    if (!$process.HasExited) {
        [void]$process.CloseMainWindow()
        if (!$process.WaitForExit(10000)) { throw 'Studio did not close' }
    }
}
foreach ($language in $languages) {
    [IO.File]::WriteAllText($options,('{"Language":"'+$language[0]+'","Draft":false}'),[Text.UTF8Encoding]::new($false))
    Launch
    try {
        Wait-Until {Has ([Regex]::Escape($language[2]))} "Missing chat hint for $($language[0])"
        $nav=All|Where-Object {$_.Current.Name -eq $language[1] -and $_.Current.ControlType -eq $button}|Select-Object -First 1
        if (!$nav) { throw "Missing Programming navigation for $($language[0])" }
        $nav.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        Wait-Until {(Has ([Regex]::Escape($language[2]))) -and (Has ([Regex]::Escape($language[3])))} "Missing Programming chat controls for $($language[0])"
        Write-Output "PASS $($language[0]) Assistant and Programming localized"
    } finally { Close-App }
}
[IO.File]::WriteAllText($options,'{"Language":"fr","Draft":false}',[Text.UTF8Encoding]::new($false))
$localAi=Join-Path $session 'local-ai.json'
[IO.File]::WriteAllText($localAi,'{"ChatProvider":"ollama-local","ChatModel":"qwen3.5:9b","OllamaAddress":"http://127.0.0.1:1/"}',[Text.UTF8Encoding]::new($false))
Launch
try {
    Wait-Until {Has 'Ollama · (Connexion refusée|Serveur injoignable|indisponible|état inconnu)'} 'Unavailable provider status not observed' 30
    Write-Output 'PASS unavailable Ollama endpoint is reported'
    (All|Where-Object {$_.Current.Name -eq 'Programmation' -and $_.Current.ControlType -eq $button}|Select-Object -First 1).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    Wait-Until {Has 'Demande de programmation'} 'Programming not open'
    $input=All|Where-Object {$_.Current.Name -eq 'Demande de programmation' -and $_.Current.ControlType -eq [Windows.Automation.ControlType]::Edit}|Select-Object -First 1
    $value=$input.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
    $value.SetValue('Demande de qualification hors ligne.')
    (All|Where-Object {$_.Current.Name -eq 'Envoyer' -and $_.Current.ControlType -eq $button}|Select-Object -First 1).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    Wait-Until {Has "Le fournisseur local ne répond pas|Le modèle sélectionné n’est plus disponible|La demande a échoué|Le service local"} 'Unavailable provider chat status not observed' 30
    if ($value.Current.Value -ne 'Demande de qualification hors ligne.') { throw 'Unavailable provider lost draft' }
    Write-Output 'PASS unavailable provider chat preserves draft'
} finally { Close-App }

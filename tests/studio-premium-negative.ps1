param([Parameter(Mandatory=$true)][string]$QualificationRoot)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$root=(Get-Location).Path
$QualificationRoot=(Resolve-Path -LiteralPath $QualificationRoot).Path
if(!$QualificationRoot.StartsWith((Join-Path $root '.qualification-premium-003'),[StringComparison]::OrdinalIgnoreCase)){
    throw 'Qualification directory is outside the task.'
}
if(Get-Process OpenDarkAI.Studio -ErrorAction SilentlyContinue){throw 'Close Studio before qualification.'}
$session=Join-Path $QualificationRoot 'negative'
New-Item -ItemType Directory -Force -Path $session|Out-Null
$env:ODAI_STUDIO_QUALIFICATION=$session
[IO.File]::WriteAllText((Join-Path $session 'studio-options.json'),'{"Language":"fr","Draft":false}',[Text.UTF8Encoding]::new($false))
$listener=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
$listener.Start()
$env:ODAI_PORT=([Net.IPEndPoint]$listener.LocalEndpoint).Port
$listener.Stop()
$random=[Security.Cryptography.RandomNumberGenerator]::Create()
$bytes=New-Object byte[] 32
$random.GetBytes($bytes)
$random.Dispose()
$env:ODAI_TOKEN=[BitConverter]::ToString($bytes).Replace('-','')
$fixture=Start-Process -FilePath (Get-Command python.exe).Source -ArgumentList '-B',(Join-Path $root 'tests\studio-fixture.py') -WindowStyle Hidden -PassThru
function Wait-Until($condition,$error,[int]$seconds=30){
    $timer=[Diagnostics.Stopwatch]::StartNew()
    do {try{if(&$condition){return}}catch{};Start-Sleep -Milliseconds 180}until($timer.Elapsed.TotalSeconds -gt $seconds)
    throw $error
}
try {
    $http=New-Object Net.WebClient
    $http.Proxy=$null
    $http.Headers.Add('Authorization',"Bearer $env:ODAI_TOKEN")
    try {Wait-Until {$http.DownloadString("http://127.0.0.1:$env:ODAI_PORT/v1/instance")} 'Synthetic shared Core unavailable'}
    finally {$http.Dispose()}
    $p=Start-Process -FilePath (Join-Path $root 'Release\OpenDarkAI.Studio.exe') -ArgumentList '--qualification-isolated' -PassThru
    try {
        Wait-Until {$p.Refresh();$p.MainWindowTitle -eq 'OpenDarkAI Studio'} 'Release window missing'
        $window=[Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
        function All {$window.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition)}
        function Find($name,$type){All|Where-Object {$_.Current.Name -eq $name -and $_.Current.ControlType -eq $type}|Select-Object -First 1}
        $bt=[Windows.Automation.ControlType]::Button
        $ed=[Windows.Automation.ControlType]::Edit
        $tx=[Windows.Automation.ControlType]::Text
        Wait-Until {Find 'Core · instance partagée' $tx} 'Shared fixture not connected'
        Wait-Until {Find 'Ollama · connecté' $tx} 'Synthetic provider not connected'
        (Find 'Programmation' $bt).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        $selector=Find 'Modèle de programmation' ([Windows.Automation.ControlType]::ComboBox)
        function Model($name){
            $popup=$selector.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern)
            $popup.Expand()
            Wait-Until {Find $name ([Windows.Automation.ControlType]::ListItem)} 'Model choice missing'
            (Find $name ([Windows.Automation.ControlType]::ListItem)).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
            $popup.Collapse()
        }
        foreach($case in @(
            @('qwen2.5:1.5b','Modèle retiré','modèle sélectionné n.est plus disponible'),
            @('qwen3.5:9b','Réponse vide fictive','Aucune réponse reçue.'),
            @('qwen3.5:9b','Ollama fictif indisponible','fournisseur local ne répond pas')
        )){
            Model $case[0]
            $value=(Find 'Demande de programmation' $ed).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
            $value.SetValue($case[1])
            (Find 'Envoyer' $bt).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
            Wait-Until {@(All|Where-Object {$_.Current.ControlType -eq $tx -and $_.Current.Name -match $case[2]}).Count -gt 0} "Missing negative response: $($case[1])"
            if($value.Current.Value -ne $case[1]){throw 'Draft changed during failure'}
            Write-Output "PASS synthetic failure $($case[1]) preserves draft"
        }
    } finally {if(!$p.HasExited){[void]$p.CloseMainWindow();$p.WaitForExit(10000)|Out-Null}}
} finally {
    if(!$fixture.HasExited){$fixture.Kill();$fixture.WaitForExit()}
}

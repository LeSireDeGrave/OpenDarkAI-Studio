param([switch] $Attach, [switch] $RecuperablesSeulement)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$root=Split-Path -Parent $PSScriptRoot
$tree=[Windows.Automation.TreeScope]::Descendants
$env:ODAI_STUDIO_QUALIFICATION=Join-Path $root '.qualification-identite\erreurs'
New-Item $env:ODAI_STUDIO_QUALIFICATION -ItemType Directory -Force | Out-Null
'{"Language":"fr","Draft":true}' | Set-Content "$env:ODAI_STUDIO_QUALIFICATION\studio-options.json"
function Find($Name,$Type) {
 $window.FindAll($tree,[Windows.Automation.Condition]::TrueCondition) |
 Where-Object {$_.Current.Name -eq $Name -and (!$Type -or $_.Current.ControlType -eq $Type)} | Select-Object -First 1
}
function Wait-Until($Accept,$Message,[int]$Seconds=20) {
 $clock=[Diagnostics.Stopwatch]::StartNew()
 do {if (& $Accept){return}; Start-Sleep -Milliseconds 180} while($clock.Elapsed.TotalSeconds -lt $Seconds)
 throw $Message
}
function Confirm-Text($Pattern){
 Wait-Until { @($window.FindAll($tree,[Windows.Automation.Condition]::TrueCondition) | Where-Object {
 $_.Current.ControlType -eq [Windows.Automation.ControlType]::Text -and $_.Current.Name -match $Pattern}).Count -gt 0 } "Texte non observé : $Pattern"
}
function Edit($Name) {
 (Find $Name ([Windows.Automation.ControlType]::Edit)).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
}
function Click($Name) {
 (Find $Name ([Windows.Automation.ControlType]::Button)).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Choice($Name,$Value) {
 $choice=Find $Name ([Windows.Automation.ControlType]::ComboBox)
 $pattern=$choice.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern)
 $pattern.Expand()
 Wait-Until {Find $Value ([Windows.Automation.ControlType]::ListItem)} "Choix introuvable : $Value"
 $item=Find $Value ([Windows.Automation.ControlType]::ListItem)
 $item.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
 if($pattern.Current.ExpandCollapseState -eq [Windows.Automation.ExpandCollapseState]::Expanded){$pattern.Collapse()}
}
if (Get-Process OpenDarkAI.Studio -ErrorAction SilentlyContinue){throw 'Fermez Studio avant ce banc.'}
$port=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
$port.Start()
$env:ODAI_PORT=([Net.IPEndPoint]$port.LocalEndpoint).Port
$port.Stop()
$rng=[Security.Cryptography.RandomNumberGenerator]::Create()
$bytes=New-Object byte[] 32
$rng.GetBytes($bytes)
$rng.Dispose()
$env:ODAI_TOKEN=[BitConverter]::ToString($bytes).Replace('-','')
$fixture=Start-Process -FilePath (Get-Command python.exe).Source -ArgumentList "-B `"$root\tests\studio-fixture.py`"" -WindowStyle Hidden -PassThru
try {
 $http=New-Object Net.WebClient
 $http.Proxy=$null
 $http.Headers.Add('Authorization',"Bearer $env:ODAI_TOKEN")
 try {
  Wait-Until {try {$http.DownloadString("http://127.0.0.1:$env:ODAI_PORT/v1/instance")} catch { $false }} 'Témoin indisponible'
 } finally {$http.Dispose()}
 $studio=Start-Process -FilePath "$root\Release\OpenDarkAI.Studio.exe" -ArgumentList '--qualification-isolated' -PassThru
 try {
  Wait-Until {$studio.Refresh();$studio.MainWindowHandle -ne 0} 'Fenêtre absente'
  $window=[Windows.Automation.AutomationElement]::FromHandle($studio.MainWindowHandle)
  Confirm-Text 'Ollama · connecté'
  foreach($failure in @(@('Réponse vide fictive','Aucune réponse reçue'),@('Saturation fictive','HTTP 429'),@('Délai fictif','délai a expiré'),@('Ollama fictif indisponible','ne répond pas'))){
   (Edit 'Votre texte').SetValue($failure[0])
   Click 'Envoyer'
   Confirm-Text $failure[1]
   if((Edit 'Votre texte').Current.Value -ne $failure[0]){throw 'Saisie modifiée'}
   "Erreur UI contrôlée : $($failure[0])"
  }
  (Edit 'Votre texte').SetValue('Annulation fictive')
  Click 'Envoyer'
  Wait-Until { (Find 'Arrêter' ([Windows.Automation.ControlType]::Button)).Current.IsEnabled } 'Annulation indisponible'
  Click 'Arrêter'
  Confirm-Text 'Traitement arrêté'
  if((Edit 'Votre texte').Current.Value -ne 'Annulation fictive'){throw 'Saisie modifiée après annulation.'}
  'Annulation et saisie conservée'
  (Edit 'Votre texte').SetValue('Thinking désactivé')
  Wait-Until {Get-ChildItem "$env:ODAI_STUDIO_QUALIFICATION\sessions" -Filter draft -Recurse} 'Brouillon absent avant envoi'
  Click 'Envoyer'
  Confirm-Text 'Réponse terminée'
  if(Get-ChildItem "$env:ODAI_STUDIO_QUALIFICATION\sessions" -Filter draft -Recurse){throw 'Brouillon résiduel après succès.'}
  'Brouillon effacé après la réponse terminée'
  if((Edit 'Réponse ou proposition').Current.Value -ne 'Réponse de qualification.' -or (Find 'Thinking' ([Windows.Automation.ControlType]::Edit))){
   throw 'Réflexion dans la réponse ou rendue visible avec Thinking désactivé'
  }
  if(!$RecuperablesSeulement){
  Click 'Paramètres'
  Choice 'Réglage Thinking' 'Visible'
  Click 'Assistant'
  (Edit 'Votre texte').SetValue('Thinking visible')
  Click 'Envoyer'
  Confirm-Text 'Réponse terminée'
  (Find 'Réflexion du modèle').GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
  if((Edit 'Réponse ou proposition').Current.Value -ne 'Réponse de qualification.' -or
      (Edit 'Thinking').Current.Value -ne 'Trace de réflexion fictive.'){throw 'Séparation du Thinking incorrecte'}
  Choice 'Modèle conversationnel' 'qwen2.5:1.5b'
  (Edit 'Votre texte').SetValue('Modèle retiré')
  Click 'Envoyer'
  Confirm-Text 'modèle sélectionné n.est plus disponible'
  if((Edit 'Votre texte').Current.Value -ne 'Modèle retiré'){throw 'Saisie modifiée'}
  'Thinking séparé, choix du modèle et indisponibilité vérifiés'
  }
 }finally {
  if(!$studio.HasExited){[void]$studio.CloseMainWindow();[void]$studio.WaitForExit(9000)}
 }
 if($fixture.HasExited){throw 'Le service partagé a été arrêté par Studio'}
 if(Get-ChildItem "$env:ODAI_STUDIO_QUALIFICATION\diagnostics\*.json" -ErrorAction SilentlyContinue){throw 'Rapport fatal créé pour erreur récupérable.'}
 'Fermeture de Studio sans arrêt du service partagé'
}finally{
 if(!$fixture.HasExited){$fixture.Kill();$fixture.WaitForExit()}
 Remove-Item Env:ODAI_PORT,Env:ODAI_TOKEN -ErrorAction SilentlyContinue
}

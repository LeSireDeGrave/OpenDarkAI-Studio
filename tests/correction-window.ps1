param([ValidateSet("avant","apres","final")][string]$Stage)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing,System.Windows.Forms
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class CorrectionWindow {
 [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left,Top,Right,Bottom; }
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h,out Rect r);
 [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h,IntPtr dc,uint f);
 [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
}
"@
$root=Split-Path -Parent $PSScriptRoot
$tree=[Windows.Automation.TreeScope]::Descendants
function Wait-Until($Accept,$Message,[int]$Seconds=55){
 $clock=[Diagnostics.Stopwatch]::StartNew()
 do{if(& $Accept){return}; Start-Sleep -Milliseconds 125}while($clock.Elapsed.TotalSeconds -lt $Seconds)
 throw $Message
}
function Find($Name,$Type){
 $window.FindAll($tree,[Windows.Automation.Condition]::TrueCondition) |
 Where-Object {$_.Current.Name -eq $Name -and (!$Type -or $_.Current.ControlType -eq $Type)} | Select-Object -First 1
}
function Text-Matches($Pattern){
 @($window.FindAll($tree,[Windows.Automation.Condition]::TrueCondition) | Where-Object {
  $_.Current.ControlType -eq [Windows.Automation.ControlType]::Text -and $_.Current.Name -match $Pattern
 }).Count -gt 0
}
function Edit($Name){(Find $Name ([Windows.Automation.ControlType]::Edit)).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)}
function Click($Name){(Find $Name ([Windows.Automation.ControlType]::Button)).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()}
function Choose($Name,$Value){
 $p=(Find $Name ([Windows.Automation.ControlType]::ComboBox)).GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern)
 $p.Expand()
 Wait-Until {Find $Value ([Windows.Automation.ControlType]::ListItem)} "Choix introuvable : $Value"
 (Find $Value ([Windows.Automation.ControlType]::ListItem)).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
 if($p.Current.ExpandCollapseState -eq [Windows.Automation.ExpandCollapseState]::Expanded){$p.Collapse()}
}
function Capture {
 $rect=New-Object CorrectionWindow+Rect
 if(![CorrectionWindow]::GetWindowRect($studio.MainWindowHandle,[ref]$rect)){throw 'Capture impossible'}
 $image=New-Object Drawing.Bitmap ($rect.Right-$rect.Left),($rect.Bottom-$rect.Top)
 try{
  $graphics=[Drawing.Graphics]::FromImage($image)
  try {
   $dc=$graphics.GetHdc()
   try {$ok=[CorrectionWindow]::PrintWindow($studio.MainWindowHandle,$dc,2)}
   finally {$graphics.ReleaseHdc($dc)}
   if(!$ok){throw 'PrintWindow a échoué'}
  }finally{$graphics.Dispose()}
  $image.Save((Join-Path $root 'Studio-Correction.png'),[Drawing.Imaging.ImageFormat]::Png)
 }finally{$image.Dispose()}
}
function Send-Text($Text,$Action,$Pattern){
 (Edit 'Votre texte').SetValue($Text)
 Click $Action
 Start-Sleep -Milliseconds 300
 Wait-Until { Text-Matches $Pattern } "Réponse non terminée : $Text"
 $result=(Edit 'Réponse ou proposition').Current.Value
 if($Action -eq 'Corriger'){
  $original=(Find 'Texte original').GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern)
  $original.Expand()
  Wait-Until {Find 'Texte original' ([Windows.Automation.ControlType]::Edit)} 'Original indisponible'
  if((Edit 'Texte original').Current.Value -cne $Text){throw 'Original différent'}
 }
 if((Edit 'Votre texte').Current.Value -cne $Text){throw 'Saisie modifiée'}
 return $result
}
$port=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
$port.Start()
$env:ODAI_PORT=([Net.IPEndPoint]$port.LocalEndpoint).Port
$port.Stop()
$rng=[Security.Cryptography.RandomNumberGenerator]::Create()
$bytes=New-Object byte[] 32
$rng.GetBytes($bytes)
$rng.Dispose()
$env:ODAI_TOKEN=[BitConverter]::ToString($bytes).Replace('-','')
$temp=Join-Path $root '.qualification'
if(!(Test-Path -LiteralPath $temp)){[void](New-Item -ItemType Directory -Path $temp)}
$stop=Join-Path $temp "$Stage.stop"
$log=Join-Path $temp "$Stage.jsonl"
if((Test-Path -LiteralPath $stop) -or (Test-Path -LiteralPath $log)){throw 'Les preuves de cette phase existent déjà.'}
$fixture=Start-Process -FilePath (Get-Command python.exe).Source -ArgumentList "-B `"$root\tests\correction-probe.py`" $Stage" -WindowStyle Hidden -PassThru
try {
 $http=New-Object Net.WebClient
 $http.Proxy=$null
 $http.Headers.Add('Authorization',"Bearer $env:ODAI_TOKEN")
 try{Wait-Until {try {$http.DownloadString("http://127.0.0.1:$env:ODAI_PORT/v1/instance")}catch{$false}} 'Relais local indisponible' 15}
 finally{$http.Dispose()}
 $studio=Start-Process -FilePath "$root\Release\OpenDarkAI.Studio.exe" -PassThru
 try{
  Wait-Until {$studio.Refresh();$studio.MainWindowHandle -ne 0} 'Fenêtre absente' 20
  $window=[Windows.Automation.AutomationElement]::FromHandle($studio.MainWindowHandle)
  Wait-Until {Text-Matches 'Thinking désactivé sur demande'} 'Modèle initial indisponible' 25
  $null=Send-Text 'Réponds uniquement par Bonjour.' 'Envoyer' 'Réponse terminée'
  $corpus=Get-Content -Raw -Encoding UTF8 (Join-Path $root 'tests\correction-fr.json') | ConvertFrom-Json
  foreach($case in $corpus){
   $answer=Send-Text $case.text 'Corriger' 'Proposition à relire|Sortie incomplète'
   if($Stage -eq 'final' -and $case.id -eq 'ancien-paragraphe'){Capture}
   if($case.id -eq 'final-multiligne'){
    $clipboard=[Windows.Forms.Clipboard]::GetDataObject()
    try {
      Click 'Copier'
      Wait-Until {Text-Matches 'Réponse copiée'} 'Copie non terminée' 15
      if([Windows.Forms.Clipboard]::GetText() -cne $answer){throw 'Copie différente de la proposition'}
    }finally{
      if($clipboard){[Windows.Forms.Clipboard]::SetDataObject($clipboard,$true)}else{[Windows.Forms.Clipboard]::Clear()}
    }
   }
   $wire=Get-Content -LiteralPath $log -Encoding UTF8 -Tail 1 | ConvertFrom-Json
   if($wire.ui.messages.Count -ne 1 -or $wire.ui.messages[0].content -cne $case.text -or $wire.core[0] -cne $answer){
     throw 'Le flux affiché ou le message transmis diffère du témoin'
   }
   [pscustomobject]@{id=$case.id;ui=$answer} | ConvertTo-Json -Compress
  }
  if($Stage -in @('apres','final')){
   $atlas="La réunion du projet Atlas est prévue le 12 décembre à 14 h 30, salle Érable. Elle devrait durer environ une heure. Merci de transmettre vos remarques avant le 10 décembre. Un budget de 2 500 euros est proposé ; il n’est pas validé. Les achats restent soumis à la décision."
   $answer=Send-Text $atlas 'Reformuler' 'Proposition à relire|Sortie incomplète'
   [pscustomobject]@{id='atlas';ui=$answer} | ConvertTo-Json -Compress
   Click 'Paramètres'
   Choose 'Réglage Thinking' 'Visible'
   Click 'Assistant'
   $answer=Send-Text 'Réponds uniquement par le mot Bonjour.' 'Envoyer' 'Réponse terminée|Sortie incomplète'
   $reflection=Find 'Thinking' ([Windows.Automation.ControlType]::Edit)
   [pscustomobject]@{id='thinking';ui=$answer;reflectionVisible=[bool]$reflection} | ConvertTo-Json -Compress
   Click 'Paramètres'
   Choose 'Réglage Thinking' 'Désactivé'
   Click 'Assistant'
   Choose 'Modèle conversationnel' 'qwen2.5:1.5b'
   $answer=Send-Text 'Les portes ferme à midi.' 'Corriger' 'Proposition à relire|Sortie incomplète'
   [pscustomobject]@{id='modele-leger';ui=$answer} | ConvertTo-Json -Compress
   Choose 'Modèle conversationnel' 'qwen3.5:9b'
   (Edit 'Votre texte').SetValue('Écris un très long roman fictif, en plusieurs chapitres.')
   Click 'Envoyer'
   Wait-Until {
     (Find 'Arrêter' ([Windows.Automation.ControlType]::Button)).Current.IsEnabled -and
     (Edit 'Réponse ou proposition').Current.Value.Length -ge 5
   } 'Traitement non annulable ou flux absent' 25
   Click 'Arrêter'
   Wait-Until {Text-Matches 'Traitement arrêté'} 'Annulation non observée' 15
   $null=Send-Text 'Réponds en un mot : merci.' 'Envoyer' 'Réponse terminée'
   'Annulation et reprise réelles vérifiées'
   $keyboardText='Réponds par un seul mot : clavier.'
   (Edit 'Votre texte').SetValue($keyboardText)
   $input=Find 'Votre texte' ([Windows.Automation.ControlType]::Edit)
   $input.SetFocus()
   $shell=New-Object -ComObject WScript.Shell
   [void]$shell.AppActivate($studio.Id)
   if([CorrectionWindow]::GetForegroundWindow() -eq $studio.MainWindowHandle){
    $shell.SendKeys('^{ENTER}')
    Start-Sleep -Seconds 3
    $count=@(Get-Content -LiteralPath (Join-Path $temp "$Stage-requests.jsonl") -Encoding UTF8 |
     ForEach-Object {ConvertFrom-Json $_} | Where-Object input -eq $keyboardText).Count
    if($count -gt 1){throw 'Ctrl+Entrée a envoyé plusieurs requêtes'}
    "Ctrl+Entrée : requêtes observées = $count"
   }else{"Ctrl+Entrée : non testé, Studio ne détenait pas le premier plan pour l’injection"}
  }
 }finally{
  if(!$studio.HasExited){[void]$studio.CloseMainWindow();[void]$studio.WaitForExit(9000)}
 }
}finally{
 [void](New-Item -ItemType File -Path $stop -Force)
 if(!$fixture.WaitForExit(14000)){ $fixture.Kill(); $fixture.WaitForExit() }
 Remove-Item Env:ODAI_PORT,Env:ODAI_TOKEN -ErrorAction SilentlyContinue
}

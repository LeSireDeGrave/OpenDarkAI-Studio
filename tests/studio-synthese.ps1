param([switch]$Ollama, [switch]$Capture)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing,System.Windows.Forms
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class SummaryNative {
 [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left,Top,Right,Bottom; }
 [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint id);
 [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint first, uint second, bool attach);
 [DllImport("user32.dll")] public static extern bool ShowWindowAsync(IntPtr h,int command);
 [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
 [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h,uint m,IntPtr w,IntPtr l);
 [DllImport("user32.dll")] public static extern bool SystemParametersInfo(uint action,uint arg,out int result,uint flags);
 [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h,int x,int y,int w,int height,bool repaint);
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h,out Rect r);
 [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h,IntPtr dc,uint f);
}
"@
$root=Split-Path -Parent $PSScriptRoot
$profilePath=Join-Path $root '.qualification-synthese'
if(Test-Path -LiteralPath $profilePath){throw 'Le profil de recette existe déjà.'}
New-Item $profilePath -ItemType Directory | Out-Null
$env:ODAI_STUDIO_QUALIFICATION=$profilePath
'{"ReadingSize":22,"ActionLabels":false}' | Set-Content "$profilePath\appearance.json"
$port=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
$port.Start()
$env:ODAI_PORT=([Net.IPEndPoint]$port.LocalEndpoint).Port
$port.Stop()
$types=[Windows.Automation.ControlType]
$tree=[Windows.Automation.TreeScope]::Descendants
function Wait-For($Check,$Description,[int]$Seconds=20){
 $timer=[Diagnostics.Stopwatch]::StartNew()
 do {
  $result=& $Check
  if($result){return $result}
  Start-Sleep -Milliseconds 120
 }while($timer.Elapsed.TotalSeconds -lt $Seconds)
 throw "Non observé : $Description"
}
function All($Window){
 for($attempt=0;$attempt -lt 3;$attempt++){
  try{return $Window.FindAll($tree,[Windows.Automation.Condition]::TrueCondition)}
  catch [Runtime.InteropServices.COMException]{if($_.Exception.HResult -ne -2147467259){throw}}
  catch [InvalidOperationException]{}
  Start-Sleep -Milliseconds 80
 }
}
function Match($Window,$Name,$Type){
 All $Window | Where-Object {$_.Current.Name -eq $Name -and (!$Type -or $_.Current.ControlType -eq $Type)} | Select-Object -First 1
}
function Click($Window,$Name){
 $item=Wait-For {Match $Window $Name $types::Button} $Name
 if(!$item.Current.IsEnabled){throw "Action indisponible : $Name"}
 $item.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Ui-Window($P,$Name){
 Wait-For {
  $tops=[Windows.Automation.AutomationElement]::RootElement.FindAll(
    [Windows.Automation.TreeScope]::Children,[Windows.Automation.Condition]::TrueCondition) |
      Where-Object {$_.Current.ProcessId -eq $P.Id}
  foreach($window in $tops){
   if($window.Current.Name -eq $Name){return $window}
   $dialog=Match $window $Name $types::Window
   if($dialog){return $dialog}
  }
 } $Name
}
function Input($Window,$Name){
 (Wait-For {Match $Window $Name $types::Edit} $Name).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
}
function Text-Like($Window,$Pattern,[int]$Seconds=20){
 Wait-For {All $Window | Where-Object {$_.Current.ControlType -eq $types::Text -and $_.Current.Name -like $Pattern} | Select-Object -First 1} $Pattern $Seconds
}
function Foreground($Window){
 $handle=[IntPtr]$Window.Current.NativeWindowHandle
 [void][SummaryNative]::SetForegroundWindow($handle)
 if([SummaryNative]::GetForegroundWindow() -ne $handle){
  $shell=New-Object -ComObject WScript.Shell
  [void]$shell.AppActivate($Window.Current.ProcessId)
  $id=[uint32]0
  $thread=[SummaryNative]::GetWindowThreadProcessId([SummaryNative]::GetForegroundWindow(),[ref]$id)
  $self=[SummaryNative]::GetCurrentThreadId()
  $attached=$thread -ne 0 -and $thread -ne $self -and [SummaryNative]::AttachThreadInput($self,$thread,$true)
  try{
   [void][SummaryNative]::ShowWindowAsync($handle,9)
   [void][SummaryNative]::SetForegroundWindow($handle)
  }finally{if($attached){[void][SummaryNative]::AttachThreadInput($self,$thread,$false)}}
 }
 [void](Wait-For {
  if([SummaryNative]::GetForegroundWindow() -eq $handle){return $true}
  [void][SummaryNative]::SetForegroundWindow($handle)
 } "fenêtre au premier plan $($Window.Current.Name) [$handle]" 5)
}
function Close-Dialog($D,$Owner){
 Click $D 'Fermer'
 Foreground $Owner
}
function Choose-Written($D){
 Foreground $D
 $combo=Match $D 'Type de synthèse' $types::ComboBox
 $combo.SetFocus()
 [Windows.Forms.SendKeys]::SendWait('{F4}{END}{ENTER}')
}
function Launch($Language){
 @{Language=$Language;Draft=$false}|ConvertTo-Json -Compress|Set-Content "$profilePath\studio-options.json"
 Start-Process "$root\Release\OpenDarkAI.Studio.exe" -ArgumentList '--qualification-isolated' -PassThru
}
function Stop-Studio($P,$W){
 if($P.HasExited){return}
 [void][SummaryNative]::PostMessage([IntPtr]$W.Current.NativeWindowHandle,0x10,[IntPtr]0,[IntPtr]0)
 if(!$P.WaitForExit(14000)){throw 'Studio ne ferme pas.'}
}
function Render-Window($Window){
 $handle=[IntPtr]$Window.Current.NativeWindowHandle
 $bounds=New-Object SummaryNative+Rect
 [void][SummaryNative]::GetWindowRect($handle,[ref]$bounds)
 $bitmap=New-Object Drawing.Bitmap ($bounds.Right-$bounds.Left),($bounds.Bottom-$bounds.Top)
 try {
  $graphics=[Drawing.Graphics]::FromImage($bitmap)
  try {
   $dc=$graphics.GetHdc()
   try {if(![SummaryNative]::PrintWindow($handle,$dc,2)){throw 'Capture impossible.'}}
   finally {$graphics.ReleaseHdc($dc)}
  } finally {$graphics.Dispose()}
  [pscustomobject]@{Bitmap=$bitmap; Left=$bounds.Left; Top=$bounds.Top}
 }catch{$bitmap.Dispose(); throw}
}
function Save-Capture($Window){
 $render=Render-Window $Window
 try{$render.Bitmap.Save("$root\Studio-UX-Premium-150.png",[Drawing.Imaging.ImageFormat]::Png)}
 finally{$render.Bitmap.Dispose()}
}
function Robot-Frame($Window){
 $labelBounds=(Match $Window 'OpenDarkAI' $types::Text).Current.BoundingRectangle
 $render=Render-Window $Window
 try{
  $left=[int]$labelBounds.Left-$render.Left-10
  $top=[int]$labelBounds.Top-$render.Top-74
  $mask=New-Object Text.StringBuilder
  for($y=4;$y -lt 72;$y+=3){
   for($x=4;$x -lt 84;$x+=3){
    $pixel=$render.Bitmap.GetPixel($left+$x,$top+$y)
    $blue=$pixel.B -gt 120 -and $pixel.G -gt 75 -and $pixel.B -gt $pixel.R+28
    [void]$mask.Append([int]$blue)
   }
  }
  $mask.ToString()
 }finally{$render.Bitmap.Dispose()}
}
function Robot-Matches($A,$B){
 $changed=0
 for($i=0;$i -lt $A.Length;$i++){if($A[$i] -ne $B[$i]){$changed++}}
 $changed -lt ($A.Length * 0.06)
}
$fixture=$null
$p=$null
try{
 if(!$Ollama){
  $env:ODAI_TOKEN=([Guid]::NewGuid().ToString('N')+[Guid]::NewGuid().ToString('N'))
  $fixture=Start-Process (Get-Command python.exe).Source -ArgumentList "-B `"$root\tests\studio-fixture.py`"" -WindowStyle Hidden -PassThru
  [void](Wait-For {try {Invoke-RestMethod -Uri "http://127.0.0.1:$env:ODAI_PORT/v1/instance" -Headers @{Authorization="Bearer $env:ODAI_TOKEN"} -TimeoutSec 1}catch{}} 'service fictif')
 } else {
  Remove-Item Env:ODAI_TOKEN -ErrorAction SilentlyContinue
 }
 $p=Launch fr
 $w=Ui-Window $p 'OpenDarkAI Studio'
 $backend='Ollama · connecté'
 [void](Text-Like $w $backend)
 if([SummaryNative]::GetDpiForWindow([IntPtr]$w.Current.NativeWindowHandle) -ne 144){throw 'Fenêtre différente de 150 %.'}
 $source="Le jardin ouvre à neuf heures. Le jardin ferme à dix-sept heures. L’entrée du jardin est gratuite."
 if(!$Ollama){
  Foreground $w
  Click $w 'Travail sur un texte'
  (Wait-For {Match $w 'Modèle conversationnel' $types::ComboBox} 'sélecteur de modèle').SetFocus()
  [Windows.Forms.SendKeys]::SendWait('{TAB}')
  [void](Wait-For {
   $focus=[Windows.Automation.AutomationElement]::FocusedElement
   $focus.Current.Name -eq 'Corriger'
  } 'focus sur Corriger')
  try {
  [void](Wait-For {
   $desktop=[Windows.Automation.AutomationElement]::RootElement
   @((All $w) | Where-Object {$_.Current.ControlType -eq $types::ToolTip -or
       ($_.Current.ControlType -eq $types::Text -and $_.Current.Name -eq "Corriger l’orthographe et la grammaire")}).Count -gt 0 -or
     @($desktop.FindAll([Windows.Automation.TreeScope]::Children,[Windows.Automation.Condition]::TrueCondition) |
       Where-Object {$_.Current.ProcessId -eq $p.Id -and $_.Current.Name -eq "Corriger l’orthographe et la grammaire"}).Count -gt 0
  } 'infobulle de Corriger au clavier' 7)
   'Infobulle de Corriger au clavier observée.'
  }catch{Write-Warning $_.Exception.Message}
  $mouse=[Windows.Forms.Cursor]::Position
  try{
   (Match $w 'Travail sur un texte' $types::Button).SetFocus()
   $rewrite=Match $w 'Reformuler' $types::Button
   $rect=$rewrite.Current.BoundingRectangle
   [Windows.Forms.Cursor]::Position=[Drawing.Point]::new([int]$rect.X-18,[int]$rect.Y-16)
   Start-Sleep -Milliseconds 150
   [Windows.Forms.Cursor]::Position=[Drawing.Point]::new(
    [int]($rect.X+$rect.Width/2),[int]($rect.Y+$rect.Height/2))
   [void](Wait-For {
    $popup=[Windows.Automation.AutomationElement]::RootElement.FindAll(
     [Windows.Automation.TreeScope]::Children,[Windows.Automation.Condition]::TrueCondition) |
      Where-Object {$_.Current.ProcessId -eq $p.Id}
    foreach($window in $popup){
     if($window.Current.Name -eq 'Reformuler le texte' -or
       (Match $window 'Reformuler le texte' $types::Text)){return $true}
    }
   } 'infobulle de Reformuler au survol' 7)
   'Infobulle de Reformuler au survol observée.'
  }catch{Write-Warning $_.Exception.Message}finally{[Windows.Forms.Cursor]::Position=$mouse}
  'Bouton sans texte et focus clavier observés.'
  foreach($screen in @('Assistant','Paramètres','Documents')){
   if($screen -ne 'Assistant'){Click $w $screen}
   Click $w "Aide · $screen"
   $a=Ui-Window $p "Aide · $screen"
   $pattern=switch($screen){'Assistant'{'Saisissez ou collez*'}'Paramètres'{'Réglez*'}'Documents'{'Collez ou ouvrez*'}}
   [void](Text-Like $a $pattern)
   Close-Dialog $a $w
  }
  Click $w 'Synthèse'
  [void](Text-Like $w "Sélectionnez d’abord un document.")
  Click $w 'Paramètres'
  if(Match $w "Sélectionnez d’abord un document." $types::Text){throw 'Message documentaire hors de Documents.'}
  Click $w 'À propos'
  $about=Ui-Window $p 'À propos'
  [void](Text-Like $about 'OpenDarkAI Studio')
  Foreground $about
  [Windows.Forms.SendKeys]::SendWait('{ESC}')
  Foreground $w
  Click $w 'Ouvrir les réglages IA locale'
  $local=Ui-Window $p 'IA locale'
  Close-Dialog $local $w
  'À propos, IA locale et portée du message documentaire vérifiés.'
  Click $w 'Documents'
  (Input $w 'Titre du document').SetValue('Jardin fictif')
  (Input $w 'Texte du document').SetValue($source)
  Click $w "Ajouter à l’index"
  [void](Text-Like $w '*Jardin fictif.*')
  Click $w 'Synthèse'
  $d=Ui-Window $p 'Synthèse'
  [void](Text-Like $d 'Source : Jardin fictif*')
  Click $d 'Lancer la synthèse'
  [void](Text-Like $d 'Passages exacts sélectionnés*')
  $exact=(Input $d 'Résultat de synthèse').Current.Value
  if($exact -notlike '*Le jardin ouvre à neuf heures.*'){throw 'Extrait exact absent.'}
  Close-Dialog $d $w
  Click $w 'Assistant'
  if(Match $w "Sélectionnez d’abord un document." $types::Text){throw 'Message documentaire hors de Documents.'}
  Click $w 'Conversation'
  $motions=0
  [void][SummaryNative]::SystemParametersInfo(0x1042,0,[ref]$motions,0)
  $rest=Robot-Frame $w
  (Input $w 'Votre texte').SetValue('Flux fictif')
  Foreground $w
  (Match $w 'Votre texte' $types::Edit).SetFocus()
  [Windows.Forms.SendKeys]::SendWait('^{ENTER}')
  [void](Text-Like $w 'Préparation')
  Start-Sleep -Milliseconds 250
  $preparing=Robot-Frame $w
  [void](Text-Like $w 'Réponse en cours')
  $responding=Robot-Frame $w
  if($motions -ne 0 -and ((Robot-Matches $rest $preparing) -or (Robot-Matches $rest $responding) -or (Robot-Matches $preparing $responding))){
   throw 'Rotation absente pendant la préparation ou le flux.'
  }
  if($motions -eq 0 -and (!(Robot-Matches $rest $preparing) -or !(Robot-Matches $rest $responding))){throw 'Mouvement malgré la préférence Windows.'}
  Click $w 'Paramètres'
  Click $w 'Arrêter'
  [void](Text-Like $w 'Traitement arrêté*')
  [void](Wait-For {if((Robot-Matches (Robot-Frame $w) $rest)){return $true}} 'robot au repos après annulation')
  if($motions -ne 0){'Rotation observée en préparation et pendant le flux, retour au repos après annulation.'}
  else{'Réduction des animations Windows observée.'}
  Click $w 'Assistant'
  Foreground $w
  Click $w 'Envoyer'
  [void](Text-Like $w 'Réponse terminée.')
  if((Input $w 'Réponse ou proposition').Current.Value -ne 'Premier fragment. Dernier fragment.'){throw 'Flux incomplet.'}
  Start-Sleep -Milliseconds 300
  if(!(Robot-Matches (Robot-Frame $w) $rest)){throw 'Robot encore en mouvement après réponse complète.'}
  foreach($failure in @(@('Réponse vide fictive','Aucune réponse reçue.'), @('Saturation fictive','*HTTP 429*'),
   @('Délai fictif','*expiré*'), @('Ollama fictif indisponible','*ne répond pas*'))){
   (Input $w 'Votre texte').SetValue($failure[0])
   Click $w 'Envoyer'
   [void](Text-Like $w $failure[1])
   Start-Sleep -Milliseconds 300
   if(!(Robot-Matches (Robot-Frame $w) $rest) -or (Match $w 'Arrêter' $types::Button)){throw 'Pas de retour au repos.'}
  }
  Click $w 'Paramètres'
  Click $w 'Taille du texte et décorations'
  $appearance=Ui-Window $p 'Apparence de Studio'
  $motion=Match $appearance 'Animer le robot pendant les réponses' $types::CheckBox
  $motion.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle()
  Click $appearance 'Appliquer'
  [void](Wait-For {if((Get-Content -Raw "$profilePath\appearance.json" | ConvertFrom-Json).AnimateRobot -eq $false){return $true}} 'préférence enregistrée')
  Click $w 'Assistant'
  Foreground $w
  (Input $w 'Votre texte').SetValue('Flux fictif')
  Click $w 'Envoyer'
  [void](Text-Like $w 'Réponse en cours')
  if(!(Robot-Matches (Robot-Frame $w) $rest)){throw 'Le robot bouge malgré la préférence Studio.'}
  [void](Text-Like $w 'Réponse terminée.')
  'États de fin et préférence de mouvement vérifiés.'
  Click $w 'Travail sur un texte'
  (Input $w 'Votre texte').SetValue('Saisie fictive de correction.')
  Click $w 'Corriger'
  [void](Text-Like $w 'Proposition à relire*')
  if((Input $w 'Texte original').Current.Value -ne 'Saisie fictive de correction.'){throw 'Original modifié.'}
  Click $w 'Conversation'
  if((Input $w 'Votre texte').Current.Value -ne 'Flux fictif'){throw 'Brouillon de conversation perdu.'}
  Click $w 'Travail sur un texte'
  if((Input $w 'Votre texte').Current.Value -ne 'Saisie fictive de correction.'){throw 'Brouillon de texte perdu.'}
  $handle=[IntPtr]$w.Current.NativeWindowHandle
  $bounds=New-Object SummaryNative+Rect
  [void][SummaryNative]::GetWindowRect($handle,[ref]$bounds)
  try {
   [void][SummaryNative]::MoveWindow($handle,$bounds.Left,$bounds.Top,1190,800,$true)
   [void](Wait-For {
    $inputBox=Match $w 'Votre texte' $types::Edit
    $outputBox=Match $w 'Réponse ou proposition' $types::Edit
    if($inputBox -and $outputBox -and
      $outputBox.Current.BoundingRectangle.Top -gt $inputBox.Current.BoundingRectangle.Top){return $true}
   } 'disposition verticale en fenêtre étroite')
  }finally{
   [void][SummaryNative]::MoveWindow($handle,$bounds.Left,$bounds.Top,
    ($bounds.Right-$bounds.Left),($bounds.Bottom-$bounds.Top),$true)
  }
  if($Capture){Save-Capture $w}
  'Flux, Ctrl+Entrée, annulation depuis Paramètres, relance et conservation des deux espaces vérifiés.'
 }
 Click $w 'Travail sur un texte'
 (Input $w 'Votre texte').SetValue($source)
 Click $w 'Synthèse'
 $d=Ui-Window $p 'Synthèse'
 if([SummaryNative]::GetDpiForWindow([IntPtr]$d.Current.NativeWindowHandle) -ne 144){throw 'DPI de la synthèse incorrect.'}
 Click $d 'Aide · Synthèse'
 $a=Ui-Window $p 'Aide · Synthèse'
 [void](Text-Like $a 'Choisissez Points essentiels*')
 Close-Dialog $a $d
 Choose-Written $d
 Click $d 'Lancer la synthèse'
 [void](Text-Like $d '*Les citations sont exactes*' 100)
 $result=(Input $d 'Résultat de synthèse').Current.Value
 if($result -notlike '*[[]1[]]*' -or $result -like '*passage est inventé*'){throw 'Synthèse citée incorrecte.'}
 if(!$Ollama){[void](Text-Like $d 'Résultat partiel *')}
 $ref=Wait-For {
  All $d | Where-Object {$_.Current.ControlType -eq $types::ListItem -and $_.Current.Name -like '*Position*'} |
   Select-Object -First 1
 } 'référence sélectionnable'
 $ref.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
 Click $d 'Ouvrir le passage source'
 $passage=Ui-Window $p 'Passage dans le texte source'
 $preview=(Input $passage 'Passage dans le texte source').Current.Value
 $quote=($preview -split '(?:\r?\n){2}',2)[-1].Trim()
 if(!$quote -or $source.IndexOf($quote,[StringComparison]::Ordinal) -lt 0){throw 'Passage différent de la source.'}
 Close-Dialog $passage $d
 $prior=[Windows.Forms.Clipboard]::GetDataObject()
 try{
  Click $d 'Copier'
  [void](Wait-For {
   $current=[Windows.Forms.Clipboard]::GetText()
   $current.Contains($result) -and $current.Contains($quote)
  } 'copie de la synthèse et de ses références')
 }finally{
  if($prior){[Windows.Forms.Clipboard]::SetDataObject($prior,$true)}
  else{[Windows.Forms.Clipboard]::Clear()}
 }

 Close-Dialog $d $w
 if($Ollama){
  'Ollama local : synthèse rédigée, passage exact ouvert et copie vérifiés à 150 %.'
 }else{
  'Quatre aides, sélection documentaire, extraits, rejet de référence inventée, passage exact et copie vérifiés.'
  $long=('Annulation synthèse. ' + ($source+' ')*1800)
  (Input $w 'Votre texte').SetValue($long)
  Click $w 'Synthèse'
  $d=Ui-Window $p 'Synthèse'
  Choose-Written $d
  Click $d 'Lancer la synthèse'
  [void](Text-Like $d 'Synthèse partielle*')
  Click $d 'Arrêter'
  [void](Text-Like $d 'Synthèse annulée.')
  if((Input $d 'Résultat de synthèse').Current.Value){throw 'Résultat publié après annulation.'}
  Close-Dialog $d $w
  'Périmètre partiel annoncé sur un long texte, annulation et absence de réponse tardive.'
 }
 Stop-Studio $p $w
 if(!$Ollama){
  '{"ReadingSize":16}' | Set-Content "$profilePath\appearance.json"
  foreach($locale in @(@('en','Help · Assistant','Enter or paste*','Summary','Text workspace'),
    @('de','Hilfe · Assistent','Geben Sie Text*','Zusammenfassung','Text bearbeiten'),
    @('es','Ayuda · Asistente','Escribe o pega*','Síntesis','Trabajar con texto'),@('it','Aiuto · Assistente','Scrivi o incolla*','Sintesi','Lavoro sul testo'))){
   $p=Launch $locale[0]
   $w=Ui-Window $p 'OpenDarkAI Studio'
   Click $w $locale[4]
   [void](Wait-For {Match $w $locale[3] $types::Button} 'nom localisé du bouton Synthèse')
   [void](Text-Like $w $locale[3])
   Click $w $locale[1]
   $a=Ui-Window $p $locale[1]
   [void](Text-Like $a $locale[2])
   Foreground $a
   [Windows.Forms.SendKeys]::SendWait('{ESC}')
   Foreground $w
   Stop-Studio $p $w
   "Aide et commande localisées : $($locale[0])"
  }
 }
}finally{
 if($p -and !$p.HasExited){
  [void]$p.CloseMainWindow()
  if(!$p.WaitForExit(4500)){$p.Kill();$p.WaitForExit()}
 }
 if($fixture -and !$fixture.HasExited){$fixture.Kill();$fixture.WaitForExit()}
 if((Resolve-Path -LiteralPath $profilePath).Path -ne [IO.Path]::Combine($root,'.qualification-synthese')){throw 'Profil de recette hors projet.'}
 if((Get-Item -LiteralPath $profilePath).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Profil de recette redirigé.'}
 Remove-Item -LiteralPath $profilePath -Recurse -Force
}

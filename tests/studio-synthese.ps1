param([switch]$Ollama, [switch]$Capture, [int]$ExpectedDpi = 0, [switch]$SummaryOnly)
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
@{ReadingSize=22;ActionLabels=[bool]$Ollama} | ConvertTo-Json -Compress | Set-Content "$profilePath\appearance.json"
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
function Choose-Points($D){
 Foreground $D
 $combo=Match $D 'Type de synthèse' $types::ComboBox
 $combo.SetFocus()
 [Windows.Forms.SendKeys]::SendWait('{F4}{END}{ENTER}')
}
function Choose-SummaryMode($Window,$Name){
 $combo=Match $Window 'Type de synthèse' $types::ComboBox
 $popup=$combo.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern)
 $popup.Expand()
 $choice=Wait-For {Match $Window $Name $types::ListItem} $Name
 $choice.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
 if($popup.Current.ExpandCollapseState -eq [Windows.Automation.ExpandCollapseState]::Expanded){$popup.Collapse()}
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
function Save-Capture($Window, $Name = 'Studio-Refonte-Assistant.png'){
 $render=Render-Window $Window
 try{$render.Bitmap.Save((Join-Path $root $Name),[Drawing.Imaging.ImageFormat]::Png)}
 finally{$render.Bitmap.Dispose()}
}
function Robot-Frame($Window){
 $labelBounds=(Match $Window 'OpenDarkAI Studio' $types::Text).Current.BoundingRectangle
 $render=Render-Window $Window
 try{
  $scale=[SummaryNative]::GetDpiForWindow([IntPtr]$Window.Current.NativeWindowHandle)/96
  $left=[int]($labelBounds.Left-$render.Left-52*$scale)
  $top=[int]($labelBounds.Top-$render.Top-14*$scale)
  $mask=New-Object Text.StringBuilder
  for($y=4;$y -lt 48*$scale;$y+=3){
   for($x=4;$x -lt 49*$scale;$x+=3){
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
 $windowDpi=[SummaryNative]::GetDpiForWindow([IntPtr]$w.Current.NativeWindowHandle)
 if($ExpectedDpi -and $windowDpi -ne $ExpectedDpi){throw "Fenêtre à $windowDpi DPI, attendu : $ExpectedDpi."}
 "Fenêtre : $windowDpi DPI, lecture : 22 DIP."
 $source="Le jardin ouvre à neuf heures. Le jardin ferme à dix-sept heures. L’entrée du jardin est gratuite."
 if(!$Ollama -and !$SummaryOnly){
  Foreground $w
  (Wait-For {Match $w 'Envoyer' $types::Button} 'commande Envoyer').SetFocus()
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
   (Match $w 'Envoyer' $types::Button).SetFocus()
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
  Click $w 'Synthétiser la sélection'
  [void](Text-Like $w 'Sélectionnez un document dans la liste de session.')
  Click $w 'Paramètres'
  if(Match $w 'Sélectionnez un document dans la liste de session.' $types::Text){throw 'Message documentaire hors de Documents.'}
  Click $w 'À propos'
  $about=Ui-Window $p 'À propos'
  [void](Text-Like $about 'OpenDarkAI Studio')
  [void](Text-Like $about 'Offert par Le Sire De Grave')
  [void](Text-Like $about "Avec l’aide de l’IA · ChatGPT")
  Foreground $about
  [Windows.Forms.SendKeys]::SendWait('{ESC}')
  Foreground $w
  Click $w 'IA locale'
  [void](Text-Like $w 'Service à vérifier')
  [void](Text-Like $w 'API · prête')
  'À propos, IA locale et portée du message documentaire vérifiés.'
  Click $w 'Assistant'
  Click $w 'Ce modèle sur mon PC'
  $advice=Ui-Window $p 'Ce modèle sur mon PC'
  [void](Text-Like $advice 'Votre ordinateur')
  [void](Text-Like $advice 'Modèle et usages')
  [void](Wait-For { (Match $advice 'Tester sur ce PC' $types::Button).Current.IsEnabled } 'essai PC disponible')
  Click $advice 'Tester sur ce PC'
  [void](Text-Like $advice '*Essai terminé*')
  [void](Text-Like $advice 'Test local simulé.')
  Close-Dialog $advice $w
  Click $w 'Documents'
  (Match $w 'Coller ou modifier un texte').GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
  (Input $w 'Titre du document').SetValue('Jardin fictif')
  (Input $w 'Texte du document').SetValue($source)
  Click $w "Ajouter à l’index"
  [void](Text-Like $w '*Jardin fictif.*')
  Click $w 'Synthétiser la sélection'
  [void](Text-Like $w 'Synthèse prête.')
  $selected=(Input $w 'Résultat de synthèse').Current.Value
  if($selected -notlike '*Le jardin ouvre à neuf heures.*'){throw 'Document sélectionné absent du résumé.'}
  Click $w 'Assistant'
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
   if((Input $w 'Votre texte').Current.Value -cne $failure[0]){throw 'Saisie modifiée après erreur.'}
   Start-Sleep -Milliseconds 300
   if(!(Robot-Matches (Robot-Frame $w) $rest) -or (Match $w 'Arrêter' $types::Button).Current.IsEnabled){throw 'Pas de retour au repos.'}
  }
  Click $w 'Paramètres'
  Click $w 'Taille du texte et décorations'
  $appearance=Ui-Window $p 'Apparence de Studio'
  $motion=Match $appearance 'Animer le robot pendant les réponses' $types::CheckBox
  $motion.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle()
  $tools=Match $appearance 'Présentation des outils de texte' $types::ComboBox
  $tools.SetFocus()
  [Windows.Forms.SendKeys]::SendWait('{F4}{HOME}{ENTER}')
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
  Click $w 'Nouvelle conversation'
  (Input $w 'Votre texte').SetValue('Saisie fictive de correction.')
  Click $w 'Corriger'
  [void](Text-Like $w 'Proposition à relire*')
  $original=(Match $w 'Texte original').GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern)
  $original.Expand()
  if((Input $w 'Texte original').Current.Value -ne 'Saisie fictive de correction.'){throw 'Original modifié.'}
  $conversations=(Match $w 'Conversations de session' $types::ComboBox).GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern)
  foreach($draft in @(@('Conversation 1','Flux fictif'),@('Conversation 2','Saisie fictive de correction.'))){
   $conversations.Expand()
   $item=Wait-For {Match $w $draft[0] $types::ListItem} $draft[0]
   $item.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
   if($conversations.Current.ExpandCollapseState -eq [Windows.Automation.ExpandCollapseState]::Expanded){$conversations.Collapse()}
   [void](Wait-For {(Input $w 'Votre texte').Current.Value -eq $draft[1]} 'brouillon de conversation')
  }
  if((Input $w 'Votre texte').Current.Value -ne 'Saisie fictive de correction.'){throw 'Brouillon de texte perdu.'}
  $handle=[IntPtr]$w.Current.NativeWindowHandle
  $bounds=New-Object SummaryNative+Rect
  [void][SummaryNative]::GetWindowRect($handle,[ref]$bounds)
  try {
   [void][SummaryNative]::MoveWindow($handle,$bounds.Left,$bounds.Top,[int](745*$windowDpi/96),[int](615*$windowDpi/96),$true)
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
  [void](Wait-For {
   $inputBox=Match $w 'Votre texte' $types::Edit
   $outputBox=Match $w 'Réponse ou proposition' $types::Edit
   if($inputBox -and $outputBox -and -not $inputBox.Current.IsOffscreen -and -not $outputBox.Current.IsOffscreen){
    $outputBox.Current.BoundingRectangle.Left -gt ($inputBox.Current.BoundingRectangle.Right + 5)
   }
  } 'retour aux deux panneaux visibles côte à côte')
  $splitter=Match $w 'Ajuster la largeur des panneaux'
  if(!$splitter.Current.IsKeyboardFocusable){throw 'Séparateur non accessible au clavier.'}
  $before=(Match $w 'Votre texte' $types::Edit).Current.BoundingRectangle.Width
  $splitter.SetFocus()
  [Windows.Forms.SendKeys]::SendWait('{RIGHT 3}')
  [void](Wait-For { (Match $w 'Votre texte' $types::Edit).Current.BoundingRectangle.Width -gt $before } 'redimensionnement au clavier')
  [Windows.Forms.SendKeys]::SendWait('{LEFT 3}')
  $longText="Texte long fictif`n`n" + ("Paragraphe de demande fictive.`n`n" * 50) + 'Dernière ligne de saisie.'
  (Input $w 'Votre texte').SetValue($longText)
  Click $w 'Envoyer'
  [void](Text-Like $w 'Réponse terminée.')
  if((Input $w 'Votre texte').Current.Value -cne $longText -or
     !(Input $w 'Réponse ou proposition').Current.Value.EndsWith('Dernière ligne de réponse.')){
   throw 'Texte long tronqué.'
  }
  foreach($label in @('Votre texte','Réponse ou proposition')){
   (Match $w $label $types::Edit).SetFocus()
   [Windows.Forms.SendKeys]::SendWait('^{END}')
  }
  'Séparateur clavier et édition de textes longs dans les deux panneaux vérifiés.'
  $example = "Préparez les points à vérifier pour la réunion fictive du projet Atlas. Elle est prévue le 12 décembre à 14 h 30. Le budget proposé de 2 500 euros reste à examiner."
  (Input $w 'Votre texte').SetValue($example)
  Click $w 'Envoyer'
  [void](Text-Like $w 'Réponse terminée.')
  [void](Text-Like $w 'Projet Atlas')
  [void](Text-Like $w 'Vérifier le budget.')
  [void](Text-Like $w 'budget = 2500')
  $prior=[Windows.Forms.Clipboard]::GetDataObject()
  try{
   Click $w 'Copier'
   [void](Wait-For {
    $current=[Windows.Forms.Clipboard]::GetText()
    $current.StartsWith('# Projet Atlas') -and $current.Contains('**12 décembre**') -and $current.Contains('```text')
   } 'copie Markdown avec marqueurs et bloc de code')
  }finally{
   if($prior){[Windows.Forms.Clipboard]::SetDataObject($prior,$true)}
   else{[Windows.Forms.Clipboard]::Clear()}
  }
  if($Capture){Save-Capture $w}
  'Titres, liste, emphase et code affichés, Markdown conservé à la copie.'
  'Flux, Ctrl+Entrée, annulation depuis Paramètres, relance et conservation des deux espaces vérifiés.'
 }
 $valmont="La médiathèque de Valmont a accueilli 48 000 visiteurs, soit une hausse de 20 %. Son budget s’élève à 420 000 €. Six salariés et huit bénévoles assurent le fonctionnement de la médiathèque. Les projets prévus pour 2027 restent conditionnés à l’obtention d’une subvention. L’équipe a publié le bilan de l’établissement."
 function Assert-Valmont($Text){
  foreach($fact in @('48 000 visiteurs','20','420 000 €','six salariés et huit bénévoles','prévus','2027','conditionn','subvention')){
   if($Text -notmatch [regex]::Escape($fact)){throw "Élément du bilan omis : $fact"}
  }
 }
 Click $w 'Assistant'
 (Input $w 'Votre texte').SetValue($valmont)
 Click $w 'Synthèse'
 if($Ollama){[void](Text-Like $w 'Synthèse prête.' 100)}
 else{[void](Text-Like $w '*Rédigé avec Ollama*' 100)}
 $result=(Input $w 'Réponse ou proposition').Current.Value
 Assert-Valmont $result
 if($result.StartsWith('•') -or $result -match 'UTF-16|Position' -or $result.Length -ge $valmont.Length){throw "La synthèse principale doit raccourcir le texte sans l'afficher en liste."}
 $details=(Match $w 'Sources et passages exacts').GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern)
 if($details.Current.ExpandCollapseState -ne [Windows.Automation.ExpandCollapseState]::Collapsed){throw 'Le volet de sources est ouvert par défaut.'}
 if($Capture){Save-Capture $w 'Studio-Synthese-Valmont.png'}
 $original=(Match $w 'Texte original').GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern)
 $original.Expand()
 if((Input $w 'Texte original').Current.Value -cne $valmont -or (Input $w 'Votre texte').Current.Value -cne $valmont){throw 'Original modifié.'}
 $original.Collapse()
 $details.Expand()
 $ref=Wait-For {
  All $w | Where-Object {$_.Current.ControlType -eq $types::ListItem -and $_.Current.Name -like '[[]1[]]*'} |
   Select-Object -First 1
 } 'référence sélectionnable'
 $ref.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
 Click $w 'Ouvrir le passage source'
 $passage=Ui-Window $p 'Passage dans le texte source'
 $preview=(Input $passage 'Passage dans le texte source').Current.Value
 $quote=($preview -split '(?:\r?\n){2}',2)[-1].Trim()
 if(!$quote -or $valmont.IndexOf($quote,[StringComparison]::Ordinal) -lt 0 -or $preview -match 'UTF-16|position'){throw 'Passage exact ou présentation incorrecte.'}
 Close-Dialog $passage $w
 $prior=[Windows.Forms.Clipboard]::GetDataObject()
 try{
  Click $w 'Copier'
  [void](Wait-For { [Windows.Forms.Clipboard]::GetText() -ceq $result } 'copie du résumé seul')
  Click $w 'Copier avec les sources'
  [void](Wait-For {
   $current=[Windows.Forms.Clipboard]::GetText()
   $current.Contains($result) -and $current.Contains($quote)
  } 'copie de la synthèse et de ses références')
 }finally{
  if($prior){[Windows.Forms.Clipboard]::SetDataObject($prior,$true)}
  else{[Windows.Forms.Clipboard]::Clear()}
 }

 $details.Collapse()
 Choose-SummaryMode $w 'Synthèse fidèle'
 [void](Text-Like $w 'Extraits sélectionnés dans le texte, sans reformulation.*')
 $faithful=(Input $w 'Réponse ou proposition').Current.Value
 Assert-Valmont $faithful
 foreach($line in ($faithful -split '(?:\r?\n){2}')){
  if(!$valmont.Contains($line)){throw 'La synthèse fidèle a reformulé un passage.'}
 }
 Choose-Points $w
 [void](Text-Like $w 'Procédé extractif local.*')
 $points=(Input $w 'Réponse ou proposition').Current.Value
 Assert-Valmont $points
 if(!$points.StartsWith('•')){throw 'Points essentiels sans liste.'}
 Click $w 'Documents'
 (Input $w 'Titre du document').SetValue('')
 (Input $w 'Texte du document').SetValue($valmont)
 Click $w 'Synthèse'
 if($Ollama){[void](Text-Like $w 'Synthèse prête.' 100)}
 else{[void](Text-Like $w '*Rédigé avec Ollama*' 100)}
 Assert-Valmont (Input $w 'Résultat de synthèse').Current.Value
 if((Input $w 'Texte du document').Current.Value -cne $valmont){throw 'Texte du document modifié.'}
 Click $w 'Extraits exacts'
 [void](Text-Like $w '*extrait(s) exact(s).*')
 $documentRef=Wait-For {
  All $w | Where-Object {$_.Current.ControlType -eq $types::ListItem -and $_.Current.Name -like 'Texte du document · *'} |
   Select-Object -First 1
 } 'extrait du document non indexé'
 $documentRef.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
 [void](Wait-For { (Input $w 'Passage dans le texte source').Current.Value -ceq $valmont } "source de l’extrait exact")
 'Valmont : synthèse, points essentiels, extraits exacts du document sans titre ni index, copie et passages vérifiés.'
 if($Ollama){
  $valmontFile=Join-Path $profilePath 'Valmont.txt'
  [IO.File]::WriteAllText($valmontFile,$valmont)
  Click $w 'Ouvrir un texte'
  $picker=Ui-Window $p 'Ouvrir un texte UTF-8'
  Foreground $picker
  $fileName=Wait-For {
   All $picker | Where-Object {
    $_.Current.ControlType -eq $types::Edit -and ($_.Current.AutomationId -eq '1148' -or $_.Current.Name -like 'Nom du fichier*')
   } | Select-Object -First 1
  } 'nom du fichier dans la fenêtre Windows'
  $fileName.SetFocus()
  $fileName.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($valmontFile)
  [Windows.Forms.SendKeys]::SendWait('{ENTER}')
  [void](Text-Like $w 'Document ouvert. Vous pouvez le synthétiser directement.')
  Click $w 'Synthèse'
  [void](Text-Like $w 'Synthèse prête.')
  Assert-Valmont (Input $w 'Résultat de synthèse').Current.Value
  'Fichier Valmont ouvert et résumé sans index.'
  Click $w "Ajouter à l’index"
  [void](Text-Like $w 'Document indexé : Valmont.' 60)
  (Input $w 'Question aux documents').SetValue('Valmont visiteurs et budget')
  Click $w 'Rechercher'
  [void](Text-Like $w '*passage(s).*' 60)
  $searchRef=Wait-For {
   $citations=Match $w 'Citations disponibles' $types::List
   if($citations){
    All $citations | Where-Object {$_.Current.ControlType -eq $types::ListItem -and $_.Current.Name -like 'Valmont · *'} |
     Select-Object -First 1
   }
  } 'résultat de la recherche documentaire'
  $searchRef.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
  [void](Text-Like $w '*Correspondance confirmée avec l?index.*')
  'Indexation, recherche documentaire et vérification de la citation observées avec Ollama réel.'
  "Ollama local : sélection des passages Valmont et conservation des faits vérifiées à $windowDpi DPI."
 }else{
  Click $w 'Assistant'
  $long=('Les réservations passent par le guichet. Le jardin reste ouvert aux familles. ')*1800
  (Input $w 'Votre texte').SetValue($long)
  Click $w 'Synthèse'
  [void](Text-Like $w '*Synthèse partielle. Seul le début du texte a été traité.*')
  $previousResult=(Input $w 'Réponse ou proposition').Current.Value
  (Input $w 'Votre texte').SetValue('Annulation synthèse en 2026. ' + $long)
  Click $w 'Synthèse'
  [void](Text-Like $w 'Réponse en cours')
  Click $w 'Arrêter'
  [void](Text-Like $w 'Traitement arrêté*')
  if((Input $w 'Réponse ou proposition').Current.Value -cne $previousResult){throw 'Le résultat a changé après annulation.'}
  (Input $w 'Votre texte').SetValue('Erreur de synthèse en 2026. ' + $valmont)
  Click $w 'Synthèse'
  [void](Text-Like $w '*Synthèse fidèle affichée.*HTTP 429*')
  Assert-Valmont (Input $w 'Réponse ou proposition').Current.Value
  (Input $w 'Votre texte').SetValue('Synthèse incohérente en 2026. ' + $valmont)
  Click $w 'Synthèse'
  [void](Text-Like $w '*Synthèse fidèle affichée.*chiffres, dates ou unités*')
  $rejected=(Input $w 'Réponse ou proposition').Current.Value
  Assert-Valmont $rejected
  if($rejected -match '88 000'){throw "La valeur inventée est visible malgré le contrôle de fidélité."}
  'Périmètre partiel, annulation et bascule fidèle après erreur ou valeur incohérente vérifiés.'
  $relecture="Si une pièce manque, le dossier ne sera examiné que si l'association la fournit dans un délai de 10 jours. Le dossier est remis au guichet en 2027. Une notice explique le dépôt."
  (Input $w 'Votre texte').SetValue("Relecture syntaxique. $relecture")
  Click $w 'Synthèse'
  [void](Text-Like $w '*Rédigé avec Ollama*')
  if((Input $w 'Réponse ou proposition').Current.Value -notmatch 'Si une pièce manque,'){throw 'Syntaxe non corrigée après la nouvelle tentative.'}
  (Input $w 'Votre texte').SetValue("Relecture syntaxique persistante. $relecture")
  Click $w 'Synthèse'
  [void](Text-Like $w "*Synthèse fidèle affichée.*problème d’accord ou de syntaxe*")
  if((Input $w 'Réponse ou proposition').Current.Value -match 'pièce manquante'){throw 'La construction rejetée reste visible.'}
  'Correction grammaticale contrôlée et repli explicite après un second échec.'
 }
 Stop-Studio $p $w
 if(!$Ollama){
  New-Item -ItemType File -Path "$profilePath\empty-models" | Out-Null
  $p=Launch fr
  $w=Ui-Window $p 'OpenDarkAI Studio'
  [void](Text-Like $w 'Aucun modèle conversationnel vérifié.')
  (Input $w 'Votre texte').SetValue($valmont)
  Click $w 'Synthèse'
  [void](Text-Like $w '*Synthèse fidèle affichée.*Aucun modèle conversationnel vérifié.*')
  Assert-Valmont (Input $w 'Réponse ou proposition').Current.Value
  Stop-Studio $p $w
  "Résumé local disponible en l’absence de modèle conversationnel."
  '{"ReadingSize":16}' | Set-Content "$profilePath\appearance.json"
  foreach($locale in @(@('en','Help · Assistant','Enter or paste*','Summary','Local AI','About'),
    @('de','Hilfe · Assistent','Geben Sie Text*','Zusammenfassung','Lokale KI','Über Studio'),
    @('es','Ayuda · Asistente','Escribe o pega*','Síntesis','IA local','Acerca de'),
    @('it','Aiuto · Assistente','Scrivi o incolla*','Sintesi','IA locale','Informazioni'))){
   $p=Launch $locale[0]
   $w=Ui-Window $p 'OpenDarkAI Studio'
   [void](Wait-For {Match $w $locale[3] $types::Button} 'nom localisé du bouton Synthèse')
   [void](Text-Like $w $locale[3])
   [void](Wait-For {Match $w $locale[4] $types::Button} 'nom localisé de la rubrique IA locale')
   Click $w $locale[1]
   $a=Ui-Window $p $locale[1]
   [void](Text-Like $a $locale[2])
   Foreground $a
   [Windows.Forms.SendKeys]::SendWait('{ESC}')
   Foreground $w
   Click $w $locale[5]
   $about=Ui-Window $p $locale[5]
   [void](Text-Like $about 'OpenDarkAI Studio')
   Foreground $about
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

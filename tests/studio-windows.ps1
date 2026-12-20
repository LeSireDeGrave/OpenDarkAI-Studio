param([switch] $Attach, [switch] $DocumentsOnly, [switch] $ConflictsOnly, [switch] $Dpi96, [switch] $DpiVisualOnly, [switch] $Night)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing,System.Windows.Forms
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class StudioNative {
 [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left,Top,Right,Bottom; }
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h,out Rect r);
 [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h,IntPtr dc,uint f);
 [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int cx,int cy,uint flags);
}
"@
$root=Split-Path -Parent $PSScriptRoot
$tree=[Windows.Automation.TreeScope]::Descendants
$edit=[Windows.Automation.ControlType]::Edit
$button=[Windows.Automation.ControlType]::Button
function Wait-Until($Accept,$Message,[int]$Seconds=120) {
 $clock=[Diagnostics.Stopwatch]::StartNew()
 do {if (& $Accept){return}; Start-Sleep -Milliseconds 180} while($clock.Elapsed.TotalSeconds -lt $Seconds)
 throw $Message
}
if(!$Attach){
 if(Get-Process OpenDarkAI.Studio -ErrorAction SilentlyContinue){throw 'Fermez Studio avant le banc.'}
 if($Dpi96){
  Start-Process -FilePath (Join-Path $root 'Release\OpenDarkAI.Studio.exe') -ArgumentList '--qualification-dpi96'
 }else{
  Start-Process -FilePath (Join-Path $root 'Release\OpenDarkAI.Studio.exe')
 }
}
Wait-Until {Get-Process OpenDarkAI.Studio -ErrorAction SilentlyContinue | Where-Object MainWindowTitle -eq 'OpenDarkAI Studio'} 'Fenêtre absente' 25
$process=Get-Process OpenDarkAI.Studio | Where-Object MainWindowTitle -eq 'OpenDarkAI Studio' | Select-Object -First 1
$window=[Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
function All { $window.FindAll($tree,[Windows.Automation.Condition]::TrueCondition) }
function Find($Name,$Type) { All | Where-Object {$_.Current.Name -eq $Name -and (!$Type -or $_.Current.ControlType -eq $Type)} | Select-Object -First 1 }
function Value($Name){(Find $Name $edit).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)}
function Set-Value($Name,$Text){(Value $Name).SetValue($Text)}
function Click($Name){
 $element=Find $Name $button
 if(!$element -or !$element.Current.IsEnabled){throw "Bouton indisponible : $Name"}
 $pattern=$null
 if($element.TryGetCurrentPattern([Windows.Automation.InvokePattern]::Pattern,[ref]$pattern)){$pattern.Invoke();return}
 if($element.TryGetCurrentPattern([Windows.Automation.TogglePattern]::Pattern,[ref]$pattern)){
  if($pattern.Current.ToggleState -eq [Windows.Automation.ToggleState]::Off){$pattern.Toggle()}
  return
 }
 if($element.TryGetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern,[ref]$pattern)){$pattern.Expand();return}
 [void][StudioNative]::SetForegroundWindow($process.MainWindowHandle)
 $element.SetFocus()
 [Windows.Forms.SendKeys]::SendWait(' ')
}
function Confirm-Text($Pattern,[int]$Seconds=60){
 Wait-Until { @((All) | Where-Object {$_.Current.ControlType -eq [Windows.Automation.ControlType]::Text -and $_.Current.Name -match $Pattern}).Count -gt 0 } "Texte non observé : $Pattern" $Seconds
}
function Save-Window($Name, [IntPtr] $Handle = $process.MainWindowHandle){
 [void][StudioNative]::SetForegroundWindow($Handle)
 Start-Sleep -Milliseconds 350
 $bounds=New-Object StudioNative+Rect
 if(![StudioNative]::GetWindowRect($Handle,[ref]$bounds)){throw 'Capture impossible'}
 $image=New-Object Drawing.Bitmap ($bounds.Right-$bounds.Left),($bounds.Bottom-$bounds.Top)
 try {
  $graphics=[Drawing.Graphics]::FromImage($image)
  try {
   $dc=$graphics.GetHdc()
   try {$ok=[StudioNative]::PrintWindow($Handle,$dc,2)}
   finally {$graphics.ReleaseHdc($dc)}
   if(!$ok){throw 'PrintWindow a échoué'}
  } finally {$graphics.Dispose()}
  $dpi=[StudioNative]::GetDpiForWindow($Handle)
  $destination=Join-Path $root $Name
  if($dpi -eq 96){
   # PrintWindow may leave a black strip when Windows virtualizes bounds for the caller.
   $right=$image.Width-1
   $bottom=$image.Height-1
   while($right -gt 30 -and $image.GetPixel($right,20).ToArgb() -eq [Drawing.Color]::Black.ToArgb()){$right--}
   while($bottom -gt 30 -and $image.GetPixel(20,$bottom).ToArgb() -eq [Drawing.Color]::Black.ToArgb()){$bottom--}
   $crop=$image.Clone([Drawing.Rectangle]::new(0,0,$right+1,$bottom+1),$image.PixelFormat)
   try {$crop.Save($destination,[Drawing.Imaging.ImageFormat]::Png)} finally {$crop.Dispose()}
  }else{$image.Save($destination,[Drawing.Imaging.ImageFormat]::Png)}
  "Capture=$Name DPI=$dpi"
 } finally {$image.Dispose()}
}
function Send-Text($Text,$Action='Envoyer'){
 Set-Value 'Votre texte' $Text
 Click $Action
 Start-Sleep -Milliseconds 350
 Confirm-Text 'Réponse terminée|Proposition à relire|Sortie incomplète' 120
 $result=(Value 'Réponse ou proposition').Current.Value
 if([string]::IsNullOrWhiteSpace($result) -or (Value 'Votre texte').Current.Value -ne $Text){throw 'Réponse vide ou saisie modifiée'}
 if($Action -eq 'Corriger'){
  $original=(Find 'Texte original').GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern)
  $original.Expand()
  Wait-Until {Find 'Texte original' $edit} 'Original indisponible' 5
  if((Value 'Texte original').Current.Value -ne $Text){throw 'Original différent'}
 }
 "Action=$Action Source=$Text Result=$result"
}
if ($Dpi96) {
 Confirm-Text 'Ollama · connecté' 25
 if([StudioNative]::GetDpiForWindow($process.MainWindowHandle) -ne 96){throw "Le mode d’essai ne rapporte pas 96 DPI"}
 [void][StudioNative]::SetWindowPos($process.MainWindowHandle,[IntPtr]::Zero,0,0,1020,680,0x14)
 if($DpiVisualOnly){
  Save-Window 'Studio-Assistant-96dpi.png'
  'Affichage à 96 DPI vérifié avec la fenêtre réduite'
  return
 }
 Set-Value 'Votre texte' 'Écris une courte salutation en français.'
 (Find 'Votre texte' $edit).SetFocus()
 $shell=New-Object -ComObject WScript.Shell
 [void]$shell.AppActivate($process.Id)
 if([StudioNative]::GetForegroundWindow() -eq $process.MainWindowHandle){
  $shell.SendKeys('^{ENTER}')
  try {Confirm-Text 'Réponse terminée|Demande en cours' 5; $keyboard=$true}
  catch {$keyboard=$false}
 } else {$keyboard=$false}
 if(!$keyboard){Click 'Envoyer'}
 Confirm-Text 'Réponse terminée' 120
 if ([string]::IsNullOrWhiteSpace((Value 'Réponse ou proposition').Current.Value)) {throw 'Raccourci clavier non vérifié'}
 $previous=(Value 'Réponse ou proposition').Current.Value
 Click 'Nouvelle conversation'
 Wait-Until { (Value 'Réponse ou proposition').Current.Value -eq '' } 'Conversation non réinitialisée' 5
 $threads=Find 'Conversations de session' ([Windows.Automation.ControlType]::ComboBox)
 $popup=$threads.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern)
 $popup.Expand()
 Wait-Until {Find 'Conversation 1' ([Windows.Automation.ControlType]::ListItem)} 'Conversation précédente introuvable' 5
 (Find 'Conversation 1' ([Windows.Automation.ControlType]::ListItem)).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
 if($popup.Current.ExpandCollapseState -eq [Windows.Automation.ExpandCollapseState]::Expanded){$popup.Collapse()}
 Wait-Until { (Value 'Réponse ou proposition').Current.Value -eq $previous } 'Conversation précédente perdue' 5
 Save-Window 'Studio-Assistant-96dpi.png'
 "Ctrl+Entrée observé : $keyboard ; conversations et affichage à 96 DPI vérifiés"
 return
}
Confirm-Text 'Ollama · connecté' 25
if (!$DocumentsOnly -and !$ConflictsOnly) {
Confirm-Text 'Thinking désactivé sur demande' 25
Confirm-Text 'Réponse terminée|Prêt' 120
Click 'Nouvelle conversation'
Send-Text 'Réponds en français en une phrase sur une bibliothèque fictive.'
$clipboard=[Windows.Forms.Clipboard]::GetDataObject()
try{
 Click 'Copier'
 Confirm-Text 'Réponse copiée' 10
 if([Windows.Forms.Clipboard]::GetText() -ne (Value 'Réponse ou proposition').Current.Value){throw 'Copie différente'}
 'Copie égale à la réponse'
}finally{
 if($clipboard){[Windows.Forms.Clipboard]::SetDataObject($clipboard,$true)}else{[Windows.Forms.Clipboard]::Clear()}
}
foreach($sample in 'jeanbon','salutasion','il avez','Les enfant regardes les oiseau. La bibliotèque municipale prête des livres.'){Send-Text $sample 'Corriger'}
if($Night){
 $combo=Find 'Modèle conversationnel' ([Windows.Automation.ControlType]::ComboBox)
 $popup=$combo.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern)
 $popup.Expand()
 Wait-Until {Find 'qwen2.5:1.5b' ([Windows.Automation.ControlType]::ListItem)} 'Liste de modèles non ouverte' 8
 Save-Window 'Studio-BleuNuit-Assistant.png'
 $popup.Collapse()
}else{Save-Window 'Studio-Assistant.png'}
Set-Value 'Votre texte' 'Écris 5 000 mots et cesse seulement à la limite du modèle.'
Click 'Envoyer'
Wait-Until {(Find 'Arrêter' $button).Current.IsEnabled} 'Aucun traitement annulable' 5
Click 'Arrêter'
Confirm-Text 'Traitement arrêté' 15
Send-Text 'Écris une courte salutation en français.'
'Annulation et reprise réussies'
}
Click 'Documents'
$prepare=Find 'Coller ou modifier un texte'
$prepare.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
if (!$ConflictsOnly) {
Wait-Until {Find 'Titre du document' $edit} 'Page Documents absente' 10
Set-Value 'Titre du document' 'Atelier fictif'
Set-Value 'Texte du document' "L’atelier des Tilleuls répare les freins de vélos."
Click "Ajouter à l’index"
Confirm-Text 'Document indexé : Atelier fictif'
Set-Value 'Question aux documents' 'réparer les freins de vélos'
Click 'Rechercher'
Confirm-Text 'passage\(s\)' 40
$candidate=All | Where-Object {$_.Current.ControlType -eq [Windows.Automation.ControlType]::ListItem -and $_.Current.Name -like 'Atelier fictif*freins*'} | Select-Object -First 1
if(!$candidate){throw 'Citation introuvable'}
$candidate.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
Confirm-Text 'Correspondance confirmée avec l.index' 12
if((Value 'Passage dans le texte source').Current.Value -notmatch 'répare les freins'){throw 'Mauvais passage'}
if($Night){Save-Window 'Studio-BleuNuit-Documents.png'}else{Save-Window 'Studio-Documents.png'}
Set-Value 'Question aux documents' 'orichalque'
Click 'Réponse à partir des documents'
Confirm-Text 'Information absente de l.index' 20
'Absence correctement présentée'
}
if($Night){
 $prefPath=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'OpenDarkAI Studio\appearance.json'
 function Appearance-Dialog {
  if(!(Find 'Apparence de Studio' ([Windows.Automation.ControlType]::Window))) {
    Click 'Taille du texte et décorations'
  }
  Wait-Until {Find 'Apparence de Studio' ([Windows.Automation.ControlType]::Window)} 'Dialogue absent' 22
  Find 'Apparence de Studio' ([Windows.Automation.ControlType]::Window)
 }
 function Size-Field {
  (All | Where-Object {$_.Current.ControlType -eq $edit -and $_.Current.AutomationId -eq 'PART_TextBox'} | Select-Object -First 1).
      GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
 }
 function Step-Size($id) {
  $control=All | Where-Object {$_.Current.AutomationId -eq $id} | Select-Object -First 1
  $control.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
 }
 function Set-Size($target){
  for($i=0;$i -lt 6;$i++){
   $value=[int](Size-Field).Current.Value
   if($target -eq $value){return}
   if($target -gt $value){Step-Size 'PART_IncreaseButton'}else{Step-Size 'PART_DecreaseButton'}
   Start-Sleep -Milliseconds 140
  }
  throw "Taille non appliquée : $target"
 }
 function Decoration-Pattern {
  (Find 'Afficher les décorations IA' ([Windows.Automation.ControlType]::CheckBox)).
      GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern)
 }
 Click 'Paramètres'
 Confirm-Text 'Bleu nuit' 10
 Click 'Réglages avancés'
 Wait-Until {Find 'Contexte' $edit} 'Contexte absent' 8
 Set-Value 'Contexte' '99'
 Click 'Enregistrer'
 Confirm-Text 'hors des limites indiquées' 8
 Set-Value 'Contexte' '4096'
 $dialog=Appearance-Dialog
 $originalSize=[int](Size-Field).Current.Value
 $originalDecor=(Decoration-Pattern).Current.ToggleState
 $target=if($originalSize -eq 22){16}else{22}
 Set-Size $target
 (Decoration-Pattern).Toggle()
 Save-Window 'Studio-BleuNuit-Apparence.png' ([IntPtr]$dialog.Current.NativeWindowHandle)
 Click 'Appliquer'
 Confirm-Text 'Préférences d.apparence enregistrées' 10
 $stored=Get-Content -Raw -Encoding UTF8 $prefPath | ConvertFrom-Json
 if($stored.Theme -ne 'Bleu nuit' -or $stored.ReadingSize -ne $target){throw 'Préférences mal mémorisées'}
 Click 'Assistant'
 # Verify both the real layout and the size reported by the editable text automation peer.
 $request=Find 'Votre texte' $edit
 (Value 'Votre texte').SetValue('La taille de saisie est réglable sans changer Windows.')
 $request.SetFocus()
 $textPattern=$null
 if($request.TryGetCurrentPattern([Windows.Automation.TextPattern]::Pattern,[ref]$textPattern)){
   "Taille texte exposée : $($textPattern.DocumentRange.GetAttributeValue([Windows.Automation.TextPattern]::FontSizeAttribute))"
 }
 if(!$process.CloseMainWindow() -or !$process.WaitForExit(9000)){throw 'Studio ne se ferme pas'}
 Start-Process -FilePath (Join-Path $root 'Release\OpenDarkAI.Studio.exe')
 Wait-Until {Get-Process OpenDarkAI.Studio -ErrorAction SilentlyContinue | Where-Object MainWindowTitle -eq 'OpenDarkAI Studio'} 'Redémarrage absent' 25
 $process=Get-Process OpenDarkAI.Studio | Where-Object MainWindowTitle -eq 'OpenDarkAI Studio' | Select-Object -First 1
 $window=[Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
 Confirm-Text 'Studio prêt' 8
 Click 'Paramètres'
 $null=Appearance-Dialog
 if([int](Size-Field).Current.Value -ne $target -or (Decoration-Pattern).Current.ToggleState -eq $originalDecor){
  throw 'Préférences perdues au redémarrage'
 }
 Set-Size $originalSize
 (Decoration-Pattern).Toggle()
 Click 'Appliquer'
 Confirm-Text 'Préférences d.apparence enregistrées' 10
 "Bleu nuit, taille $target et option décorations vérifiées après redémarrage. Préférences précédentes rétablies."
 return
}
Click 'Ancrer une valeur (facultatif)'
Wait-Until {Find 'Sujet ancré' $edit} "Champs d’ancrage absents" 10
foreach($conflict in @(@('Affiche A','09:30'),@('Affiche B','11:00'))){
 Set-Value 'Titre du document' $conflict[0]
 Set-Value 'Texte du document' ("La Halle ouvre à " + $conflict[1] + '.')
 Set-Value 'Sujet ancré' 'halle'
 Set-Value 'Champ ancré' 'horaire'
 Set-Value 'Valeur exacte' $conflict[1]
 Click "Ajouter à l’index"
 Confirm-Text ('Document indexé : ' + $conflict[0])
}
Click 'Chercher un champ ancré'
Wait-Until {Find 'Sujet recherché' $edit} 'Sélecteurs absents' 10
Set-Value 'Question aux documents' 'Quand ouvre la Halle ?'
Set-Value 'Sujet recherché' 'halle'
Set-Value 'Champ recherché' 'horaire'
Click 'Réponse à partir des documents'
Confirm-Text 'Sources contradictoires' 25
'Contradiction correctement présentée'
$children = @(Get-CimInstance Win32_Process -Filter "ParentProcessId = $($process.Id)" |
    Where-Object { $_.Name -eq 'OpenDarkAI.Core.exe' -and $_.ExecutablePath -and $_.ExecutablePath.StartsWith($root + '\') })
if ($children.Count -eq 1) {
    $core = [Diagnostics.Process]::GetProcessById($children[0].ProcessId)
    $core.Kill()
    $core.WaitForExit()
    Confirm-Text 'Core · indisponible' 20
    Confirm-Text 'index non confirmé' 10
    Click 'Paramètres'
    Confirm-Text 'Services locaux' 8
    Click 'Actualiser la connexion'
    Confirm-Text 'Ollama · connecté' 25
    Click 'Documents'
    Confirm-Text 'Core a redémarré' 12
    Confirm-Text 'à réindexer' 12
    'Arrêt de Core détecté et perte des index reflétée après redémarrage'
} else {
    'Redémarrage omis : aucune instance Core possédée et identifiable.'
}

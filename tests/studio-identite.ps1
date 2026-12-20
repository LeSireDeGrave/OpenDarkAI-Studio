param([switch] $LanguePersistante)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing,System.Windows.Forms
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class IdentityNative {
 [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left,Top,Right,Bottom; }
 [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h,out Rect r);
 [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h,IntPtr dc,uint f);
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h,uint msg,IntPtr w,IntPtr l);
 [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h,uint msg,IntPtr w,IntPtr l);
}
"@
$root=Split-Path -Parent $PSScriptRoot
$exe=Join-Path $root 'Release\OpenDarkAI.Studio.exe'
$env:ODAI_STUDIO_QUALIFICATION=Join-Path $root '.qualification-identite'
$profilePath=$env:ODAI_STUDIO_QUALIFICATION
if(Test-Path $profilePath){throw 'Le profil de recette existe déjà.'}
New-Item $profilePath -ItemType Directory | Out-Null
'{ "ReadingSize":22 }' | Set-Content "$profilePath\appearance.json"
'{ "Language":"it" }' | Set-Content "$profilePath\settings.json"
$processes=New-Object 'System.Collections.Generic.List[System.Diagnostics.Process]'
$types=[Windows.Automation.ControlType]
$tree=[Windows.Automation.TreeScope]::Descendants
function Wait-For($Check,$Description,[int]$Seconds=15){
 $timer=[Diagnostics.Stopwatch]::StartNew()
 do {
  $result=& $Check
  if($result){return $result}
  Start-Sleep -Milliseconds 120
 }while($timer.Elapsed.TotalSeconds -lt $Seconds)
 throw "Non observé : $Description"
}
function Match($Window,$Name,$Type){
 $Window.FindAll($tree,[Windows.Automation.Condition]::TrueCondition) |
 Where-Object {$_.Current.Name -eq $Name -and (!$Type -or $_.Current.ControlType -eq $Type)} | Select-Object -First 1
}
function Click($Window,$Name){
 $item=Wait-For {Match $Window $Name $types::Button} $Name
 $item.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Read-Window($Process,$Title){
 Wait-For {
  $windows=[Windows.Automation.AutomationElement]::RootElement.FindAll(
    [Windows.Automation.TreeScope]::Children,[Windows.Automation.Condition]::TrueCondition) |
    Where-Object {$_.Current.ProcessId -eq $Process.Id}
  foreach($window in $windows){
   if($window.Current.Name -eq $Title){return $window}
   $dialog=Match $window $Title $types::Window
   if($dialog){return $dialog}
  }
 } $Title
}
function Launch([switch]$Crash){
 $arguments=@('--qualification-isolated')
 if($Crash){$arguments += '--qualification-crash'}
 $p=Start-Process $exe -ArgumentList $arguments -PassThru
 $processes.Add($p)
 return $p
}
function Close-Studio($Process){
 $window=Read-Window $Process 'OpenDarkAI Studio'
 if(![IdentityNative]::PostMessage([IntPtr]$window.Current.NativeWindowHandle,0x10,[IntPtr]0,[IntPtr]0)){
  throw 'WM_CLOSE indisponible.'
 }
 if(!$Process.WaitForExit(12000) -or $Process.ExitCode -ne 0){throw 'Arrêt normal non confirmé.'}
}
function Edit($Window,$Name){
 $item=Wait-For {Match $Window $Name $types::Edit} $Name
 $item.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
}
function Report-Count { @(Get-ChildItem "$profilePath\diagnostics\*.json" -ErrorAction SilentlyContinue).Count }
function Capture($Window,$Name){
 $hwnd=[IntPtr]$Window.Current.NativeWindowHandle
 $bounds=New-Object IdentityNative+Rect
 [void][IdentityNative]::GetWindowRect($hwnd,[ref]$bounds)
 $image=New-Object Drawing.Bitmap ($bounds.Right-$bounds.Left),($bounds.Bottom-$bounds.Top)
 try{
  $graphics=[Drawing.Graphics]::FromImage($image)
  try {
   $dc=$graphics.GetHdc()
   try {if(![IdentityNative]::PrintWindow($hwnd,$dc,2)){throw 'Capture impossible.'}}
   finally {$graphics.ReleaseHdc($dc)}
  } finally {$graphics.Dispose()}
  $image.Save((Join-Path $root $Name),[Drawing.Imaging.ImageFormat]::Png)
 }finally{$image.Dispose()}
}
try {
 if($LanguePersistante){
  $p=Launch
  $w=Read-Window $p 'OpenDarkAI Studio'
  Click $w 'Paramètres'
  $combo=Wait-For {Match $w "Langue de l’interface" $types::ComboBox} 'langue interface'
  [void][IdentityNative]::SetForegroundWindow([IntPtr]$w.Current.NativeWindowHandle)
  $combo.SetFocus()
  [Windows.Forms.SendKeys]::SendWait('{F4}{HOME}{DOWN}{ENTER}')
  Click $w 'Enregistrer'
  [void](Wait-For {(Test-Path "$profilePath\studio-options.json") -and
   (Get-Content "$profilePath\studio-options.json"|ConvertFrom-Json).Language -eq 'en'} 'langue anglaise enregistrée')
  Close-Studio $p
  $p=Launch
  $w=Read-Window $p 'OpenDarkAI Studio'
  Click $w 'Settings'
  [void](Wait-For {Match $w 'Response language' $types::Text} 'interface anglaise après redémarrage')
  if((Get-Content "$profilePath\settings.json"|ConvertFrom-Json).Language -ne 'it'){throw 'Langue de réponse modifiée.'}
  Close-Studio $p
  'Langue choisie au clavier, persistée et indépendante de la langue de réponse.'
  return
 }
 $link=(New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path $root 'OpenDarkAI Studio.lnk'))
 if($link.TargetPath -ne $exe -or $link.IconLocation -notlike "$exe,*"){throw 'Raccourci ou icône incorrect.'}
 $icon=[Drawing.Icon]::ExtractAssociatedIcon($exe)
 if(!$icon){throw 'Icône embarquée absente.'}
 $icon.Dispose()
 $studio=Launch
 $main=Read-Window $studio 'OpenDarkAI Studio'
 $handle=[IntPtr]$main.Current.NativeWindowHandle
 if([IdentityNative]::GetDpiForWindow($handle) -ne 144){throw 'La fenêtre ne rapporte pas 144 DPI.'}
 if([IdentityNative]::SendMessage($handle,0x7f,[IntPtr]1,[IntPtr]0) -eq [IntPtr]::Zero){throw 'Icône HWND absente.'}
 'Icône EXE, raccourci et HWND vérifiés. Fenêtre principale à 144 DPI.'
 (Edit $main 'Votre texte').SetValue('fixture-draft-opt-out')
 Start-Sleep -Milliseconds 650
 if(Get-ChildItem "$profilePath\sessions" -Filter draft -Recurse){throw 'Brouillon créé sans consentement.'}
 Click $main 'Paramètres'
 Click $main 'Taille du texte et décorations'
 $appearance=Read-Window $studio 'Apparence de Studio'
 $size=$main.FindAll($tree,[Windows.Automation.Condition]::TrueCondition) |
     Where-Object {$_.Current.AutomationId -eq 'PART_TextBox'} | Select-Object -First 1
 if(!$size -or $size.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value -ne '22'){throw 'Réglage 22 DIP absent.'}
 Click $appearance 'Fermer'
 Click $main 'À propos'
 $about=Read-Window $studio 'À propos'
 if([IdentityNative]::GetDpiForWindow([IntPtr]$about.Current.NativeWindowHandle) -ne 144){throw 'Le dialogue ne rapporte pas 144 DPI.'}
 foreach($credit in @("Offert par Le Sire De Grave","Avec l’aide de l’IA · ChatGPT")){
  $text=Wait-For {Match $about $credit $types::Text} $credit
  if($text.Current.IsOffscreen){throw 'Crédits hors écran.'}
 }
 foreach($label in @('Version','Licences','Diagnostic','Dépôt officiel')){
  $tile=Wait-For {Match $about $label $types::Button} $label
  if($tile.Current.IsOffscreen -or !$tile.Current.IsKeyboardFocusable){throw "Action inaccessible : $label"}
  $tile.SetFocus()
 }
 Capture $about 'Studio-Identite-Apropos-150.png'
 Click $about 'Version'
 $version=Read-Window $studio 'Version'
 $metadata=(Edit $version 'Version').Current.Value
 if($metadata -notmatch 'Version du produit : [0-9]' -or $metadata -notmatch 'Runtime : .NET' -or
    $metadata -notmatch 'Commit : Non disponible' -or $metadata -notmatch 'Compilation \(UTC\) : Non disponible'){throw 'Métadonnées inattendues.'}
 Click $version 'Fermer'
 $aboutHandle=[IntPtr]$about.Current.NativeWindowHandle
 [void][IdentityNative]::SetForegroundWindow($aboutHandle)
 if([IdentityNative]::GetForegroundWindow() -ne $aboutHandle){throw 'Premier plan indisponible pour le test clavier.'}
 [Windows.Forms.SendKeys]::SendWait('{ESC}')
 [void](Wait-For {[IdentityNative]::GetForegroundWindow() -eq $handle} 'retour de focus')
 'À propos 144 DPI, profil 22 DIP, crédits, quatre actions, version et Échap vérifiés.'
 $other=Launch
 $otherMain=Read-Window $other 'OpenDarkAI Studio'
 if(Report-Count){throw 'Faux diagnostic pour instance vivante.'}
 Close-Studio $other
 Close-Studio $studio
 if((Report-Count) -or (Get-ChildItem "$profilePath\sessions" -Filter running -Recurse)){throw 'Marqueur résiduel après arrêt normal.'}
 'Deux instances puis arrêts normaux sans rapport.'
 foreach($work in @(@('en','Settings','About','Response language'),@('de','Einstellungen','Über Studio','Antwortsprache'),
   @('es','Ajustes','Acerca de','Idioma de respuesta'),@('it','Impostazioni','Informazioni','Lingua della risposta'),@('xx','Paramètres','À propos','Langue de réponse'))){
  @{Language=$work[0];Draft=$false}|ConvertTo-Json -Compress|Set-Content "$profilePath\studio-options.json"
  $p=Launch
  $w=Read-Window $p 'OpenDarkAI Studio'
  Click $w $work[1]
  [void](Wait-For {Match $w $work[3] $types::Text} $work[3])
  Click $w $work[2]
  $d=Read-Window $p $work[2]
  $credits=$d.FindAll($tree,[Windows.Automation.Condition]::TrueCondition) |
      Where-Object {$_.Current.ControlType -eq $types::Text}
  if(!($credits | Where-Object {$_.Current.Name -like '*Le Sire De Grave*'}) -or
     !($credits | Where-Object {$_.Current.Name -like '*ChatGPT*'})){throw "Crédits absents : $($work[0])"}
  [void][IdentityNative]::SetForegroundWindow([IntPtr]$d.Current.NativeWindowHandle)
  [Windows.Forms.SendKeys]::SendWait('{ESC}')
  Start-Sleep -Milliseconds 250
  Close-Studio $p
  "Langue vérifiée : $($work[0])"
 }
 if((Get-Content "$profilePath\settings.json"|ConvertFrom-Json).Language -ne 'it'){throw 'Langue de réponse modifiée.'}
 '{"Language":"fr","Draft":true}'|Set-Content "$profilePath\studio-options.json"
 $p=Launch
 $w=Read-Window $p 'OpenDarkAI Studio'
 (Edit $w 'Votre texte').SetValue(('x' * 131073))
 [void](Wait-For {Match $w 'Brouillon non enregistré : stockage indisponible ou limite de 128 Kio dépassée.' $types::Text} 'limite des brouillons')
 if(Get-ChildItem "$profilePath\sessions" -Filter draft -Recurse){throw 'Brouillon trop volumineux écrit.'}
 (Edit $w 'Votre texte').SetValue('fixture-draft-recovery')
 $draft=Wait-For {Get-ChildItem "$profilePath\sessions" -Filter draft -Recurse} 'instantané'
 $p.Kill()
 $p.WaitForExit()
 $scratch=Join-Path $draft.DirectoryName ('draft.'+[guid]::NewGuid().ToString('N')+'.tmp')
 'écriture fictive interrompue'|Set-Content $scratch
 $p=Launch
 $w=Read-Window $p 'OpenDarkAI Studio'
 $d=Read-Window $p 'Session interrompue'
 [void](Wait-For {Match $d 'Cause inconnue' $types::Text} 'cause inconnue')
 if(Test-Path $scratch){throw 'Écriture interrompue non nettoyée.'}
 Click $d 'Restaurer'
 [void](Wait-For {(Edit $w 'Votre texte').Current.Value -eq 'fixture-draft-recovery'} 'saisie restaurée')
 if((Edit $w 'Réponse ou proposition').Current.Value){throw 'Réponse automatique inattendue.'}
 Click $w 'Paramètres'
 Click $w 'Effacer le brouillon'
 [void](Wait-For {!(Get-ChildItem "$profilePath\sessions" -Filter draft -Recurse)} 'brouillon effacé')
 Close-Studio $p
 'Arrêt forcé : cause inconnue, écriture interrompue nettoyée, limite, restauration et effacement vérifiés.'
 for($i=0;$i -lt 12;$i++){
  $name='{0:D19}-{1}.json' -f ([long]$i),([Guid]::NewGuid().ToString('N'))
  '{"reason":"qualification-seed"}'|Set-Content "$profilePath\diagnostics\$name"
 }
 $env:DOTNET_EnableCrashReport='0'
 $crash=Launch -Crash
 if(!$crash.WaitForExit(20000)){throw 'Crash provoqué sans arrêt observé.'}
 $reports=@(Get-ChildItem "$profilePath\diagnostics\*.json")
 $fatal=$reports | Where-Object {(Get-Content $_.FullName -Raw|ConvertFrom-Json).reason -eq 'fatal'}
 if($reports.Count -ne 10 -or !$fatal -or $fatal.Length -gt 131072 -or
    (Get-Content $fatal.FullName -Raw) -match 'secret-fixture|private-fixture'){throw 'Rapport fatal absent, rotation ou filtrage incorrect.'}
 'Exception fatale et exclusion de Message, Data et chemin fictif vérifiées.'
 $p=Launch
 $w=Read-Window $p 'OpenDarkAI Studio'
 $d=Read-Window $p 'Session interrompue'
 [void](Wait-For {Match $d 'Exception fatale' $types::Text} 'cause fatale')
 Click $d 'Diagnostic'
 $preview=Read-Window $p 'Diagnostic'
 $raw=(Edit $preview 'Diagnostic').Current.Value
 if(($raw|ConvertFrom-Json).reason -ne 'fatal' -or (Report-Count) -ne 10){throw 'Aperçu ou déduplication incorrecte.'}
 $prior=[Windows.Forms.Clipboard]::GetDataObject()
 try{
  Click $preview 'Copier'
  [void](Wait-For {[Windows.Forms.Clipboard]::GetText() -eq $raw} 'copie du rapport')
 }finally{
  if($prior){[Windows.Forms.Clipboard]::SetDataObject($prior,$true)}
  else{[Windows.Forms.Clipboard]::Clear()}
 }
 Click $preview 'Enregistrer'
 $target=Join-Path $profilePath 'export-teste.json'
 [void](Wait-For {([IdentityNative]::GetForegroundWindow() -ne [IntPtr]$preview.Current.NativeWindowHandle) -and [IdentityNative]::GetForegroundWindow() -ne [IntPtr]::Zero} 'sélecteur de destination')
 [Windows.Forms.SendKeys]::SendWait($target)
 [Windows.Forms.SendKeys]::SendWait('{ENTER}')
 [void](Wait-For {Test-Path $target} 'fichier exporté')
 if((Get-Content $target -Raw) -ne $raw){throw 'Export et aperçu différents.'}
 'Rotation à dix, déduplication, aperçu, copie et export JSON contrôlés.'
 Click $preview 'Fermer'
 [void](Wait-For {[IdentityNative]::GetForegroundWindow() -eq [IntPtr]$d.Current.NativeWindowHandle} 'retour à la fenêtre de reprise')
 Click $d 'Fermer'
 [void](Wait-For {[IdentityNative]::GetForegroundWindow() -eq [IntPtr]$w.Current.NativeWindowHandle} 'retour à la fenêtre principale')
 Close-Studio $p
}finally{
 foreach($p in $processes){
  if(!$p.HasExited){[void]$p.CloseMainWindow();if(!$p.WaitForExit(4000)){$p.Kill();$p.WaitForExit()}}
  $p.Dispose()
 }
}

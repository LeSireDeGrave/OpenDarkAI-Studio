param([Parameter(Mandatory=$true)][string]$QualificationRoot)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing,System.Windows.Forms
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class RestoreCapture {
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left,Top,Right,Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h,out Rect r);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h,IntPtr dc,uint f);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
}
'@
$p = Get-Process OpenDarkAI.Studio | Where-Object MainWindowTitle -eq 'OpenDarkAI Studio' | Select-Object -First 1
if (!$p -or !$p.Path.EndsWith('\Release\OpenDarkAI.Studio.exe') -or
    (Get-CimInstance Win32_Process -Filter "ProcessId=$($p.Id)").CommandLine -notmatch '--qualification-isolated') {
    throw 'An isolated Release window is required.'
}
$root = (Resolve-Path $QualificationRoot).Path
$window = [Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
$window.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState([Windows.Automation.WindowVisualState]::Maximized)
$button = [Windows.Automation.ControlType]::Button
$edit = [Windows.Automation.ControlType]::Edit
$combo = [Windows.Automation.ControlType]::ComboBox
$scope = [Windows.Automation.TreeScope]::Descendants
function All { $window.FindAll($scope,[Windows.Automation.Condition]::TrueCondition) }
function Find($name,$type) { All | Where-Object {$_.Current.Name -eq $name -and (!$type -or $_.Current.ControlType -eq $type)} | Select-Object -First 1 }
function Wait-Until($condition,$message,[int]$seconds=120) {
    $timer=[Diagnostics.Stopwatch]::StartNew()
    do { try { if (& $condition) { return } } catch {} ; Start-Sleep -Milliseconds 200 }
    until ($timer.Elapsed.TotalSeconds -ge $seconds)
    throw $message
}
function Require($condition,$message) { if (!$condition) { throw $message }; Write-Output "PASS $message" }
function Click($name) {
    $element=Find $name $button
    if (!$element -or !$element.Current.IsEnabled) { throw "Unavailable: $name" }
    $element.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Value($name) { (Find $name $edit).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern) }
function Has($pattern) { @(All | Where-Object {$_.Current.Name -match $pattern}).Count -gt 0 }
function Keys($element,$keys) {
    [void][RestoreCapture]::SetForegroundWindow($p.MainWindowHandle)
    $element.SetFocus(); [Windows.Forms.SendKeys]::SendWait($keys); Start-Sleep -Milliseconds 200
}
function Choose($name,$item) {
    $selector=Find $name $combo
    $value=$selector.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
    if ($value.Current.Value -ne $item) {
        $toggle=$selector.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern)
        $toggle.Expand()
        Wait-Until {Find $item ([Windows.Automation.ControlType]::ListItem)} "Choice missing: $item" 10
        (Find $item ([Windows.Automation.ControlType]::ListItem)).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $toggle.Collapse()
    }
    Require ($value.Current.Value -eq $item) "$name = $item"
}
function Capture($name) {
    Start-Sleep -Milliseconds 300
    $r=New-Object RestoreCapture+Rect; [void][RestoreCapture]::GetWindowRect($p.MainWindowHandle,[ref]$r)
    $b=New-Object Drawing.Bitmap ($r.Right-$r.Left),($r.Bottom-$r.Top)
    $g=[Drawing.Graphics]::FromImage($b); $dc=$g.GetHdc()
    try { if (![RestoreCapture]::PrintWindow($p.MainWindowHandle,$dc,2)){throw 'Capture failed'} }
    finally {$g.ReleaseHdc($dc);$g.Dispose()}
    try {$b.Save((Join-Path $root $name))} finally {$b.Dispose()}
    Write-Output "CAPTURE $name DPI $([RestoreCapture]::GetDpiForWindow($p.MainWindowHandle))"
}
function Transform($action,$source) {
    (Value 'Votre texte').SetValue($source)
    Click $action
    Wait-Until { (Has 'Proposition à relire') -and (Find 'Envoyer' $button).Current.IsEnabled } "Incomplete $action"
    $result=(Value 'Réponse ou proposition').Current.Value
    Require ($result.Length -gt 0) "$action returned a proposal"
    Require ((Value 'Texte original').Current.Value -eq $source -and (Value 'Votre texte').Current.Value -eq $source) "$action preserved original"
    Write-Output "RESULT $action : $result"
}
Wait-Until {Has 'Ollama · connecté'} 'Ollama unavailable' 30
Require ([RestoreCapture]::GetDpiForWindow($p.MainWindowHandle) -eq 144) 'Windows scaling 150%'
Click 'Assistant'
Choose 'Modèle conversationnel' 'qwen3.5:9b'
foreach ($name in 'Envoyer','Corriger','Reformuler','Traduire','Synthèse','Copier') { Require ($null -ne (Find $name $button)) "Direct $name" }
Require (!(Find 'Travail sur un texte' $button) -and !(Find 'Conversation' $button)) 'No mode selector'
Require (@(All | Where-Object {$_.Current.Name -eq '↑ Début' -and $_.Current.ControlType -eq $button}).Count -eq 2) 'Independent panel navigation'
Require ((Find 'Réponse' ([Windows.Automation.ControlType]::Text)).Current.BoundingRectangle.Top -lt (Find 'Votre texte' $edit).Current.BoundingRectangle.Top) 'Response above input'
$prior=$null
$clipboardReadable=$true
try { $prior=[Windows.Forms.Clipboard]::GetDataObject() }
catch { $clipboardReadable=$false; Write-Output 'INFO Clipboard inaccessible from test process; use an actual paste in the isolated Studio input and read its value.' }
function Read-CopiedText($inputName) {
    if ($clipboardReadable) { return [Windows.Forms.Clipboard]::GetText() }
    $value=Value $inputName
    $saved=$value.Current.Value
    try {
        $value.SetValue('')
        Keys (Find $inputName $edit) '^v'
        return $value.Current.Value
    } finally { $value.SetValue($saved) }
}
try {
    $question='Réponds en Markdown avec le titre Exemple et un bloc Python contenant print(42).'
    (Value 'Votre texte').SetValue($question)
    Keys (Find 'Votre texte' $edit) '^{END}+{ENTER}'
    Require ((Value 'Votre texte').Current.Value.EndsWith("`n")) 'Shift+Enter retains draft'
    Keys (Find 'Votre texte' $edit) '{ENTER}'
    Wait-Until {Has '^Réponse terminée\.'} 'Assistant generation incomplete'
    Require ($null -ne (Find 'Copier le code' $button)) 'Assistant Markdown code block'
    Click 'Copier le code'; Start-Sleep -Milliseconds 250
    Require ((Read-CopiedText 'Votre texte').Trim() -eq 'print(42)') 'Assistant code copy, independently read'
    $secondQuestion='Et maintenant, combien font 2 + 2 ? Réponds en une phrase.'
    (Value 'Votre texte').SetValue($secondQuestion)
    Click 'Envoyer'
    Wait-Until { (Has '^Réponse terminée\.') -and (Has 'combien font 2 \+ 2') } 'Second conversation response incomplete'
    Require ((Has 'print\(42\)') -and (Has 'combien font 2 \+ 2')) 'Previous and current questions visible together'
    $edges=@(All | Where-Object {$_.Current.Name -eq '↑ Début' -and $_.Current.ControlType -eq $button})
    foreach($edge in $edges) { if($edge.Current.IsEnabled) {$edge.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()} }
    Capture 'Studio-Assistant-Restore-004.png'
    Click 'Nouvelle conversation'
    Transform 'Corriger' 'Les enfant regardes les oiseau.'
    Require ((Value 'Réponse ou proposition').Current.Value -match 'Les enfants regardent les oiseaux') 'Spelling correction'
    Click 'Copier'; Start-Sleep -Milliseconds 250
    Require ((Read-CopiedText 'Votre texte') -eq (Value 'Réponse ou proposition').Current.Value) 'Copy proposal exact'
    Transform 'Reformuler' 'La bibliothèque prête des livres aux habitants.'
    Choose 'Langue cible de traduction' 'Anglais'
    Transform 'Traduire' 'Bonjour, le chat dort sur le canapé.'
    Require ((Value 'Réponse ou proposition').Current.Value -match 'cat') 'English translation'
    (Value 'Votre texte').SetValue('La bibliothèque ouvre lundi. Elle prête des livres aux habitants. Elle organise des ateliers de lecture chaque mercredi.')
    Click 'Synthèse'
    Wait-Until {Find 'Lancer la synthèse' $button} 'Summary dialog missing' 10
    Click 'Lancer la synthèse'
    Wait-Until {Has 'Passages exacts sélectionnés'} 'Summary failed' 20
    Require ((Value 'Résultat de synthèse').Current.Value.Length -gt 0) 'Summary result and exact references'
    $list=Find 'Références de synthèse' ([Windows.Automation.ControlType]::List)
    $reference=$list.FindFirst($scope,[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty,[Windows.Automation.ControlType]::ListItem))
    $reference.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Click 'Ouvrir le passage source'
    Wait-Until {Has 'Passage dans le texte source'} 'Source unavailable' 10
    Require $true 'Source passage opened'
    [Windows.Forms.SendKeys]::SendWait('{ESC}')
    Start-Sleep -Milliseconds 250
    # Close child windows by their own native window pattern.
    $detail=Find 'Passage dans le texte source' ([Windows.Automation.ControlType]::Window)
    if ($detail) {$detail.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()}
    $summary=Find 'Synthèse' ([Windows.Automation.ControlType]::Window)
    if ($summary) {$summary.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()}
    Wait-Until {(Find 'Envoyer' $button).Current.IsEnabled} 'Assistant not available' 10
    Choose 'Conversations de session' 'Conversation 1'
    Wait-Until {Find 'Copier le code' $button} 'Previous conversation was lost' 10
    Require ((Value 'Votre texte').Current.Value.Trim() -eq $secondQuestion -and (Has 'print\(42\)')) 'Conversation and request preserved'
    Click 'Programmation'
    Choose 'Modèle de programmation' 'qwen3.5:9b'
    Choose 'Profil de programmation' 'Équilibré'
    (Value 'Demande de programmation').SetValue('Donne-moi un programme C++ minimal qui affiche Bonjour, explique en trois points son fonctionnement et montre comment le compiler sous Windows. Utilise deux blocs de code, cpp bonjour.cpp et powershell, avec une explication concise.')
    Keys (Find 'Demande de programmation' $edit) '^{END}+{ENTER}'
    Require ((Value 'Demande de programmation').Current.Value.EndsWith("`n")) 'Programming Shift+Enter'
    Keys (Find 'Demande de programmation' $edit) '{ENTER}'
    Wait-Until {Has '^Réponse terminée\.'} 'Programming generation incomplete'
    $copies=@(All | Where-Object {$_.Current.Name -eq 'Copier le code' -and $_.Current.ControlType -eq $button})
    $saves=@(All | Where-Object {$_.Current.Name -eq 'Enregistrer le code' -and $_.Current.ControlType -eq $button})
    Require ($copies.Count -ge 2 -and $copies.Count -eq $saves.Count) 'Programming copy/save and code cards'
    $copies[0].GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 250
    $code=Read-CopiedText 'Demande de programmation'
    Require ($code -match 'main\s*\(') 'Programming raw code copied'
    $saves[0].GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    Wait-Until {Find 'Enregistrer le code' ([Windows.Automation.ControlType]::Window)} 'Save dialog missing' 15
    $destination=Join-Path $root 'bonjour.cpp'
    [Windows.Forms.SendKeys]::SendWait('%n^a'+$destination+'{ENTER}')
    Wait-Until {Test-Path -LiteralPath $destination} 'Code not saved' 15
    Require ([IO.File]::ReadAllText($destination) -eq $code) 'Programming code saved exactly'
    $top=Find '↑ Début' $button
    if ($top.Current.IsEnabled) {$top.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()}
    Capture 'Studio-Programmation-Restore-004.png'
    $bottom=Find '↓ Fin' $button
    if ($bottom.Current.IsEnabled) {$bottom.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()}
    Click 'Assistant'
    Require ($null -ne (Find 'Corriger' $button) -and $null -ne (Find 'Copier le code' $button)) 'Assistant restored again after Programming navigation'
} finally {
    if ($clipboardReadable) { if ($prior) {[Windows.Forms.Clipboard]::SetDataObject($prior,$true)} else {[Windows.Forms.Clipboard]::Clear()} }
}

param(
    [Parameter(Mandatory=$true)][string]$QualificationRoot,
    [Parameter(Mandatory=$true)][string]$CaptureDirectory,
    [switch]$VerifyPersistedHistory
)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing,System.Windows.Forms
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class PremiumVisualNative {
 [StructLayout(LayoutKind.Sequential)]public struct Rect { public int Left,Top,Right,Bottom; }
 [DllImport("user32.dll")]public static extern bool GetWindowRect(IntPtr h,out Rect r);
 [DllImport("user32.dll")]public static extern bool PrintWindow(IntPtr h,IntPtr dc,uint f);
 [DllImport("user32.dll")]public static extern uint GetDpiForWindow(IntPtr h);
 [DllImport("user32.dll")]public static extern bool SetForegroundWindow(IntPtr h);
}
"@
$root=(Get-Location).Path
$QualificationRoot=(Resolve-Path -LiteralPath $QualificationRoot).Path
$CaptureDirectory=(Resolve-Path -LiteralPath $CaptureDirectory).Path
if(!$QualificationRoot.StartsWith((Join-Path $root '.qualification-premium-003'),[StringComparison]::OrdinalIgnoreCase)){
    throw 'Qualification directory is outside the task.'
}
$p=Get-Process OpenDarkAI.Studio|Where-Object MainWindowTitle -eq 'OpenDarkAI Studio'|Select-Object -First 1
if(!$p -or (Get-CimInstance Win32_Process -Filter "ProcessId=$($p.Id)").CommandLine -notmatch '--qualification-isolated'){
    throw 'An isolated Release window is required.'
}
$w=[Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
$desc=[Windows.Automation.TreeScope]::Descendants
$button=[Windows.Automation.ControlType]::Button
$edit=[Windows.Automation.ControlType]::Edit
function All {$w.FindAll($desc,[Windows.Automation.Condition]::TrueCondition)}
function Find($name,$type){
    for($i=0;$i -lt 6;$i++){
        try{return (All|Where-Object {$_.Current.Name -eq $name -and (!$type -or $_.Current.ControlType -eq $type)}|Select-Object -First 1)}
        catch{Start-Sleep -Milliseconds 150}
    }
}
function Wait-Until($condition,$error,[int]$seconds=120){
    $timer=[Diagnostics.Stopwatch]::StartNew()
    do {try{if(&$condition){return}}catch{};Start-Sleep -Milliseconds 200}until($timer.Elapsed.TotalSeconds -gt $seconds)
    throw $error
}
function Click($name){
    $control=Find $name $button
    if(!$control -or !$control.Current.IsEnabled){throw "Button unavailable: $name"}
    $control.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Keys($element,$keys){
    [void][PremiumVisualNative]::SetForegroundWindow($p.MainWindowHandle)
    $element.SetFocus()
    [Windows.Forms.SendKeys]::SendWait($keys)
    Start-Sleep -Milliseconds 180
}
function Menu($name){
    Click 'Options'
    Wait-Until {Find $name ([Windows.Automation.ControlType]::MenuItem)} "Menu item missing: $name" 10
    Keys (Find $name ([Windows.Automation.ControlType]::MenuItem)) '{ENTER}'
}
function Choose($selector,$value){
    $combo=Find $selector ([Windows.Automation.ControlType]::ComboBox)
    $current=$combo.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
    if($current.Current.Value -ne $value){
        $popup=$combo.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern)
        $popup.Expand()
        Wait-Until {Find $value ([Windows.Automation.ControlType]::ListItem)} 'Choice unavailable' 10
        (Find $value ([Windows.Automation.ControlType]::ListItem)).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $popup.Collapse()
    }
    if($current.Current.Value -ne $value){throw "Incorrect choice $selector"}
}
function Require($condition,$message){if(!$condition){throw $message};Write-Output "PASS $message"}
function Capture($name){
    $r=New-Object PremiumVisualNative+Rect
    [void][PremiumVisualNative]::GetWindowRect($p.MainWindowHandle,[ref]$r)
    $bitmap=New-Object Drawing.Bitmap ($r.Right-$r.Left),($r.Bottom-$r.Top)
    $graphics=[Drawing.Graphics]::FromImage($bitmap)
    $dc=$graphics.GetHdc()
    try {if(![PremiumVisualNative]::PrintWindow($p.MainWindowHandle,$dc,2)){throw 'Capture failed'}}
    finally {$graphics.ReleaseHdc($dc);$graphics.Dispose()}
    try {$bitmap.Save((Join-Path $CaptureDirectory $name))}finally{$bitmap.Dispose()}
    Write-Output "CAPTURE $name DPI $([PremiumVisualNative]::GetDpiForWindow($p.MainWindowHandle))"
}
Click 'Programmation'
if($VerifyPersistedHistory){
    Menu 'Historique'
    $search=Find "Rechercher dans l’historique" $edit
    $search.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('MARQUEUR-003')
    Wait-Until {@(All|Where-Object {$_.Current.ControlType -eq [Windows.Automation.ControlType]::ListItem -and $_.Current.Name -match 'MARQUEUR-003'}).Count -gt 0} 'History search failed'
    Click 'Ouvrir la conversation'
    Wait-Until {@(All|Where-Object {$_.Current.Name -match 'MARQUEUR-003 échange 12'}).Count -gt 0} 'Historical final exchange missing'
    Require $true 'local twelve-turn history reopened after restart'
}
Menu 'Nouvelle conversation'
Choose 'Modèle de programmation' 'qwen3.5:9b'
Choose 'Profil de programmation' 'Équilibré'
$input=Find 'Demande de programmation' $edit
$value=$input.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
$value.SetValue("Donne-moi un programme C++ minimal qui affiche Bonjour, explique en trois points son fonctionnement et montre comment le compiler sous Windows. Utilise deux blocs de code, cpp bonjour.cpp et powershell, avec une explication concise.")
Keys $input '^{END}'
Keys $input '+{ENTER}'
Require ($value.Current.Value.EndsWith([string][char]10)) 'Shift+Enter adds a line'
Keys $input '{ENTER 3}'
Wait-Until {@(All|Where-Object {$_.Current.Name -match '^Réponse terminée\.'}).Count -gt 0} 'Generation incomplete'
$copies=@(All|Where-Object {$_.Current.Name -eq 'Copier le code' -and $_.Current.ControlType -eq $button})
$saves=@(All|Where-Object {$_.Current.Name -eq 'Enregistrer le code' -and $_.Current.ControlType -eq $button})
Require ($copies.Count -ge 2 -and $copies.Count -eq $saves.Count) 'independent code copy/save controls'
$saved=Join-Path $QualificationRoot 'saved'
New-Item -ItemType Directory -Force -Path $saved|Out-Null
$prior=[Windows.Forms.Clipboard]::GetDataObject()
try {
    foreach($index in 0,1){
        $copies[$index].GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        Start-Sleep -Milliseconds 250
        $code=[Windows.Forms.Clipboard]::GetText()
        Require ($code.Length -gt 0 -and !$code.StartsWith(([string][char]96)*3)) "block $index raw code copied"
        $name=if($index -eq 0){'premium-final.cpp'}else{'premium-final.ps1'}
        $destination=Join-Path $saved $name
        if(Test-Path -LiteralPath $destination){throw "Qualification file already exists: $name"}
        $saves[$index].GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        Wait-Until {Find 'Enregistrer le code' ([Windows.Automation.ControlType]::Window)} 'Native save dialog missing'
        [Windows.Forms.SendKeys]::SendWait('%n')
        [Windows.Forms.SendKeys]::SendWait('^a')
        [Windows.Forms.SendKeys]::SendWait($destination)
        [Windows.Forms.SendKeys]::SendWait('{ENTER}')
        Wait-Until {Test-Path -LiteralPath $destination} 'File not saved'
        Require ([Convert]::ToBase64String([IO.File]::ReadAllBytes($destination)) -eq [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($code))) "block $index saved byte-for-byte"
    }
}finally{if($prior){[Windows.Forms.Clipboard]::SetDataObject($prior,$true)}else{[Windows.Forms.Clipboard]::Clear()}}
$top=Find '↑ Début' $button
if($top.Current.IsEnabled){$top.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()}
Start-Sleep -Milliseconds 300
Capture 'Studio-Premium-003-Programmation.png'
$bottom=Find '↓ Fin' $button
if($bottom.Current.IsEnabled){$bottom.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()}
Start-Sleep -Milliseconds 300
Capture 'Studio-Premium-003-Blocs-Code.png'

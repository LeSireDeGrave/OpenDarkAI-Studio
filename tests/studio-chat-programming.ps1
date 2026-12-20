param(
    [Parameter(Mandatory=$true)][string]$Project,
    [Parameter(Mandatory=$true)][string]$CaptureDirectory,
    [switch]$AssistantOnly,
    [switch]$ProgrammingOnly
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing,System.Windows.Forms
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class ChatQualificationNative {
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left,Top,Right,Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h,out Rect r);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h,IntPtr dc,uint f);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h,uint m,IntPtr w,IntPtr l);
}
"@
$process = Get-Process OpenDarkAI.Studio | Where-Object MainWindowTitle -eq 'OpenDarkAI Studio' | Select-Object -First 1
if (!$process -or !$process.Path.EndsWith('\Release\OpenDarkAI.Studio.exe')) { throw 'Release window missing' }
$commandLine = (Get-CimInstance Win32_Process -Filter "ProcessId=$($process.Id)").CommandLine
if ($commandLine -notmatch '--qualification-isolated') { throw 'Use an isolated qualification session.' }
$Project = (Resolve-Path -LiteralPath $Project).Path
$CaptureDirectory = (Resolve-Path -LiteralPath $CaptureDirectory).Path
$window = [Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
$desc = [Windows.Automation.TreeScope]::Descendants
$button = [Windows.Automation.ControlType]::Button
$edit = [Windows.Automation.ControlType]::Edit
function All { $window.FindAll($desc,[Windows.Automation.Condition]::TrueCondition) }
function Find($name,$type) {
    All | Where-Object {$_.Current.Name -eq $name -and (!$type -or $_.Current.ControlType -eq $type)} | Select-Object -First 1
}
function Wait-Until($condition,$message,[int]$seconds=180) {
    $timer=[Diagnostics.Stopwatch]::StartNew()
    do {
        try { if (& $condition) { return } } catch [System.Runtime.InteropServices.COMException] { }
        Start-Sleep -Milliseconds 250
    } while ($timer.Elapsed.TotalSeconds -lt $seconds)
    throw $message
}
function Click($name) {
    $control=Find $name $button
    if (!$control -or !$control.Current.IsEnabled) { throw "Button unavailable: $name" }
    $control.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Value($name) { (Find $name $edit).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern) }
function Require($condition,$message) {
    if (!$condition) { throw $message }
    Write-Output "PASS $message"
}
function Has-Text($pattern) {
    try { @(All | Where-Object {$_.Current.ControlType -eq [Windows.Automation.ControlType]::Text -and $_.Current.Name -match $pattern}).Count -gt 0 }
    catch { $false }
}
function Capture($name) {
    $bounds=New-Object ChatQualificationNative+Rect
    [void][ChatQualificationNative]::GetWindowRect($process.MainWindowHandle,[ref]$bounds)
    $bitmap=New-Object Drawing.Bitmap ($bounds.Right-$bounds.Left),($bounds.Bottom-$bounds.Top)
    $graphics=[Drawing.Graphics]::FromImage($bitmap)
    $dc=$graphics.GetHdc()
    try { if (![ChatQualificationNative]::PrintWindow($process.MainWindowHandle,$dc,2)) { throw 'PrintWindow failed' } }
    finally { $graphics.ReleaseHdc($dc); $graphics.Dispose() }
    try { $bitmap.Save((Join-Path $CaptureDirectory $name)) } finally { $bitmap.Dispose() }
    Write-Output "Capture $name DPI $([ChatQualificationNative]::GetDpiForWindow($process.MainWindowHandle))"
}
function Focus-Keys($control,$keys) {
    [void][ChatQualificationNative]::SetForegroundWindow($process.MainWindowHandle)
    $control.SetFocus()
    [Windows.Forms.SendKeys]::SendWait($keys)
    Start-Sleep -Milliseconds 250
}
Wait-Until { Has-Text 'Ollama · connecté' } 'Ollama connection missing' 30
if (!$ProgrammingOnly) {
    Click 'Assistant'
    $input=Find 'Votre texte' $edit
    $text=Value 'Votre texte'
    $long=(1..100 | ForEach-Object {"Line $_"}) -join "`n"
    $text.SetValue($long)
    Focus-Keys $input '^{END}'
    $edges=@(All | Where-Object {$_.Current.Name -eq '↑ Début' -and $_.Current.ControlType -eq $button})
    Require ($edges.Count -eq 2) 'two independent start controls'
    Wait-Until {$edges[0].Current.IsEnabled} 'input scroll start unavailable' 5
    $edges[0].GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 300
    Require ($text.Current.Value -eq $long) 'start scrolling preserves input'
    Require (!$edges[0].Current.IsEnabled) 'input scrolled to start'
    $text.SetValue('Réponds en Markdown avec le titre Exemple, une phrase et un bloc Python contenant print(42).')
    Focus-Keys $input '^{END}+{ENTER}'
    Require ($text.Current.Value.EndsWith("`n")) 'Shift+Enter adds a newline without sending'
    Focus-Keys $input '{ENTER 3}'
    Wait-Until { Has-Text 'Réponse terminée' } 'Markdown generation incomplete'
    $code=Find 'Copier le code' $button
    Require ($null -ne $code) 'Markdown code copy button'
    $prior=[Windows.Forms.Clipboard]::GetDataObject()
    try {
        $code.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        Start-Sleep -Milliseconds 350
        $copied=[Windows.Forms.Clipboard]::GetText()
        Require ($copied -eq "print(42)`n" -or $copied -eq "print(42)`r`n") 'copied exact fenced code including newline'
    } finally { if ($prior) { [Windows.Forms.Clipboard]::SetDataObject($prior,$true) } }
    Capture 'Studio-Chat-Programmation-001-Assistant.png'
}
if (!$AssistantOnly) {
    $file=Join-Path $Project 'sample.py'
    $original=[IO.File]::ReadAllBytes($file)
    if (![Text.Encoding]::UTF8.GetString($original).Contains('return a - b')) { throw 'Synthetic fixture does not match expected input' }
    Click 'Programmation'
    if (!(Find 'Ouvrir un projet' $button)) {
        Click 'Options'
        Wait-Until {Find 'Projet avancé' ([Windows.Automation.ControlType]::MenuItem)} 'Advanced project entry unavailable' 10
        $advanced=Find 'Projet avancé' ([Windows.Automation.ControlType]::MenuItem)
        $advanced.SetFocus()
        [Windows.Forms.SendKeys]::SendWait('{ENTER}')
        Wait-Until {Find 'Ouvrir un projet' $button} 'Advanced workspace missing' 10
    }
    Click 'Ouvrir un projet'
    Wait-Until { @(All | Where-Object {$_.Current.Name -eq 'Ouvrir un projet' -and $_.Current.ControlType -eq [Windows.Automation.ControlType]::Window}).Count -gt 0 } 'Folder picker missing' 10
    [Windows.Forms.SendKeys]::SendWait('%d')
    [Windows.Forms.SendKeys]::SendWait($Project)
    [Windows.Forms.SendKeys]::SendWait('{ENTER}')
    Start-Sleep -Milliseconds 400
    $select=All | Where-Object {$_.Current.AutomationId -eq '1' -and $_.Current.Name -eq 'Sélectionner un dossier'} | Select-Object -First 1
    if (!$select) { throw 'Folder picker confirmation missing' }
    [void][ChatQualificationNative]::SendMessage([IntPtr]$select.Current.NativeWindowHandle,0xF5,[IntPtr]::Zero,[IntPtr]::Zero)
    Wait-Until { Has-Text 'Projet ouvert' } 'Project not opened' 15
    $item=[Windows.Automation.TreeWalker]::ControlViewWalker.GetParent((Find 'sample.py' ([Windows.Automation.ControlType]::Text)))
    $item.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 250
    Click 'Ajouter au contexte'
    (Value 'Demande de programmation').SetValue('Le test de sample.py doit réussir. Appelle replace avec exactement path="sample.py", before="return a - b", after="return a + b". Propose seulement.')
    Click 'Envoyer'
    Wait-Until { Has-Text 'Réponse terminée' } 'Tool proposal not completed'
    Require (Has-Text 'Proposé · sample.py') 'real Ollama tool proposal'
    Require ([Convert]::ToBase64String([IO.File]::ReadAllBytes($file)) -eq [Convert]::ToBase64String($original)) 'Propose preserves source bytes'
    $mode=Find 'Mode de programmation' ([Windows.Automation.ControlType]::ComboBox)
    Focus-Keys $mode '{HOME}{DOWN}{ENTER}'
    Click 'Appliquer'
    Wait-Until { [IO.File]::ReadAllText($file).Contains('return a + b') } 'Apply failed' 10
    (Value 'Demande de programmation').SetValue('Appelle check exactement avec kind="python-test", path="sample.py". Exécute réellement cet outil avant de répondre et rapporte le code de retour.')
    Click 'Envoyer'
    Wait-Until { Has-Text 'Réponse terminée' } 'Verification not completed'
    $log=(Value 'Résultats et contexte transmis').Current.Value
    Require ($log -match 'python.exe -B.*sample.py' -and $log -match 'Code de retour 0') 'actual Python test exit 0'
    Capture 'Studio-Chat-Programmation-001-Programmation.png'
    Click 'Annuler la modification'
    Wait-Until { [Convert]::ToBase64String([IO.File]::ReadAllBytes($file)) -eq [Convert]::ToBase64String($original) } 'Undo failed' 10
    Require $true 'undo restored original bytes'
}

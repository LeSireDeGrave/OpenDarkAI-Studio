param(
    [Parameter(Mandatory=$true)][ValidateSet('before','after')][string]$Phase,
    [Parameter(Mandatory=$true)][string]$QualificationRoot,
    [string[]]$Models=@('qwen2.5:1.5b','qwen3.5:9b')
)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Windows.Forms
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class PremiumBenchNative {
 [DllImport("user32.dll")]public static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")]public static extern IntPtr SendMessage(IntPtr h,uint m,IntPtr w,IntPtr l);
}
"@
$root=(Get-Location).Path
$QualificationRoot=(Resolve-Path -LiteralPath $QualificationRoot).Path
if(!$QualificationRoot.StartsWith((Join-Path $root '.qualification-premium-003'),[StringComparison]::OrdinalIgnoreCase)){
    throw 'Qualification directory is outside the task.'
}
if(Get-Process OpenDarkAI.Studio -ErrorAction SilentlyContinue){throw 'Studio already running.'}
$session=Join-Path $QualificationRoot ('ui-'+$Phase)
New-Item -ItemType Directory -Force -Path $session | Out-Null
[IO.File]::WriteAllText((Join-Path $session 'studio-options.json'),'{"Language":"fr","Draft":false}',[Text.UTF8Encoding]::new($false))
[IO.File]::WriteAllText((Join-Path $session 'settings.json'),'{"Model":"qwen2.5:1.5b","Language":"en","Context":4096,"Thinking":"off","Temperature":0}',[Text.UTF8Encoding]::new($false))
$env:ODAI_STUDIO_QUALIFICATION=$session
$p=Start-Process -FilePath (Join-Path $root 'Release\OpenDarkAI.Studio.exe') -ArgumentList '--qualification-isolated' -PassThru
$timer=[Diagnostics.Stopwatch]::StartNew()
do {Start-Sleep -Milliseconds 200;$p.Refresh()} until($p.MainWindowTitle -eq 'OpenDarkAI Studio' -or $timer.Elapsed.TotalSeconds -gt 30)
if($p.MainWindowTitle -ne 'OpenDarkAI Studio'){throw 'Release window missing'}
$w=[Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
$desc=[Windows.Automation.TreeScope]::Descendants
$button=[Windows.Automation.ControlType]::Button
$edit=[Windows.Automation.ControlType]::Edit
$text=[Windows.Automation.ControlType]::Text
function All {$w.FindAll($desc,[Windows.Automation.Condition]::TrueCondition)}
function Find($name,$type){
    for($i=0;$i -lt 7;$i++){
        try {return (All|Where-Object {$_.Current.Name -eq $name -and (!$type -or $_.Current.ControlType -eq $type)}|Select-Object -First 1)}
        catch {Start-Sleep -Milliseconds 150}
    }
}
function Wait-Until($condition,$error,[int]$seconds=45){
    $sw=[Diagnostics.Stopwatch]::StartNew()
    do {try{if(&$condition){return}}catch{};Start-Sleep -Milliseconds 150}until($sw.Elapsed.TotalSeconds -gt $seconds)
    throw $error
}
function Click($name){(Find $name $button).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()}
function Keys($element,$keys){[void][PremiumBenchNative]::SetForegroundWindow($p.MainWindowHandle);$element.SetFocus();[Windows.Forms.SendKeys]::SendWait($keys);Start-Sleep -Milliseconds 220}
$outputPath=Join-Path $QualificationRoot ('ui-'+$Phase+'.json')
$records=@()
if(Test-Path -LiteralPath $outputPath){
    $records=@((Get-Content -LiteralPath $outputPath -Raw -Encoding UTF8|ConvertFrom-Json)|Where-Object {$_.model -notin $Models})
}
try {
    Wait-Until {Find 'Ollama · connecté' $text} 'Ollama connection missing'
    Click 'Programmation'
    if($Phase -eq 'before'){
        $project=Join-Path $QualificationRoot 'project'
        New-Item -ItemType Directory -Force -Path $project | Out-Null
        [IO.File]::WriteAllText((Join-Path $project 'example.cpp'),'// synthetic fixture')
        Click 'Ouvrir un projet'
        Wait-Until {Find 'Ouvrir un projet' ([Windows.Automation.ControlType]::Window)} 'Folder picker missing'
        [Windows.Forms.SendKeys]::SendWait('%d')
        [Windows.Forms.SendKeys]::SendWait($project)
        [Windows.Forms.SendKeys]::SendWait('{ENTER}')
        Start-Sleep -Milliseconds 400
        $select=All|Where-Object {$_.Current.AutomationId -eq '1' -and $_.Current.Name -eq 'Sélectionner un dossier'}|Select-Object -First 1
        [void][PremiumBenchNative]::SendMessage([IntPtr]$select.Current.NativeWindowHandle,0xF5,[IntPtr]::Zero,[IntPtr]::Zero)
        Wait-Until {Find 'Projet ouvert.' $text} 'Project missing'
        $context=All|Where-Object {$_.Current.Name -match '^Contexte sélectionné' -and $_.Current.ControlType -eq $button}|Select-Object -First 1
        $pattern=$null
        if($context.TryGetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern,[ref]$pattern)){$pattern.Expand()}
        elseif($context.TryGetCurrentPattern([Windows.Automation.TogglePattern]::Pattern,[ref]$pattern)){
            if($pattern.Current.ToggleState -eq [Windows.Automation.ToggleState]::Off){$pattern.Toggle()}
        }else{Keys $context ' '}
        Wait-Until {Find 'Mode manuel' ([Windows.Automation.ControlType]::CheckBox)} 'Manual mode unavailable'
        $manual=Find 'Mode manuel' ([Windows.Automation.ControlType]::CheckBox)
        $manual.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle()
    }
    foreach($model in $Models){
        $selector=Find 'Modèle de programmation' ([Windows.Automation.ControlType]::ComboBox)
        $selection=$selector.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
        if($selection.Current.Value -ne $model){
            $popup=$selector.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern)
            $popup.Expand()
            Wait-Until {Find $model ([Windows.Automation.ControlType]::ListItem)} 'Model selector item unavailable'
            $item=Find $model ([Windows.Automation.ControlType]::ListItem)
            $item.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
            $popup.Collapse()
        }
        Start-Sleep -Milliseconds 250
        if($selection.Current.Value -ne $model){throw "Unexpected selected model: $($selection.Current.Value)"}
        Write-Output "Selected model $($selection.Current.Value)"
        foreach($rep in 1,2){
            $marker="READY003-$($model.Replace(':','-').Replace('.','-'))-$rep"
            $prompt="Start the answer with $marker on a separate line. Write a minimal C++17 Hello World program, explain how it works, and show a compiler command."
            $input=Find 'Demande de programmation' $edit
            $input.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($prompt)
            $clock=[Diagnostics.Stopwatch]::StartNew()
            Click 'Envoyer'
            $first=$null;$end=$null;$polls=@();$finished=$null
            do {
                $poll=[Diagnostics.Stopwatch]::StartNew()
                try {
                    $names=@(All|Where-Object {$_.Current.ControlType -eq $text}|ForEach-Object {$_.Current.Name})
                    if($null -eq $first -and @($names|Where-Object {$_ -match ('^\s*'+[regex]::Escape($marker))}).Count){$first=$clock.Elapsed.TotalMilliseconds}
                    $status=$names|Where-Object {$_ -match '^Réponse terminée\.|^Sortie incomplète|^Limite de génération atteinte'}|Select-Object -First 1
                    if($status -and $null -ne $first -and $clock.ElapsedMilliseconds -gt 300){$end=$clock.Elapsed.TotalMilliseconds;$finished=$status;break}
                } catch {}
                $polls+=$poll.Elapsed.TotalMilliseconds
                Start-Sleep -Milliseconds 125
            }until($clock.Elapsed.TotalSeconds -gt 120)
            $record=[pscustomobject]@{phase=$Phase;model=$model;repetition=$rep;first_visible_ms=$first;total_visible_ms=$end;
                status=$finished;poll_interval_ms=125;mean_poll_ms=($polls|Measure-Object -Average).Average}
            $record|ConvertTo-Json -Compress
            $records+=$record
            $records|ConvertTo-Json -Depth 4|Set-Content -LiteralPath $outputPath -Encoding UTF8
        }
        Invoke-RestMethod -Uri 'http://127.0.0.1:11434/api/generate' -Method Post -ContentType 'application/json' -Body (@{model=$model;keep_alive=0}|ConvertTo-Json -Compress) | Out-Null
    }
} finally {
    [void]$p.CloseMainWindow()
    if(!$p.WaitForExit(10000)){throw 'Qualification Studio did not close'}
}

param([string]$StudioExe = 'Release\OpenDarkAI.Studio.exe', [switch]$Capture, [switch]$StartStopped,
    [switch]$CancelStart, [switch]$AutoStart, [switch]$SharedCore, [switch]$PcAdvice, [int]$PcAdviceCancelPort)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing,System.Windows.Forms
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class LocalAiNative {
 [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr target);
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr target);
 [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr target,uint msg,IntPtr w,IntPtr l);
 [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr target,IntPtr dc,uint flags);
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr target,out Rect r);
 [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left,Top,Right,Bottom; }
}
"@
$root = Split-Path -Parent $PSScriptRoot
$exe = (Resolve-Path -LiteralPath (Join-Path $root $StudioExe)).Path
$profilePath = Join-Path $root '.qualification-local-ai'
if (Test-Path -LiteralPath $profilePath) { throw 'Qualification directory already exists.' }
New-Item $profilePath -ItemType Directory | Out-Null
$env:ODAI_STUDIO_QUALIFICATION = $profilePath
$types = [Windows.Automation.ControlType]
$tree = [Windows.Automation.TreeScope]::Descendants
$trueCondition = [Windows.Automation.Condition]::TrueCondition
$catalog = Get-Content -Encoding UTF8 (Join-Path $root 'Studio\Assets\interface.tsv') |
    ForEach-Object { ,($_ -split "`t") }
$p = $null
$parallel = $null
$owners = @()
$ollamaPort = 11434
$sharedPort = 0
$shared = $null
$originalToken = $env:ODAI_TOKEN

function Translate([string]$English, [int]$Column) {
    foreach ($row in $catalog) {
        if ($row[1] -eq $English) { return $row[$Column] }
    }
    throw "Missing catalog row: $English"
}
function Ready([int]$Column) {
    foreach ($row in $catalog) {
        if ($row[0] -ceq 'prête') { return (Translate 'API · {0}' $Column) -f $row[$Column] }
    }
    throw 'Missing API ready label.'
}
function Wait-For($Check, [string]$Description, [int]$Seconds = 20) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    do {
        $result = $null
        try { $result = & $Check } catch [System.Runtime.InteropServices.COMException] { }
        if ($result) { return $result }
        Start-Sleep -Milliseconds 120
    } while ($watch.Elapsed.TotalSeconds -lt $Seconds)
    throw "Not observed: $Description"
}
function All($Window) { $Window.FindAll($tree, $trueCondition) }
function Match($Window, $Name, $Type) {
    $byName = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, $Name)
    if (!$Type) { return $Window.FindFirst($tree, $byName) }
    $byType = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty, $Type)
    return $Window.FindFirst($tree, [Windows.Automation.AndCondition]::new($byName, $byType))
}
function Window($Process, $Name) {
    Wait-For {
        $windows = [Windows.Automation.AutomationElement]::RootElement.FindAll(
            [Windows.Automation.TreeScope]::Children, $trueCondition) | Where-Object { $_.Current.ProcessId -eq $Process.Id }
        foreach ($candidate in $windows) {
            if ($candidate.Current.Name -eq $Name) { return $candidate }
            $child = Match $candidate $Name $types::Window
            if ($child) { return $child }
        }
    } $Name
}
function Invoke-Button($Window, $Name) {
    $item = Wait-For { $b = Match $Window $Name $types::Button; if ($b -and $b.Current.IsEnabled) { $b } } $Name
    $item.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Open-Page($Process, [int]$Column) {
    $main = Window $Process 'OpenDarkAI Studio'
    Invoke-Button $main (Translate 'Settings' $Column)
    Invoke-Button $main (Translate 'Open local AI settings' $Column)
    foreach ($section in @('Installation and connection', 'Response test')) {
        $expand = Wait-For { Match $main (Translate $section $Column) $null } $section
        $expand.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    }
    return $main
}
function Launch([string]$Locale) {
    @{ Language = $Locale; Draft = $false } | ConvertTo-Json -Compress |
        Set-Content -Encoding ASCII (Join-Path $profilePath 'studio-options.json')
    $env:ODAI_PORT = if ($sharedPort) { $sharedPort } else { Free-Port }
    Start-Process -FilePath $exe -ArgumentList '--qualification-isolated' -PassThru
}
function Free-Port {
    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    $listener.Start()
    try { return $listener.LocalEndpoint.Port } finally { $listener.Stop() }
}
function Wait-Text($Window, $Text) {
    Wait-For { Match $Window $Text $types::Text } $Text
}
function Has-Tooltip($Window, $Process, $Name) {
    if ((Match $Window $Name $types::Text) -or (Match $Window $Name $types::ToolTip)) { return $true }
    $top = [Windows.Automation.AutomationElement]::RootElement.FindAll(
        [Windows.Automation.TreeScope]::Children, $trueCondition)
    foreach ($candidate in $top) {
        if ($candidate.Current.ProcessId -eq $Process.Id -and $candidate.Current.Name -eq $Name) { return $true }
    }
}
function Local-Secret($Window) {
    [void][LocalAiNative]::SetForegroundWindow([IntPtr]$Window.Current.NativeWindowHandle)
    $select = Match $Window (Translate 'Service to check' 0) $types::ComboBox
    $select.SetFocus()
    [Windows.Forms.SendKeys]::SendWait('{F4}{END}{ENTER}')
    [void](Wait-Text $Window (Translate 'Installation · not found' 0))
    'LM Studio installation not found in the inspected locations.'
    $tokenName = Translate 'LM Studio token (session)' 0
    $tokenField = Wait-For { Match $Window $tokenName $types::Edit } $tokenName
    $token = [Guid]::NewGuid().ToString('N')
    $tokenField.SetFocus()
    [Windows.Forms.SendKeys]::SendWait($token)
    $preferences = Join-Path $profilePath 'local-ai.json'
    $previous = (Get-Item -LiteralPath $preferences).LastWriteTimeUtc
    Invoke-Button $Window (Translate 'Save' 0)
    [void](Wait-For { (Get-Item -LiteralPath $preferences).LastWriteTimeUtc -gt $previous } 'New preferences write')
    $matches = Get-ChildItem -LiteralPath $profilePath -File -Recurse |
        Where-Object { $_.Extension -eq '.json' } | Select-String -Quiet -SimpleMatch $token
    if ($matches -contains $true) { throw 'Session token persisted in a qualification file.' }
    'Session token absent from preference and diagnostic files.'
}
function Close-Studio($Process, $Dialog, [int]$Column) {
    if ($Dialog.Current.Name -ne 'OpenDarkAI Studio') { Invoke-Button $Dialog (Translate 'Close' $Column) }
    if (!(Request-Stop $Process)) { throw 'Studio did not close normally.' }
}
function Request-Stop($Process) {
    foreach ($attempt in 1..5) {
        $Process.Refresh()
        if ($Process.HasExited) { return $true }
        $windows = [Windows.Automation.AutomationElement]::RootElement.FindAll(
            [Windows.Automation.TreeScope]::Children, $trueCondition) |
            Where-Object { $_.Current.ProcessId -eq $Process.Id }
        foreach ($candidate in $windows) {
            [void][LocalAiNative]::PostMessage([IntPtr]$candidate.Current.NativeWindowHandle, 0x10, [IntPtr]0, [IntPtr]0)
        }
        if ($Process.WaitForExit(2400)) { return $true }
    }
    return $false
}
function Save-Capture($Window, [string]$FileName = "Studio-IA-locale-150.png") {
    $handle = [IntPtr]$Window.Current.NativeWindowHandle
    $rect = New-Object LocalAiNative+Rect
    if (![LocalAiNative]::GetWindowRect($handle, [ref]$rect)) { throw 'Missing window rectangle.' }
    $bitmap = New-Object Drawing.Bitmap ($rect.Right - $rect.Left),($rect.Bottom - $rect.Top)
    try {
        $g = [Drawing.Graphics]::FromImage($bitmap)
        try {
            $dc = $g.GetHdc()
            try { if (![LocalAiNative]::PrintWindow($handle, $dc, 2)) { throw 'Capture failed.' } }
            finally { $g.ReleaseHdc($dc) }
        } finally { $g.Dispose() }
        $bitmap.Save((Join-Path $root $FileName), [Drawing.Imaging.ImageFormat]::Png)
    } finally { $bitmap.Dispose() }
}

try {
    '{"ReadingSize":22}' | Set-Content -Encoding ASCII (Join-Path $profilePath 'appearance.json')
    if ($StartStopped -or $CancelStart -or $AutoStart) { $ollamaPort = Free-Port }
    if ($SharedCore) {
        $sharedPort = Free-Port
        $env:ODAI_TOKEN = [Guid]::NewGuid().ToString('N') + [Guid]::NewGuid().ToString('N')
        $sharedInfo = [Diagnostics.ProcessStartInfo]::new((Join-Path (Split-Path -Parent $exe) 'OpenDarkAI.Core.exe'))
        $sharedInfo.UseShellExecute = $false
        $sharedInfo.RedirectStandardInput = $true
        $sharedInfo.CreateNoWindow = $true
        $sharedInfo.Arguments = '--stop-on-stdin'
        $sharedInfo.EnvironmentVariables['ODAI_PORT'] = "$sharedPort"
        $sharedInfo.EnvironmentVariables['ODAI_CLIENTS'] = @{ 'qualification' = $env:ODAI_TOKEN } | ConvertTo-Json -Compress
        $shared = [Diagnostics.Process]::Start($sharedInfo)
        $sharedUri = "http://127.0.0.1:$sharedPort/v1/instance"
        $sharedAuth = @{ Authorization = "Bearer $env:ODAI_TOKEN" }
        $instance = Wait-For {
            try { Invoke-RestMethod $sharedUri -Headers $sharedAuth -TimeoutSec 1 } catch { }
        } 'Shared Core'
    }
    @{ OllamaPath = 'Z:\fixture\ollama.exe'; OllamaAddress = "http://127.0.0.1:$ollamaPort/"; AutoStart = [bool]$AutoStart } |
        ConvertTo-Json -Compress | Set-Content -Encoding ASCII (Join-Path $profilePath 'local-ai.json')
    if ($PcAdviceCancelPort) {
        $hardwareCheck = Join-Path $profilePath 'chassis-check.exe'
        Add-Type -OutputType ConsoleApplication -OutputAssembly $hardwareCheck -TypeDefinition @"
using System;
using System.Reflection;
public static class ChassisCheck {
    public static void Main(string[] args) {
        var hardware = Assembly.LoadFrom(args[0]).GetType("Studio.PcHardware", true);
        var classify = hardware.GetMethod("Classify", BindingFlags.Static | BindingFlags.NonPublic);
        Check(classify, new[] { 10 }, "Portable");
        Check(classify, new[] { 3 }, "Fixe");
        Check(classify, new[] { 2 }, "Ind\u00e9termin\u00e9");
        Check(classify, new[] { 3, 10 }, "Ind\u00e9termin\u00e9");
        Console.WriteLine("Synthetic chassis codes: laptop, desktop, unknown and conflicting reports OK.");
    }
    private static void Check(MethodInfo classify, int[] codes, string expected) {
        if ((string)classify.Invoke(null, new object[] { codes }) != expected)
            throw new InvalidOperationException("Unexpected chassis classification.");
    }
}
"@
        $studioDll = [IO.Path]::ChangeExtension($exe, '.dll')
        $runtimeConfig = [IO.Path]::ChangeExtension($exe, '.runtimeconfig.json')
        & dotnet exec --runtimeconfig $runtimeConfig $hardwareCheck $studioDll
        if ($LASTEXITCODE -ne 0) { throw 'Synthetic chassis check failed.' }
        @{ ChatModel = 'fixture:1'; OllamaAddress = "http://127.0.0.1:$PcAdviceCancelPort/"; AutoStart = $false } |
            ConvertTo-Json -Compress | Set-Content -Encoding ASCII (Join-Path $profilePath 'local-ai.json')
        $p = Launch 'fr'
        $main = Window $p 'OpenDarkAI Studio'
        $title = Translate 'This model on my PC' 0
        [void](Wait-For { All $main | Where-Object { $_.Current.Name -like '*fixture:1*' } | Select-Object -First 1 } 'Witness model')
        Invoke-Button $main $title
        $card = Window $p $title
        Invoke-Button $card (Translate 'Test on this PC' 0)
        Invoke-Button $card (Translate 'Stop' 0)
        $interrupted = Translate 'Test interrupted' 0
        [void](Wait-For { All $card | Where-Object { $_.Current.Name.StartsWith($interrupted) } | Select-Object -First 1 } 'Interrupted Studio test')
        'Visible Stop interrupted a Studio test against the delayed Ollama witness.'
        Close-Studio $p $card 0
        $p = $null
        "Qualification profile bytes: $((Get-ChildItem -LiteralPath $profilePath -File -Recurse | Measure-Object Length -Sum).Sum)"
        return
    }
    if ($PcAdvice) {
        @{ ChatModel = 'qwen2.5:1.5b'; EmbeddingModel = 'qwen3-embedding:0.6b'; AutoStart = $false } |
            ConvertTo-Json -Compress | Set-Content -Encoding ASCII (Join-Path $profilePath 'local-ai.json')
        $languages = @('fr','en','de','es','it')
        for ($i = 0; $i -lt $languages.Count; $i++) {
            $p = Launch $languages[$i]
            $main = Window $p 'OpenDarkAI Studio'
            $title = Translate 'This model on my PC' $i
            $runName = Translate 'Test on this PC' $i
            [void](Wait-For { All $main | Where-Object { $_.Current.Name -like '*qwen2.5:1.5b*' } | Select-Object -First 1 } 'Selected lightweight model')
            $command = Match $main $title $types::Button
            if (!$command.Current.IsKeyboardFocusable) { throw 'PC advice command is not keyboard focusable.' }
            if ($i -eq 0) {
                try {
                    [void][LocalAiNative]::SetForegroundWindow([IntPtr]$main.Current.NativeWindowHandle)
                    $command.SetFocus()
                    [void](Wait-For { Has-Tooltip $main $p $title } 'PC advice focus tooltip' 5)
                    'PC advice keyboard focus tooltip observed.'
                } catch { "Keyboard tooltip: $($_.Exception.Message)" }
            }
            Invoke-Button $main $title
            $card = Window $p $title
            [void](Wait-Text $card (Translate 'No test run yet' $i))
            if ($i -eq 0) {
                "Windows DPI=$([LocalAiNative]::GetDpiForWindow([IntPtr]$card.Current.NativeWindowHandle)); reading size preference=22"
                $helpName = Translate 'Help · This model on my PC' 0
                Invoke-Button $card $helpName
                Invoke-Button (Window $p $helpName) (Translate 'Close' 0)
                $before = Invoke-RestMethod 'http://127.0.0.1:11434/api/ps' -TimeoutSec 4
                "Ollama residents before first test: $($before.models.name -join ', ')"
                for ($pass = 1; $pass -le 2; $pass++) {
                    Invoke-Button $card $runName
                    [void](Wait-Text $card (Translate 'Test finished' 0))
                    $timingTemplate = Translate 'First text · {0} ms · Total time · {1} ms' 0
                    $prefix = $timingTemplate.Split('{')[0]
                    $timingText = Wait-For { All $card | Where-Object { $_.Current.Name.StartsWith($prefix) } | Select-Object -First 1 } 'timing'
                    "Pass $pass : $($timingText.Current.Name)"
                }
                if ($Capture) { Save-Capture $card 'Studio-Ce-modele-sur-mon-PC.png' }
                $resize = $null
                if ($card.TryGetCurrentPattern([Windows.Automation.TransformPattern]::Pattern, [ref]$resize) -and $resize.Current.CanResize) {
                    $resize.Resize(690, 790)
                    [void](Wait-For { $b = Match $card (Translate 'Close' 0) $types::Button; if ($b -and !$b.Current.IsOffscreen) { $b } } 'Narrow card controls')
                    "Narrow card observed at $($card.Current.BoundingRectangle.Width) px."
                }
                $technical = Match $card (Translate 'Technical details' 0) $types::Button
                if (!$technical) { $technical = Match $card (Translate 'Technical details' 0) $null }
                if ($technical) {
                    $pattern = $null
                    if ($technical.TryGetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern, [ref]$pattern)) {
                        $pattern.Expand()
                    } elseif ($technical.TryGetCurrentPattern([Windows.Automation.TogglePattern]::Pattern, [ref]$pattern)) {
                        $pattern.Toggle()
                    }
                    $loadPrefix = (Translate 'Loading · {0} ms · Generation · {1} tokens/s' 0).Split('{')[0]
                    foreach ($item in (All $card)) {
                        if ($item.Current.Name.Contains($loadPrefix)) { "Technical details: $($item.Current.Name)"; break }
                    }
                }
            }
            Invoke-Button $card (Translate 'Close' $i)
            if ($i -eq 0) {
                $page = Open-Page $p 0
                Invoke-Button $page $title
                $card = Window $p $title
                [void](Wait-Text $card (Translate 'Test finished' 0))
                Invoke-Button $card (Translate 'Close' 0)
                "Same result reopened from Local AI settings."
                $entries = @(All $page | Where-Object { $_.Current.Name -eq $title -and $_.Current.ControlType -eq $types::Button })
                if ($entries.Count -ne 2) { throw 'Expected both model role entry points.' }
                $entries[1].GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
                $card = Window $p $title
                $historical = (Translate 'Previous result · conditions changed' 0)
                [void](Wait-For { All $card | Where-Object { $_.Current.Name -like "*$historical*" } | Select-Object -First 1 } 'Historical result on model change')
                $run = Match $card $runName $types::Button
                if ($run.Current.IsEnabled) { throw 'Conversation test available for an embeddings model.' }
                Invoke-Button $card (Translate 'Close' 0)
                'Embeddings entry point disables conversation tests and marks the earlier result as historical.'
                Invoke-Button $main (Translate 'Assistant' 0)
                $inputBox = Wait-For { Match $main (Translate 'Your text' 0) $types::Edit } 'Conversation editor'
                $inputBox.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('Reponds seulement par bonjour.')
                Invoke-Button $main (Translate 'Send' 0)
                [void](Wait-Text $main (Translate 'Response finished.' 0))
                'Normal conversation completed after the card closed.'

            }
            "Locale $($languages[$i]): window and keyboard-accessible command observed."
            if (!(Request-Stop $p)) { throw 'Studio did not close normally.' }
            $p = $null
        }
        $live = Invoke-RestMethod 'http://127.0.0.1:11434/api/version' -TimeoutSec 3
        "Ollama $($live.version) remains available after Studio closes."
        if ($SharedCore) {
            $after = Invoke-RestMethod $sharedUri -Headers $sharedAuth -TimeoutSec 3
            if ($after.instanceId -ne $instance.instanceId) { throw 'The shared Core instance changed.' }
            'Shared Core reused and still available after Studio closes.'
        }
        "Qualification profile bytes: $((Get-ChildItem -LiteralPath $profilePath -File -Recurse | Measure-Object Length -Sum).Sum)"
        return
    }
    if ($AutoStart) {
        $p = Launch 'fr'
        $owners = @($p.Id)
        $live = Wait-For {
            try { Invoke-RestMethod "http://127.0.0.1:$ollamaPort/api/version" -TimeoutSec 1 } catch { }
        } 'Opt-in automatic startup' 28
        "Ollama $($live.version) started automatically with the opt-in setting."
        if (!(Request-Stop $p)) { throw 'Studio did not close normally.' }
        $p = $null
        return
    }
    $locales = if ($StartStopped -or $CancelStart -or $SharedCore) { @('fr') } else { @('fr','en','de','es','it') }
    $locales = @($locales)
    for ($i = 0; $i -lt $locales.Count; $i++) {
        $p = Launch $locales[$i]
        $page = Open-Page $p $i
        $saveName = Translate 'Save' $i
        [void](Wait-For { $b = Match $page $saveName $types::Button; if ($b -and $b.Current.IsEnabled) { $b } } $saveName)
        if ($i -eq 0) {
            $dpi = [LocalAiNative]::GetDpiForWindow([IntPtr]$page.Current.NativeWindowHandle)
            "Windows DPI=$dpi; reading size preference=22"
            [void](Wait-Text $page (Translate 'Installation · invalid path, program found elsewhere' $i))
            $startName = Translate 'Start provider' $i
            $start = Match $page $startName $types::Button
            if ($CancelStart) {
                if (!$start.Current.IsEnabled) { throw 'Stopped provider could not be started.' }
                $owners = @($p.Id)
                $stop = Match $page (Translate 'Stop' 0) $types::Button
                $start.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
                $stop.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
                [void](Wait-Text $page (Translate 'Processing stopped.' 0))
                'Startup wait cancelled from Studio.'
                Close-Studio $p $page 0
                $p = $null
                return
            }
            if ($StartStopped -and !$start.Current.IsEnabled) { throw 'Stopped provider could not be started.' }
            if ($start.Current.IsEnabled) {
                if ($StartStopped) {
                    $parallel = Launch 'fr'
                    $second = Open-Page $parallel 0
                    [void](Wait-For { $b = Match $second $startName $types::Button; if ($b.Current.IsEnabled) { $b } } $startName)
                    $owners = @($p.Id, $parallel.Id)
                    $otherInvoker = (Match $second $startName $types::Button).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern)
                }
                $invoker = $start.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern)
                $invoker.Invoke()
                try { $invoker.Invoke() } catch [System.Management.Automation.MethodInvocationException] { }
                if ($StartStopped) {
                    try { $otherInvoker.Invoke() } catch [System.Management.Automation.MethodInvocationException] { }
                }
                'Start button invoked twice against stopped Ollama.'
            }
            $ready = Ready $i
            if ($StartStopped) {
                [void](Wait-For {
                    try { Invoke-RestMethod "http://127.0.0.1:$ollamaPort/api/version" -TimeoutSec 1 } catch { }
                } 'Started provider version')
                if (!(Match $page $ready $types::Text)) { Invoke-Button $page (Translate 'Test connection' $i) }
                if (!(Match $second $ready $types::Text)) { Invoke-Button $second (Translate 'Test connection' $i) }
                [void](Wait-Text $second $ready)
                $launched = @(Get-CimInstance Win32_Process -Filter "Name='ollama.exe'" |
                    Where-Object { $_.ParentProcessId -in $owners -and $_.CommandLine -match '\sserve$' })
                if ($launched.Count -ne 1) { throw "Expected one Studio-launched server, found $($launched.Count)." }
                'Exactly one Ollama server across double click and two Studio instances.'
                Close-Studio $parallel $second 0
                $parallel = $null
            }
            [void](Wait-Text $page $ready)
            [void](Wait-For { Match $page (Translate 'Test a response' $i) $types::Button } 'Accessible response test')
            Invoke-Button $page $saveName
            [void](Wait-For { ((Get-Content -Raw (Join-Path $profilePath 'local-ai.json')) | ConvertFrom-Json).ChatModel } 'Saved model')
            if ($Capture -and $dpi -eq 144) { Save-Capture $page }
            $testName = Translate 'Test connection' $i
            $test = Match $page $testName $types::Button
            if ($test.Current.IsKeyboardFocusable -and !$StartStopped -and !$SharedCore) {
                try {
                    [void][LocalAiNative]::SetForegroundWindow([IntPtr]$page.Current.NativeWindowHandle)
                    (Match $page (Translate 'Open official website' $i) $types::Button).SetFocus()
                    [Windows.Forms.SendKeys]::SendWait('{TAB}')
                    [void](Wait-For { [Windows.Automation.AutomationElement]::FocusedElement.Current.Name -eq $testName } 'Tab focus' 5)
                    [void](Wait-For { Has-Tooltip $page $p $testName } 'Keyboard focus tooltip' 5)
                    'Keyboard focus tooltip observed.'
                } catch {
                    "Keyboard focus tooltip verification: $($_.Exception.Message)"
                }
                $mouse = [Windows.Forms.Cursor]::Position
                try {
                    $responseName = Translate 'Test a response' $i
                    $bounds = (Match $page $responseName $types::Button).Current.BoundingRectangle
                    [Windows.Forms.Cursor]::Position = [Drawing.Point]::new(
                        [int]($bounds.X + $bounds.Width / 2), [int]($bounds.Y + $bounds.Height / 2))
                    [void](Wait-For { Has-Tooltip $page $p $responseName } 'Pointer tooltip' 5)
                    'Pointer tooltip observed.'
                } catch {
                    "Pointer tooltip verification: $($_.Exception.Message)"
                } finally { [Windows.Forms.Cursor]::Position = $mouse }
                Invoke-Button $page (Translate 'Test a response' $i)
                $responseText = 'test local réussi'
                [void](Wait-For { All $page | Where-Object {
                    $_.Current.ControlType -eq $types::Text -and $_.Current.Name -like "*$responseText*"
                } | Select-Object -First 1 } 'Fictional response through Studio' 47)
                'Fictional prompt answered through Studio.'
            }
            if ($SharedCore) {
                Local-Secret $page
                $helpName = Translate 'Help · Local AI' 0
                Invoke-Button $page $helpName
                $help = Window $p $helpName
                [void](Wait-For { All $help | Where-Object {
                    $_.Current.ControlType -eq $types::Text -and $_.Current.Name -like 'Revérifier recherche le programme*'
                } | Select-Object -First 1 } 'Help instructions')
                Invoke-Button $help (Translate 'Close' 0)
                'Contextual help opened and read.'
            }
        } else {
            $ready = Ready $i
            [void](Wait-Text $page $ready)
            $saved = Get-Content -Raw (Join-Path $profilePath 'local-ai.json') | ConvertFrom-Json
            if (!$saved.ChatModel -or !$saved.OllamaPath -or $saved.AutoStart) { throw 'Unexpected persisted preferences.' }
        }
        "Locale $($locales[$i]): dialog, accessible commands, ready API."
        Close-Studio $p $page $i
        $p = $null
    }
    $live = Invoke-RestMethod "http://127.0.0.1:$ollamaPort/api/version" -TimeoutSec 3
    "Ollama $($live.version) remains available after Studio closes."
    if ($SharedCore) {
        $after = Invoke-RestMethod $sharedUri -Headers $sharedAuth -TimeoutSec 3
        if ($after.instanceId -ne $instance.instanceId) { throw 'The shared Core instance changed.' }
        'Shared Core reused and still available after Studio closes.'
    }
    $tempBytes = (Get-ChildItem -LiteralPath $profilePath -File -Recurse | Measure-Object Length -Sum).Sum
    "Qualification profile bytes: $tempBytes"
} finally {
    if ($p -and !$p.HasExited) { [void](Request-Stop $p) }
    if ($parallel -and !$parallel.HasExited) { [void](Request-Stop $parallel) }
    if ($shared) {
        if (!$shared.HasExited) {
            $shared.StandardInput.WriteLine('stop')
            $shared.StandardInput.Flush()
            [void]$shared.WaitForExit(8000)
        }
        $shared.Dispose()
    }
    $env:ODAI_TOKEN = $originalToken
    if ($owners.Count -gt 0) {
        Get-CimInstance Win32_Process -Filter "Name='ollama.exe'" |
            Where-Object { $_.ParentProcessId -in $owners -and $_.CommandLine -match '\sserve$' } |
            ForEach-Object { Stop-Process -Id $_.ProcessId -ErrorAction SilentlyContinue }
    }
    if ((!$p -or $p.HasExited) -and (!$parallel -or $parallel.HasExited)) {
        $resolvedProfile = (Resolve-Path -LiteralPath $profilePath).Path
        if ($resolvedProfile -eq (Join-Path $root '.qualification-local-ai')) {
            Remove-Item -LiteralPath $resolvedProfile -Recurse -Force
        }
    }
}

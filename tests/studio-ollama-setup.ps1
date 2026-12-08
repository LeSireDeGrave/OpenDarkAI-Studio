param([switch]$Capture, [string]$OllamaExe)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class SetupNative {
 [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left,Top,Right,Bottom; }
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h,out Rect r);
 [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h,IntPtr dc,uint f);
}
"@
$root = Split-Path -Parent $PSScriptRoot
$scratch = Join-Path (Join-Path $root '.qualification-ollama') ([Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $scratch -Force | Out-Null
$types = [Windows.Automation.ControlType]
$any = [Windows.Automation.Condition]::TrueCondition
$descendants = [Windows.Automation.TreeScope]::Descendants
$desktop = [Windows.Automation.AutomationElement]::RootElement
$exe = Join-Path $root 'Release\OpenDarkAI.Studio.exe'
$test = $fixture = $emptyOllama = $null

function Wait-For($Check, $Description, [int]$Seconds = 16) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    do {
        try { $value = & $Check; if ($value) { return $value } }
        catch [Windows.Automation.ElementNotAvailableException] { }
        catch [Runtime.InteropServices.COMException] { if ($_.Exception.HResult -ne -2147467259) { throw } }
        Start-Sleep -Milliseconds 100
    } while ($clock.Elapsed.TotalSeconds -lt $Seconds)
    throw "Non observé : $Description"
}
function Free-Port {
    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    $listener.Start()
    try { return $listener.LocalEndpoint.Port } finally { $listener.Stop() }
}
function Window($Name) {
    Wait-For {
        $tops = $desktop.FindAll([Windows.Automation.TreeScope]::Children, $any) |
            Where-Object { $_.Current.ProcessId -eq $test.Id }
        foreach ($candidate in $tops) {
            if ($candidate.Current.Name -eq $Name) { return $candidate }
            $child = Find $candidate $Name $types::Window
            if ($child) { return $child }
        }
    } $Name
}
function Find($Window, $Name, $Type) {
    $Window.FindAll($descendants, $any) | Where-Object {
        $_.Current.Name -like $Name -and (!$Type -or $_.Current.ControlType -eq $Type) -and !$_.Current.IsOffscreen
    } | Select-Object -First 1
}
function Text($Window, $Name) {
    [void](Wait-For { Find $Window $Name $types::Text } $Name)
}
function Click($Window, $Name) {
    $item = Wait-For {
        $button = Find $Window $Name $types::Button
        if ($button -and $button.Current.IsEnabled) { $button }
    } $Name
    $item.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Choose($Window, $Name, $Choice) {
    $combo = Wait-For {
        $Window.FindAll($descendants, $any) | Where-Object {
            $_.Current.Name -eq $Name -and $_.Current.ControlType -eq $types::ComboBox -and $_.Current.IsEnabled
        } | Select-Object -First 1
    } $Name
    $popup = $combo.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern)
    $item = Wait-For {
        if ($popup.Current.ExpandCollapseState -ne [Windows.Automation.ExpandCollapseState]::Expanded) {
            $combo.SetFocus()
            $popup.Expand()
        }
        Find $Window $Choice $types::ListItem
    } $Choice
    $item.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    if ($popup.Current.ExpandCollapseState -eq [Windows.Automation.ExpandCollapseState]::Expanded) { $popup.Collapse() }
}
function Launch($Label, [int]$Port, $Language = 'fr') {
    $script:profile = Join-Path $scratch ('profile-' + $Label)
    New-Item -ItemType Directory -Path $profile -ErrorAction Stop | Out-Null
    @{ Language = $Language; Draft = $false } | ConvertTo-Json | Set-Content -Encoding ASCII "$profile\studio-options.json"
    @{ OllamaAddress = "http://127.0.0.1:$Port/"; AutoStart = $false } | ConvertTo-Json | Set-Content -Encoding ASCII "$profile\local-ai.json"
    $env:ODAI_PORT = Free-Port
    $env:ODAI_STUDIO_QUALIFICATION = $profile
    $script:test = Start-Process $exe -ArgumentList '--qualification-isolated' -PassThru
    return Window 'OpenDarkAI Studio'
}
function Stop-Studio {
    if (!$test -or $test.HasExited) { return }
    [void]$test.CloseMainWindow()
    if (!$test.WaitForExit(6500)) { $test.Kill(); $test.WaitForExit() }
}
function Save-Capture($Window, $Name) {
    $bounds = New-Object SetupNative+Rect
    $handle = [IntPtr]$Window.Current.NativeWindowHandle
    if (![SetupNative]::GetWindowRect($handle, [ref]$bounds)) { throw 'Fenêtre de capture indisponible.' }
    $image = New-Object Drawing.Bitmap ($bounds.Right - $bounds.Left), ($bounds.Bottom - $bounds.Top)
    try {
        $graphics = [Drawing.Graphics]::FromImage($image)
        try {
            $dc = $graphics.GetHdc()
            try { if (![SetupNative]::PrintWindow($handle, $dc, 2)) { throw 'Capture impossible.' } }
            finally { $graphics.ReleaseHdc($dc) }
        } finally { $graphics.Dispose() }
        $image.Save((Join-Path $root $Name), [Drawing.Imaging.ImageFormat]::Png)
    } finally { $image.Dispose() }
}

$port = Free-Port
$base = "http://127.0.0.1:$port"
$fixture = Start-Process (Get-Command python.exe).Source -ArgumentList "-B `"$root\tests\studio-ollama-setup-fixture.py`" $port" -WindowStyle Hidden -PassThru
function Witness { Invoke-RestMethod "$base/fixture/state" -TimeoutSec 2 }
function Mode($Mode) {
    Invoke-RestMethod "$base/fixture/mode" -Method Post -ContentType 'application/json' -Body (@{mode = $Mode} | ConvertTo-Json) | Out-Null
}
function Confirm-Download($Wizard) {
    Click $Wizard 'Télécharger et utiliser'
    $confirmation = Window 'Confirmer le téléchargement'
    Click $confirmation 'Confirmer le téléchargement'
}
try {
    [void](Wait-For { try { Witness } catch { $false } } 'service témoin')
    $main = Launch 'witness' $port
    Click $main 'IA locale'
    Text $main 'Inventaire vide.*'
    Click $main 'Configurer les modèles Ollama'
    $wizard = Window 'Assistant de première configuration'
    Text $wizard 'RAM disponible*'
    Choose $wizard 'Modèle conversationnel' 'qwen2.5:1.5b · *'
    Choose $wizard 'Modèle de correction' 'qwen2.5:3b · *'
    Choose $wizard 'Modèle de recherche documentaire' 'qwen3-embedding:0.6b · *'
    if ($Capture) { Save-Capture $wizard 'Studio-IA-locale-Configuration.png' }
    Click $wizard 'Télécharger et utiliser'
    $confirmation = Window 'Confirmer le téléchargement'
    if (@((Witness).pulls).Count -ne 0) { throw 'Téléchargement avant confirmation.' }
    Click $confirmation 'Revenir aux choix'
    if (@((Witness).pulls).Count -ne 0) { throw 'Téléchargement malgré le retour aux choix.' }
    'Retour aux choix sans demande de téléchargement.'

    Mode 'cancel'
    Confirm-Download $wizard
    Text $wizard '*Bloc en cours*'
    Click $wizard 'Arrêter'
    Text $wizard 'Téléchargement interrompu.*'
    if (@((Witness).installed).Count -ne 0) { throw 'Inventaire modifié après annulation.' }
    'Progression reçue puis téléchargement témoin annulé.'
    Mode 'error'
    Confirm-Download $wizard
    Text $wizard 'Ollama signale un espace disque insuffisant.'
    Mode 'incomplete'
    Confirm-Download $wizard
    Text $wizard 'Le flux de téléchargement a été interrompu.*'
    Mode 'success'
    Confirm-Download $wizard
    Text $wizard 'Installation terminée.*'
    $settings = Get-Content -Raw "$profile\local-ai.json" | ConvertFrom-Json
    if ($settings.ChatModel -ne 'qwen2.5:1.5b' -or $settings.CorrectionModel -ne 'qwen2.5:3b' -or
        $settings.EmbeddingModel -ne 'qwen3-embedding:0.6b' -or @((Witness).installed).Count -ne 3) {
        throw "Les trois rôles vérifiés n’ont pas été enregistrés."
    }
    Click $wizard 'Fermer'
    Text $main 'Modèles · 3 détecté(s)'
    Click $main 'Assistant'
    $edit = Wait-For { Find $main 'Votre texte' $types::Edit } 'saisie Assistant'
    $edit.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('Phrase fictive pour la correction.')
    Click $main 'Corriger'
    Text $main 'Proposition à relire.*'
    $request = (Witness).chat[-1]
    if ($request.model -ne 'qwen2.5:3b' -or $request.temperature -ne 0) { throw 'Routage ou température de correction incorrect.' }
    'Témoin : consentement, retour aux choix, progression, annulation, erreur disque, flux incomplet, installation et correction dédiée vérifiés.'
    Stop-Studio

    $unreachable = Launch 'stopped' (Free-Port)
    Click $unreachable 'IA locale'
    Text $unreachable "Démarrez Ollama pour lire l’inventaire de modèles."
    [void](Wait-For { Find $unreachable 'Démarrer le fournisseur' $types::Button } 'commande de démarrage')
    if (Find $unreachable 'Configurer les modèles Ollama' $types::Button) { throw 'Configuration visible avec serveur inaccessible.' }
    Stop-Studio
    'Connexion refusée : démarrage proposé avant la configuration.'

    if ($OllamaExe) {
        $installed = Invoke-RestMethod 'http://127.0.0.1:11434/api/tags' -TimeoutSec 5
        if ($installed.models.Count -gt 0) {
            $main = Launch 'real-present' 11434
            Click $main 'IA locale'
            Text $main 'Modèles · * détecté(s)'
            if (Find $main 'Inventaire vide.*' $types::Text) { throw 'Assistant de première configuration proposé pour un inventaire renseigné.' }
            Click $main 'Configurer les modèles Ollama'
            $wizard = Window 'Configuration des modèles Ollama'
            Text $wizard '*installé*'
            Click $wizard 'Fermer'
            Stop-Studio
            "Ollama réel : modèles présents détectés ($($installed.models.name -join ', '))."
        }
        $emptyStore = Join-Path $scratch 'empty-ollama-store'
        New-Item -ItemType Directory -Path $emptyStore -ErrorAction Stop | Out-Null
        $emptyPort = Free-Port
        $start = [Diagnostics.ProcessStartInfo]::new($OllamaExe, 'serve')
        $start.UseShellExecute = $false
        $start.CreateNoWindow = $true
        $start.EnvironmentVariables['OLLAMA_HOST'] = "127.0.0.1:$emptyPort"
        $start.EnvironmentVariables['OLLAMA_MODELS'] = $emptyStore
        $start.EnvironmentVariables['OLLAMA_NO_CLOUD'] = '1'
        $emptyOllama = [Diagnostics.Process]::Start($start)
        [void](Wait-For {
            try { (Invoke-RestMethod "http://127.0.0.1:$emptyPort/api/tags" -TimeoutSec 1).models.Count -eq 0 } catch { $false }
        } 'inventaire vide de la seconde instance Ollama')
        $main = Launch 'real-empty' $emptyPort
        Click $main 'IA locale'
        Text $main 'Inventaire vide.*'
        Click $main 'Configurer les modèles Ollama'
        $wizard = Window 'Assistant de première configuration'
        Text $wizard 'RAM disponible*'
        Click $wizard 'Fermer'
        Stop-Studio
        'Ollama réel : proposition de première configuration sur une instance isolée et vide, sans téléchargement.'
    }

    foreach ($locale in @(@('en','Local AI','Set up Ollama models','Ollama model setup','Close'),
        @('de','Lokale KI','Ollama-Modelle konfigurieren','Ollama-Modelle einrichten','Schließen'),
        @('es','IA local','Configurar modelos de Ollama','Configuración de modelos de Ollama','Cerrar'),
        @('it','IA locale','Configura i modelli Ollama','Configurazione dei modelli Ollama','Chiudi'))) {
        $main = Launch $locale[0] $port $locale[0]
        Click $main $locale[1]
        Click $main $locale[2]
        $wizard = Window $locale[3]
        Click $wizard $locale[4]
        Stop-Studio
    }
    'Guide accessible dans les cinq langues.'
} finally {
    Stop-Studio
    foreach ($process in @($fixture, $emptyOllama)) {
        if ($process -and !$process.HasExited) { $process.Kill(); $process.WaitForExit() }
    }
}

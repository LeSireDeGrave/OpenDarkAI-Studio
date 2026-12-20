param(
    [switch]$Capture, [switch]$RulesOnly, [string]$ReleasePath,
    [string]$CaptureName = 'Studio-Synthese-Qualite-Valmont.png', [string]$CaptureCase = 'valmont'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$scratch = Join-Path (Join-Path $root '.qualification-synthese-qualite') ([Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $scratch -Force | Out-Null
$release = if ($ReleasePath) { (Resolve-Path -LiteralPath $ReleasePath).Path } else { Join-Path $root 'Release' }

if ($RulesOnly) {
    $probe = Join-Path $scratch 'SummaryFidelityCheck.exe'
    Add-Type -OutputAssembly $probe -OutputType ConsoleApplication -TypeDefinition @"
using System;
using System.Reflection;
using System.Threading;

public static class SummaryFidelityCheck
{
    private static MethodInfo passages;
    private static MethodInfo review;
    private static MethodInfo required;
    private static MethodInfo incomplete;
    private static int cases;

    public static int Main(string[] args)
    {
        try { Run(args); return 0; }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    private static void Run(string[] args)
    {
        var studio = Assembly.LoadFrom(args[0]);
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        passages = studio.GetType("Studio.Summary", true).GetMethod("Passages", flags);
        review = studio.GetType("Studio.SummaryFidelity", true).GetMethod("Review", flags);
        required = studio.GetType("Studio.SummaryFidelity", true).GetMethod("RequiredPassages", flags);
        incomplete = studio.GetType("Studio.SummaryFidelity", true).GetMethod("IsIncomplete", flags);
        const string budget = "Le budget de Valmont atteint 420 000 €, soit une hausse de 20 %. Le document est en ligne.";
        Check("positive", budget, "Le budget de Valmont est de 420 000 € (+20 %).", true);
        Check("wrong amount", budget, "Le budget de Valmont est de 425 000 € (+20 %).", false);
        Check("wrong unit", budget, "Le budget de Valmont est de 420 000 dollars (+20 %).", false);
        Check("wrong name", budget, "Le budget de Rivière est de 420 000 € (+20 %).", false);
        Check("wrong direction", budget, "Le budget de Valmont chute de 20 % à 420 000 €.", false);
        Check("invented period", budget, "Le budget de Valmont est de 420 000 € (+20 % sur l’année précédente).", false);
        Check("wrong deadline", "Le dossier est attendu le 11 février 2027. Une notice existe.",
            "Le dossier est attendu le 12 février 2027.", false);
        Check("wrong relation", "Les archives ont reçu 14 000 visiteurs en 2025 et 17 200 visiteurs en 2026.",
            "Les archives ont reçu 17 200 visiteurs en 2025 et 14 000 visiteurs en 2026.", false);
        Check("dropped condition", "Le projet de 2027 dépend d’une subvention.",
            "Le projet de 2027 bénéficie d’une subvention.", false);
        Check("reversed condition", "Le projet peut être lancé si la subvention est accordée.",
            "La subvention est accordée si le projet est lancé.", false);
        Check("dropped negation", "Le centre n’a pas acheté de minibus.",
            "Le centre a acheté un minibus.", false);
        Check("verbatim", budget, "Le budget de Valmont atteint 420 000 €, soit une hausse de 20 %.", false);
        Check("considered to planned", "L’extension envisagée pour 2027 reste subordonnée à une subvention.",
            "L’extension prévue pour 2027 reste subordonnée à une subvention.", false, "Nuance");
        Check("considered to approved", "Le conseil envisage l'extension du centre.",
            "Le conseil approuve l'extension du centre.", false);
        Check("planned to approved", "Le conseil prévoit la rénovation du centre.",
            "Le conseil a approuvé la rénovation du centre.", false);
        Check("approved to completed", "La rénovation du centre est approuvée.",
            "La rénovation du centre est réalisée.", false);
        Check("correct stages", "Le conseil envisage l'extension du centre, mais le conseil approuve la rénovation du centre. Le rapport est publié.",
            "Le conseil approuve la rénovation du centre, mais le conseil envisage l'extension du centre.", true);
        Check("swapped stages", "Le conseil envisage l'extension du centre, mais le conseil approuve la rénovation du centre.",
            "Le conseil approuve l'extension du centre, mais le conseil envisage la rénovation du centre.", false, "Nuance");
        Check("may to must", "Les associations peuvent transmettre leur formulaire.",
            "Les associations doivent transmettre leur formulaire.", false);
        Check("recommended to permitted", "La mairie recommande une attestation d'assurance.",
            "La mairie peut demander une attestation d'assurance.", false);
        Check("advice preserved", "La mairie recommande une attestation d'assurance.",
            "Une attestation d'assurance est recommandée par la mairie.", true);
        Check("condition unknown to met", "La condition de financement est en attente.",
            "La condition de financement est remplie.", false, "Nuance");
        Check("condition unknown to unmet", "La condition de financement est en attente.",
            "La condition de financement est non remplie.", false);
        Check("condition unmet to met", "La condition de financement est non remplie.",
            "La condition de financement est remplie.", false);
        Check("condition direction", "Le centre ouvre seulement si le conseil accorde la subvention.",
            "Le centre ouvre sauf si le conseil accorde la subvention.", false);
        Check("condition objects swapped", "Le centre renouvellera le matériel si le budget est confirmé. La cantine ouvrira si le conseil vote la subvention.",
            "Le centre renouvellera le matériel si le conseil vote la subvention. La cantine ouvrira si le budget est confirmé.", false);
        Check("guard polarity reversed", "Le centre remplace les équipements si le contrôle ne confirme pas leur conformité.",
            "Le centre remplace les équipements si le contrôle confirme leur conformité.", false);
        Check("condition still hypothetical", "Si la subvention est accordée, la médiathèque peut ouvrir.",
            "La médiathèque peut ouvrir si la subvention est accordée.", true);
        Check("condition stage", "La médiathèque peut ouvrir si la subvention est approuvée.",
            "La médiathèque peut ouvrir si la subvention est versée.", false, "Nuance");
        Check("new prerequisite", "Si une pièce manque, le dossier ne sera examiné que si l'association la fournit dans un délai de 10 jours.",
            "Si une pièce manquante est signalée, le dossier ne sera examiné que si l'association la fournit dans un délai de 10 jours.", false, "Nuance");
        Check("shared subject", "Le projet de rénovation est prévu mais n'a pas été approuvé. Le bilan est publié.",
            "Le projet de rénovation est prévu mais n'a pas été approuvé.", true, null, true);
        Check("hypothesis to assertion", "Selon une hypothèse, le centre ouvre en 2027.",
            "Le centre ouvre en 2027.", false, "Nuance");
        Check("forecast to assertion", "La fréquentation devrait atteindre 10 000 visiteurs.",
            "La fréquentation atteint 10 000 visiteurs.", false, "Nuance");
        Check("partial to total", "Les agents ne sont pas tous disponibles pour l'accueil.",
            "Aucun agent n'est disponible pour l'accueil.", false, "Nuance");
        Check("not yet to never", "Le conseil n'a pas encore approuvé le projet de rénovation.",
            "Le conseil n'a jamais approuvé le projet de rénovation.", false, "Nuance");
        Check("same partial negation", "Les agents ne sont pas tous disponibles pour l'accueil. Le bilan est publié.",
            "Pour l'accueil, les agents ne sont pas tous disponibles.", true);
        Check("elided feminine", "L’extension envisagée pour 2027 reste subordonnée à une subvention.",
            "L’extension prévu pour 2027 reste subordonnée à une subvention.", false, "Grammar");
        Check("feminine agreement retained", "L’extension envisagée pour 2027 reste subordonnée à une subvention. Le bilan est publié.",
            "L’extension envisagée pour 2027 reste conditionnée à une subvention.", true);
        Check("plural agreement", "Les projets prévus pour 2027 restent conditionnés à une subvention.",
            "Les projets prévu pour 2027 restent conditionnés à une subvention.", false, "Grammar");
        Check("missing conditional verb", "Si une pièce manque, le dossier ne sera examiné que si l'association la fournit dans un délai de 10 jours.",
            "Si une pièce manquante, le dossier ne sera examiné que si l'association la fournit dans un délai de 10 jours.", false, "Grammar");
        Check("conditional syntax retained", "Si une pièce manque, le dossier ne sera examiné que si l'association la fournit dans un délai de 10 jours.",
            "Si une pièce manque, le dossier ne sera examiné que si l'association la fournit dans un délai de 10 jours.", true, null, true);
        const string electrical = "L'armoire du laboratoire Atlas est réglée à 24 V.";
        Check("voltage to current", electrical, electrical.Replace("24 V", "24 A"), false, "Values", true);
        Check("voltage attached to different object", electrical,
            "La température dans l'armoire du laboratoire Atlas est réglée à 24 V.", false, "Relations", true);
        Check("exact voltage conversion", electrical, electrical.Replace("24 V", "0,024 kV"), true);
        Check("inexact voltage conversion", electrical, electrical.Replace("24 V", "0,025 kV"), false, "Values");
        Check("voltage polarity preserved", electrical.Replace("24 V", "−24 V"), electrical, false, "Values");
        Check("voltage tolerance preserved", electrical.Replace("24 V", "±24 V"), electrical, false, "Values");
        Check("single-letter spelling", electrical, electrical.Replace("24 V", "24 volts"), true);
        Check("case-sensitive SI prefix", "Le relais consomme 1 mW.", "Le relais consomme 1 MW.", false, "Values");
        Check("power to energy", "Le chauffage consomme 24 W.", "Le chauffage consomme 24 Wh.", false, "Values");
        Check("energy to charge", "La batterie stocke 24 Wh.", "La batterie stocke 24 Ah.", false, "Values");
        Check("kilowatt to kilowatt-hour", "Le chauffage consomme 2 kW.", "Le chauffage consomme 2 kWh.", false, "Values");
        Check("exact energy conversion", "La batterie stocke 2 kWh.", "La batterie stocke 2 000 Wh.", true);
        Check("exact charge conversion", "La batterie stocke 2 Ah.", "La batterie stocke 2 000 mAh.", true);
        Check("compound unit cannot lose denominator", "Le panneau reçoit 24 W/m².", "Le panneau reçoit 24 W.", false, "Values");
        Check("area cannot become length", "La réservation couvre 24 m².", "La réservation couvre 24 m.", false, "Values");
        Check("opaque symbols do not collapse to bare values", "La puissance apparente est de 24 VA.",
            "La puissance apparente est de 24 var.", false, "Values");
        Check("distinct voltages swapped between objects",
            "Le capteur principal fonctionne à 24 V et le capteur secondaire fonctionne à 12 V.",
            "Le capteur principal fonctionne à 12 V et le capteur secondaire fonctionne à 24 V.", false, "Relations");
        Check("distinct voltages tied to correct objects",
            "Le capteur principal fonctionne à 24 V et le capteur secondaire fonctionne à 12 V.",
            "Le capteur secondaire fonctionne à 12 V et le capteur principal fonctionne à 24 V.", true);
        Check("amounts swapped between voltage and current",
            "Le capteur fonctionne à 24 V et le relais supporte 12 A.",
            "Le capteur fonctionne à 12 V et le relais supporte 24 A.", false, "Values");
        Check("identical physical value still binds to object",
            "Le capteur fonctionne à 24 V et le relais supporte 24 A.",
            "Le capteur fonctionne à 24 A et le relais supporte 24 V.", false, "Relations");

        Check("pending check omitted", "Le technicien remet son rapport. Ce contrôle reste à effectuer.",
            "Le technicien remet son rapport.", false, "Nuance");
        Check("pending check preserved", "Le technicien remet son rapport. Ce contrôle reste à effectuer.",
            "Le technicien remet son rapport. Ce contrôle reste à faire.", true);
        Check("pending check presented as done", "Le technicien remet son rapport. Ce contrôle reste à effectuer.",
            "Le technicien remet son rapport. Ce contrôle est effectué.", false, "Nuance");
        Check("pending action changed", "Le technicien remet son rapport. Ce contrôle reste à effectuer.",
            "Le technicien remet son rapport. Ce contrôle reste à confirmer.", false);
        Check("pending claims omitted", "Le comité a accepté 21 demandes. Les autres demandes restent à instruire.",
            "Le comité a accepté 21 demandes.", false, "Nuance");
        Check("restricted accounting broadened", "Le réseau ne comptabilise pas les dons dans ce budget.",
            "Les dons ne sont pas comptabilisés.", false, "Relations");
        Check("restricted procedure broadened",
            "Les renseignements recueillis alimentent le travail des équipes sans modifier leurs procédures de commande.",
            "Les renseignements alimentent les équipes sans modifier leurs procédures.", false, "Relations");
        Check("main clause can be rewritten with its negative qualifier intact",
            "Les renseignements recueillis alimentent le travail des équipes sans modifier leurs procédures de commande. Le bilan est publié.",
            "Les renseignements recueillis sont utilisés pour le travail des équipes sans modifier leurs procédures de commande.", true);
        Check("channel-specific prohibition broadened", "Le dépôt par courriel n'est pas admis.",
            "Le dépôt n'est pas admis.", false);
        Check("obligation loses its context", "Les prestataires doivent transmettre une attestation avant toute intervention sur la toiture.",
            "Les prestataires doivent transmettre une attestation avant toute intervention.", false);
        Check("fronted partial negation changed to total",
            "Toutes les dépenses de transport ne sont pas remboursées.", "Les dépenses de transport ne sont pas remboursées.", false, "Nuance");
        Check("access information omitted", "La salle de répétition est restée ouverte avec un accès par la cour. Le bilan est publié.",
            "Le bilan est publié.", false, "Relations", true);
        Check("narrative outcome omitted",
            "Une écolière est revenue chercher le carnet. La gardienne lui a rendu le carnet après cette vérification.",
            "Une écolière est revenue chercher le carnet.", false, "Relations", true);
        CheckCoverage("coverage of pending control", "Le technicien remet son rapport. Ce contrôle reste à effectuer.", 2);
        CheckCoverage("narrative event and antecedent",
            "Nora a confié le carnet à la gardienne du jardin. Le lendemain, une écolière est revenue le chercher. Elle en a décrit la couverture. La gardienne lui a rendu le carnet après cette vérification.", 4);
        CheckCoverage("standalone operational fact", "La salle de répétition est restée ouverte avec un accès par la cour.", 1);

        const string fullRange = "Le portail de Marivelle acceptera les dossiers entre le 3 mars 2028 et le 6 avril 2028.";
        Check("shared interval year at end", fullRange, fullRange.Replace("3 mars 2028", "3 mars"), true);
        Check("shared interval year at beginning", fullRange, fullRange.Replace("6 avril 2028", "6 avril"), true);
        Check("explicit and short interval forms", fullRange.Replace("3 mars 2028", "3 mars"), fullRange, true);
        Check("already explicit calendar boundaries", fullRange,
            "Le portail de Marivelle acceptera les dossiers du 03 mars au 06 avril 2028.", true);
        Check("changed first year", fullRange, fullRange.Replace("3 mars 2028", "3 mars 2027"), false, "Values");
        Check("changed last day", fullRange, fullRange.Replace("6 avril 2028", "7 avril 2028"), false, "Values");
        Check("reversed endpoints", fullRange,
            fullRange.Replace("3 mars 2028 et le 6 avril 2028", "6 avril 2028 et le 3 mars 2028"), false, "Values");
        Check("month rollover with omitted year stays ambiguous",
            "Le portail sera ouvert du 20 décembre au 4 janvier 2028.",
            "Le portail sera ouvert du 20 décembre 2027 au 4 janvier 2028.", false, "Values");
        Check("month rollover in original wording stays intact",
            "Le portail sera ouvert du 20 décembre au 4 janvier 2028.",
            "Le portail sera ouvert du 20 décembre au 4 janvier 2028.", true, null, true);
        Check("leap day with proven shared year", "La campagne se tient du 29 février 2028 au 3 mars 2028.",
            "La campagne se tient du 29 février au 3 mars 2028.", true);
        Check("shared month and year", "La campagne se tient du 3 avril 2028 au 6 avril 2028.",
            "La campagne se tient du 3 au 6 avril 2028.", true);
        Check("missing month across a month boundary stays ambiguous", "La campagne se tient du 28 au 6 avril 2028.",
            "La campagne se tient du 28 mars au 6 avril 2028.", false, "Values");
        Check("unrelated calendar dates cannot share a year", "Le registre mentionne les dates 3 mars 2028 et 6 avril 2028.",
            "Le registre mentionne les dates 3 mars et 6 avril 2028.", false, "Values");
        Console.WriteLine("Fidélité, unités, couverture, dates et syntaxe : " + cases + " cas vérifiés.");
    }

    static void Check(string name, string source, string text, bool expected, string expectedVerdict = null, bool allowVerbatim = false)
    {
        var sentences = passages.Invoke(null, new object[] { source, CancellationToken.None, 0 });
        var args = new object[] { text, sentences, CancellationToken.None, null, allowVerbatim, "fr" };
        var verdict = review.Invoke(null, args).ToString();
        if ((verdict == "None") != expected || (expectedVerdict != null && verdict != expectedVerdict))
            throw new InvalidOperationException(name + ": " + verdict);
        cases++;
    }

    static void CheckCoverage(string name, string source, int expected)
    {
        var sentences = passages.Invoke(null, new object[] { source, CancellationToken.None, 0 });
        var mandatory = (Array)required.Invoke(null, new object[] { sentences, CancellationToken.None });
        var selected = Array.CreateInstance(mandatory.GetType().GetElementType(), expected - 1);
        Array.Copy(mandatory, selected, selected.Length);
        if (mandatory.Length != expected ||
            !(bool)incomplete.Invoke(null, new object[] { source.Length, source.Length, mandatory, selected }) ||
            !(bool)incomplete.Invoke(null, new object[] { source.Length - 1, source.Length, mandatory, mandatory }) ||
            (bool)incomplete.Invoke(null, new object[] { source.Length, source.Length, mandatory, mandatory }))
            throw new InvalidOperationException(name + ": " + mandatory.Length + " faits indispensables");
        cases++;
    }
}
"@
    & dotnet exec --runtimeconfig (Join-Path $release 'OpenDarkAI.Studio.runtimeconfig.json') $probe (Join-Path $release 'OpenDarkAI.Studio.dll')
    if ($LASTEXITCODE -ne 0) { throw 'Échec du contrôle de fidélité.' }
    return
}

Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class SummaryQualityWindow {
 [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left,Top,Right,Bottom; }
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h,out Rect r);
 [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h,IntPtr dc,uint f);
}
"@
$types = [Windows.Automation.ControlType]
$any = [Windows.Automation.Condition]::TrueCondition
$desktop = [Windows.Automation.AutomationElement]::RootElement
$tree = [Windows.Automation.TreeScope]::Descendants
$profile = Join-Path $scratch 'profile'
New-Item -ItemType Directory -Path $profile | Out-Null
'{"Language":"fr","Draft":false}' | Set-Content -Encoding ASCII "$profile\studio-options.json"
'{"ReadingSize":22,"ActionLabels":true}' | Set-Content -Encoding ASCII "$profile\appearance.json"
'{"ChatModel":"qwen2.5:1.5b","AutoStart":false}' | Set-Content -Encoding ASCII "$profile\local-ai.json"
$env:ODAI_STUDIO_QUALIFICATION = $profile
$listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
$listener.Start()
try { $env:ODAI_PORT = $listener.LocalEndpoint.Port } finally { $listener.Stop() }
$studio = Start-Process (Join-Path $release 'OpenDarkAI.Studio.exe') -ArgumentList '--qualification-isolated' -PassThru

function Wait-For($Check, $Description, [int]$Seconds = 20) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    do {
        try { $item = & $Check; if ($item) { return $item } }
        catch [Windows.Automation.ElementNotAvailableException] { }
        catch [Runtime.InteropServices.COMException] { if ($_.Exception.HResult -ne -2147467259) { throw } }
        Start-Sleep -Milliseconds 100
    } while ($clock.Elapsed.TotalSeconds -lt $Seconds)
    throw "Non observé : $Description"
}
function Find($Window, $Name, $Type) {
    $Window.FindAll($tree, $any) | Where-Object { $_.Current.Name -like $Name -and (!$Type -or $_.Current.ControlType -eq $Type) } |
        Select-Object -First 1
}
function Click($Window, $Name) {
    $target = Wait-For {
        $button = Find $Window $Name $types::Button
        if ($button -and $button.Current.IsEnabled) { $button }
    } $Name
    $target.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Edit($Window, $Name) {
    $target = Wait-For { Find $Window $Name $types::Edit } $Name
    $target.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
}
function Get-Window($Name) {
    Wait-For {
        $tops = $desktop.FindAll([Windows.Automation.TreeScope]::Children, $any) | Where-Object { $_.Current.ProcessId -eq $studio.Id }
        foreach ($candidate in $tops) {
            if ($candidate.Current.Name -eq $Name) { return $candidate }
            $child = Find $candidate $Name $types::Window
            if ($child) { return $child }
        }
    } $Name
}
function Capture($Window) {
    $handle = [IntPtr]$Window.Current.NativeWindowHandle
    $rect = New-Object SummaryQualityWindow+Rect
    if (![SummaryQualityWindow]::GetWindowRect($handle, [ref]$rect)) { throw 'Fenêtre de capture indisponible.' }
    $image = New-Object Drawing.Bitmap ($rect.Right - $rect.Left), ($rect.Bottom - $rect.Top)
    try {
        $graphics = [Drawing.Graphics]::FromImage($image)
        try {
            $dc = $graphics.GetHdc()
            try { if (![SummaryQualityWindow]::PrintWindow($handle, $dc, 2)) { throw 'Capture impossible.' } }
            finally { $graphics.ReleaseHdc($dc) }
        } finally { $graphics.Dispose() }
        $image.Save((Join-Path $root $CaptureName), [Drawing.Imaging.ImageFormat]::Png)
    } finally { $image.Dispose() }
}
try {
    $main = Get-Window 'OpenDarkAI Studio'
    [void](Wait-For { Find $main 'Ce modèle ne propose pas de Thinking.' $types::Text } 'qwen2.5:1.5b')
    $corpus = Get-Content -Raw -Encoding UTF8 (Join-Path $PSScriptRoot 'studio-summary-quality.json') | ConvertFrom-Json
    foreach ($case in $corpus) {
        $source = if ($case.sections) { $case.sections -join "`n`n" } else { $case.source }
        # A new conversation gives each reading its own result and avoids a stale completion status.
        Click $main 'Nouvelle conversation'
        [void](Wait-For { if ((Edit $main 'Votre texte').Current.Value.Length -eq 0) { $true } } 'nouvelle saisie')
        (Edit $main 'Votre texte').SetValue($source)
        $clock = [Diagnostics.Stopwatch]::StartNew()
        Click $main 'Synthèse'
        [void](Wait-For { Find $main 'Synthèse prête.' $types::Text } $case.id 135)
        $clock.Stop()
        $value = (Edit $main 'Réponse ou proposition').Current.Value
        if ([string]::IsNullOrWhiteSpace($value) -or $value -match 'UTF-16' -or
            (Edit $main 'Votre texte').Current.Value.Replace("`r`n", "`n") -cne $source) {
            throw "Panneau ou original incorrect pour $($case.id)."
        }
        $written = Find $main 'Rédigé avec Ollama*' $types::Text
        $kind = if (Find $main 'Résumé rédigé et extraits signalés' $types::Text) { 'Résumé rédigé et extraits signalés' }
            elseif ($written) { 'Résumé rédigé' } else { 'Synthèse fidèle' }
        $message = if ($written) { $written.Current.Name } else {
            (Find $main 'Extraits sélectionnés*Synthèse fidèle affichée.*' $types::Text).Current.Name
        }
        if (!$message -or !(Find $main $kind $types::Text)) { throw 'Mode mal identifié.' }
        $sourcePanel = (Find $main 'Sources et passages exacts' $null).GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern)
        if ($sourcePanel.Current.ExpandCollapseState -ne [Windows.Automation.ExpandCollapseState]::Collapsed) { throw 'Sources ouvertes par défaut.' }
        if ($Capture -and $case.id -eq $CaptureCase) { Capture $main }
        $sourcePanel.Expand()
        $references = Wait-For { Find $main 'Références de synthèse' $types::List } 'liste de références'
        $first = Wait-For {
            $references.FindAll($tree, $any) |
                Where-Object { $_.Current.ControlType -eq $types::ListItem } | Select-Object -First 1
        } 'premier passage source'
        $first.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
        Click $main 'Ouvrir le passage source'
        $passage = Get-Window 'Passage dans le texte source'
        $proof = (Edit $passage 'Passage dans le texte source').Current.Value
        $quote = ($proof -split '(?:\r?\n){2}', 2)[-1]
        if (!$quote -or !$source.Contains($quote)) { throw 'Référence différente du passage original.' }
        Click $passage 'Fermer'
        $sourcePanel.Collapse()
        $reading = [pscustomobject]@{
            id = $case.id; source = $source.Length; result = $value.Length; timeMs = $clock.ElapsedMilliseconds
            mode = $kind; method = $message; text = $value; referenceVerified = $true
        }
        $reading | ConvertTo-Json -Compress | Tee-Object -FilePath (Join-Path $scratch 'results.jsonl') -Append
    }
    "Résultats : $scratch"
} finally {
    if (!$studio.HasExited) { [void]$studio.CloseMainWindow(); [void]$studio.WaitForExit(8500) }
}

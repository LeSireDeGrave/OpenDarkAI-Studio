using Avalonia;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Studio;

internal sealed partial class StudioWindow
{
    private static Button Action(string caption, bool primary = false)
    {
        var foreground = primary ? NightTheme.Brush("PrimaryText") : Ink;
        var button = Named(new Button
        {
            Content = ActionGlyph(caption, foreground),
            Padding = new Thickness(8), MinHeight = 44, MinWidth = 44,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Classes = { "action", primary ? "primary" : "secondary" }, BorderBrush = NightTheme.Brush("Field"),
            BorderThickness = new Thickness(1), Background = primary ? Accent : Soft, Foreground = foreground
        }, caption);
        ToolTip.SetTip(button, Ui.T(caption switch
        {
            "Envoyer" => "Entrée pour envoyer · Maj + Entrée pour une nouvelle ligne",
            "Arrêter" => "Arrêter cette demande",
            "Corriger" => "Corriger l’orthographe et la grammaire",
            "Reformuler" => "Reformuler le texte",
            "Synthèse" or "Synthétiser la sélection" => "Faire une synthèse",
            "Ouvrir un texte" => "Ouvrir un fichier pris en charge",
            "Réindexer" => "Réindexer ce document",
            "Retirer de l’index" => "Retirer le document de l’index de session",
            "À propos" => "À propos d’OpenDarkAI Studio",
            _ => caption
        }));
        ToolTip.SetShowOnDisabled(button, true);
        button.Click += (_, _) => ToolTip.SetIsOpen(button, false);
        return button;
    }

    private static TextBlock ActionCaption(Button button, string caption)
    {
        var label = Label(caption, 14);
        var glyph = (Control)button.Content!;
        button.Content = null;
        button.Content = Horizontal(glyph, label);
        return label;
    }

    private static Control ActionGlyph(string action, IBrush foreground, double size = 24)
    {
        var stroke = action.StartsWith("Aide · ", StringComparison.Ordinal)
            ? "M22,12 A10,10 0 1 1 2,12 A10,10 0 1 1 22,12 M9.1,9 A3,3 0 0 1 15,10 C15,12 12,12 12,14 M12,17 H12.1"
            : action switch
        {
            "Envoyer" => "M22,2 L15,22 L11,13 L2,9 Z M22,2 L11,13",
            "Arrêter" => "M6,4 H18 Q20,4 20,6 V18 Q20,20 18,20 H6 Q4,20 4,18 V6 Q4,4 6,4 Z",
            "Corriger" => "M2,12 L6,3 L10,12 M4,9 H8 M14,3 H18 Q22,3 21,6 Q21,8 18,8 H14 V3 M14,8 H19 Q22,8 22,10 Q22,12 19,12 H14 Z M7,18 L10,21 L17,15",
            "Reformuler" => "M13,21 H5 Q3,21 3,19 V5 Q3,3 5,3 H13 L17,7 V9 M12,3 V8 H17 M12,20 L13,16 L20,9 L23,12 L16,19 Z",
            "Traduire" or "Traduction" => "M2,5 H13 M7,2 V5 M4,8 Q7,13 12,15 M11,5 Q11,12 2,16 M13,21 L17.5,11 L22,21 M15,18 H20",
            "Synthèse" or "Synthétiser la sélection" => "M3,5 H21 M3,10 H21 M3,15 H14 M3,20 H10 M17,17 L20,20 L23,17",
            "Copier" or "Copier avec les sources" or "Copier les informations de version" => "M8,3 H4 Q2,3 2,5 V15 M9,8 H19 Q21,8 21,10 V20 Q21,22 19,22 H9 Q7,22 7,20 V10 Q7,8 9,8 Z",
            "Nouvelle conversation" => "M3,4 H21 V17 H9 L3,21 Z M8,10 H16 M12,6 V14",
            "Ouvrir un texte" or "Choisir l’exécutable" or "Choisir un modèle" or "Chercher un dossier de modèles" => "M3,20 V5 H9 L12,8 H20 V11 M3,20 H19 L22,11 H7 Z",
            "Réindexer" or "Actualiser la connexion" or "Restaurer" or "Revérifier" => "M20,9 A8,8 0 0 0 6,6 L3,9 M3,4 V9 H8 M4,15 A8,8 0 0 0 18,18 L21,15 M16,15 H21 V20",
            "Retirer de l’index" or "Supprimer" or "Effacer le brouillon" => "M3,6 H21 M9,6 V3 H15 V6 M5,6 L6,21 H18 L19,6 M10,10 V17 M14,10 V17",
            "À propos" or PcAdviceTitle => "M22,12 A10,10 0 1 1 2,12 A10,10 0 1 1 22,12 M12,8 H12.1 M12,11 V17",
            "Conversation" or "Fil de conversation" => "M3,4 H21 V17 H9 L3,21 Z M7,9 H17 M7,13 H14",
            "Travail sur un texte" => "M5,3 H15 L19,7 V21 H5 Z M14,3 V8 H19 M8,12 H16 M8,16 H16",
            "Assistant" or "Tester une réponse" or "Réponse à partir des documents" => "M3,4 H21 V17 H9 L3,21 Z M7,9 H17 M7,13 H14",
            "Programmation" or "Projet avancé" => "M8,5 L2,12 L8,19 M16,5 L22,12 L16,19 M14,3 L10,21",
            "Joindre un fichier" => "M8,13 L15,6 Q18,3 21,6 Q23,9 20,12 L10,22 Q5,26 2,21 Q0,18 3,15 L14,4 M8,16 L17,7",
            "Options" => "M4,5 H20 M4,12 H20 M4,19 H20 M8,2 V8 M16,9 V15 M9,16 V22",
            "Historique" => "M12,4 A8,8 0 1 1 4,12 M4,4 V12 H12 M12,7 V12 L16,15",
            "Continuer" => "M3,12 H20 M15,7 L20,12 L15,17",
            "IA locale" => "M3,5 Q12,1 21,5 V19 Q12,23 3,19 Z M3,5 Q12,9 21,5 M3,12 Q12,16 21,12",
            "Documents" or "Licences" => "M5,3 H15 L19,7 V21 H5 Z M14,3 V8 H19 M8,12 H16 M8,16 H16",
            "Paramètres" => "M3,5 H21 M3,12 H21 M3,19 H21 M8,2 V8 M16,9 V15 M10,16 V22",
            "Lancer la synthèse" or "Démarrer le fournisseur" or "Démarrer Ollama avec ce dossier" or "Tester sur ce PC" => "M6,3 L21,12 L6,21 Z",
            "Ouvrir le passage source" or "Ouvrir le site officiel" or "Dépôt officiel" => "M13,3 H21 V11 M21,3 L11,13 M9,5 H3 V21 H19 V15",
            "Ouvrir les réglages IA locale" or "Configurer les modèles Ollama" => "M6,6 H18 V18 H6 Z M9,9 H15 V15 H9 Z M9,2 V6 M15,2 V6 M9,18 V22 M15,18 V22 M2,9 H6 M2,15 H6 M18,9 H22 M18,15 H22",
            "Tester la connexion" => "M9,2 V7 M15,2 V7 M6,7 H18 V11 Q18,17 12,17 Q6,17 6,11 Z M12,17 V22",
            "Ajouter à l’index" or "Ajouter à l'index" => "M5,3 H15 L20,8 V21 H5 Z M14,3 V9 H20 M9,14 H16 M12.5,10.5 V17.5",
            "Rechercher" => "M17,10 A7,7 0 1 1 3,10 A7,7 0 1 1 17,10 M15,15 L21,21",
            "Extraits exacts" or "Extraire de la sélection" => "M3,6 H10 V12 L7,18 H4 L7,12 H3 Z M14,6 H21 V12 L18,18 H15 L18,12 H14 Z",
            "Appliquer" or "Appliquer les choix" => "M4,12 L9,17 L20,6",
            "Confirmer le téléchargement" => "M12,3 V15 M7,10 L12,15 L17,10 M4,15 V21 H20 V15",
            "Revenir aux choix" => "M10,5 L4,12 L10,19 M4,12 H20",
            "Enregistrer" => "M4,3 H17 L21,7 V21 H3 V3 Z M7,3 V9 H16 V3 M7,21 V14 H17 V21",
            "Utiliser ce jeton" => "M13,8 A5,5 0 1 1 3,8 A5,5 0 1 1 13,8 M12,12 L21,21 M17,17 L20,14",
            "Taille du texte et décorations" => "M3,20 L9,4 L15,20 M5,15 H13 M18,5 V13 M14,9 H22",
            "Crédits" => "M12,21 L4,13 C-2,7 5,0 12,7 C19,0 26,7 20,13 Z",
            "Diagnostic" => "M3,12 H7 L10,5 L14,19 L17,12 H21",
            "Version" => "M5,3 H15 L19,7 V21 H5 Z M14,3 V8 H19 M8,12 H16 M8,16 H14",
            "Fermer" => "M5,5 L19,19 M19,5 L5,19",
            _ => "M22,12 A10,10 0 1 1 2,12 A10,10 0 1 1 22,12 M12,8 H12.1 M12,11 V17"
        };

        var frame = new Canvas { Width = 24, Height = 24 };
        frame.Children.Add(new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse(stroke), Stroke = foreground, StrokeThickness = 1.65,
            StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round
        });
        return new Viewbox { Width = size, Height = size, Child = frame, IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Center };
    }

    private Control Heading(string section, double size = 31, Window? owner = null)
    {
        var help = Action("Aide · " + section);
        help.Click += async (_, _) => await ShowHelp(owner ?? this, section);
        return Horizontal(Label(section, size, true), help);
    }

    private async Task ShowHelp(Window owner, string section)
    {
        var close = Action("Fermer");
        var title = "Aide · " + section;
        var text = section switch
        {
            "Assistant" => "Saisissez ou collez du texte, puis choisissez Envoyer, Corriger, Reformuler, Traduire ou Synthèse. Survolez une icône ou utilisez Tab pour l’identifier. Relisez les propositions avant usage.",
            "Documents" => "Collez ou ouvrez un texte pour le synthétiser directement. Pour résumer un document de session, sélectionnez-le dans la liste. L’index temporaire sert à la recherche documentaire.",
            PcAdviceTitle => "Le test facultatif envoie une phrase fictive au modèle choisi via Core. Dépliez les détails pour consulter les réglages et les mesures disponibles.",
            "IA locale" => "Revérifier recherche le programme et interroge son API. Tester la connexion lit l’état et les modèles. Tester une réponse envoie uniquement le texte fictif affiché. Choisissez les modèles de conversation et de recherche séparément, puis enregistrez. Après un changement de modèle de recherche, réindexez les documents depuis la page Documents.",
            _ => "Réglez l’interface de Studio, la taille du texte et la récupération locale. La langue du modèle et le contexte se règlent dans les réponses. La langue de l’interface change au redémarrage de Studio."
        };
        var dialog = Dialog(title, Vertical(12, Label(title, 24, true),
            Label(text, appearance.ReadingSize), Wrap(close)), 560, 370);
        close.Click += (_, _) => dialog.Close();
        await dialog.ShowDialog(owner);
    }
}

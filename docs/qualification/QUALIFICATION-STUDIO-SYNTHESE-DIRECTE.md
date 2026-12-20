# Synthèse directe dans OpenDarkAI Studio

8 décembre 2026 · Release Windows x64 · 96 DPI et lecture à 22 DIP

- Dans **Assistant**, **Synthèse** affiche directement un résumé en prose dans le panneau de droite. Dans **Documents**, le texte ouvert ou collé se résume sans titre ni index. La liste de session dispose de sa propre action **Synthétiser la sélection**.
- Le modèle propose des références à des phrases existantes. Studio vérifie ces références et compose le résumé à partir des phrases exactes, dans l’ordre du texte. **Points essentiels** présente une sélection locale en liste. **Extraits exacts** conserve son parcours distinct dans Documents. Le volet **Sources et passages exacts** permet de vérifier et de copier les passages. Les positions et longueurs restent internes.
- Ollama avec `qwen2.5:1.5b` a résumé le cas Valmont dans Assistant et Documents. Le résultat plus court conserve les 48 000 visiteurs, la hausse de 20 %, le budget de 420 000 €, les six salariés et huit bénévoles, ainsi que la subvention dont dépendent les projets de 2027. Le banc a exercé le collage, l’ouverture du fichier, la copie et l’ouverture d’un passage exact.
- Le service témoin a vérifié le rejet d’une référence hors périmètre, le résumé local en l’absence de modèle et après une erreur HTTP 429, l’annulation sans remplacement du résultat précédent et le signalement d’un traitement partiel sur un texte long. Le texte original est resté disponible.
- L’indexation, la recherche et la vérification d’une citation ont été exercées avec Ollama réel. L’autotest Core a réussi. Le code de Core et les préférences habituelles ont été préservés.

[Banc Windows](../../tests/studio-synthese.ps1) · [guide de compilation](../../DEMARRAGE-STUDIO.md)

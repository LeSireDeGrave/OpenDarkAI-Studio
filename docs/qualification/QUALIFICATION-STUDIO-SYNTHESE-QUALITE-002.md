# Qualité de la synthèse dans OpenDarkAI Studio

8 décembre 2026 · Release Windows x64 · Ollama avec `qwen2.5:1.5b`

## Cause du résumé trop proche de l’original

Studio demandait au modèle des numéros de passages, puis affichait les phrases d’origine dans l’ordre du texte. Le modèle sélectionnait le contenu et la réduction provenait de la suppression de passages.

## Résumé rédigé et fidélité

**Synthèse** lance en un clic la rédaction lorsque le modèle est disponible. Studio vérifie les valeurs et unités, les dates, les noms repérés, les marqueurs de négation, d’obligation et de condition, ainsi que certaines associations entre faits. Chaque phrase retenue est reliée à des passages conservés avec leurs positions d’origine. Un écart déclenche une tentative de correction. La **Synthèse fidèle** reprend des extraits et s’affiche explicitement quand la reformulation ne peut être retenue.

Pour les documents longs, Studio traite des portions successives dans le budget du modèle, privilégie les frontières de paragraphe, puis assemble les résultats dans l’ordre. Les répétitions textuelles sont écartées. Une portion passée en synthèse fidèle est signalée dans le résultat et garde ses références. Une limite atteinte est signalée lorsque seule une partie a été traitée.

**Points essentiels** reste une liste extraite localement. **Extraits exacts** conserve son parcours documentaire. Le volet **Sources et passages exacts** est replié à l’ouverture du résultat. Core et l’interface générale ont été préservés.

## Résultats comparatifs

Mesures prises dans la fenêtre Windows du clic sur **Synthèse** à l’affichage du résultat, avec le modèle déjà disponible. Les longueurs comprennent les espaces et les sauts de ligne. Pour chaque cas, un passage a été ouvert et comparé au texte source. Aucun autre modèle conversationnel n’était installé. [Corpus de recette](../../tests/studio-summary-quality.json)

| Document | Source → résultat | Temps | Mode observé | Relecture des faits et de la forme |
|---|---:|---:|---|---|
| Valmont, texte complet | 318 → 208 caractères, −34,6 % | 0,635 s | Résumé rédigé | 48 000 visiteurs, +20 %, 420 000 €, six salariés et huit bénévoles. Les projets de 2027 restent conditionnés à une subvention. Les faits ont été regroupés en trois phrases. |
| Dépôt administratif à Belleville | 500 → 437, −12,6 % | 0,777 s | Résumé rédigé | Dates, formulaire signé, attestation, dossier unique, plafond de 2 400 €, délai de 10 jours et lieu de dépôt conservés. Réduction modeste. « Si une pièce manquante » reste une tournure maladroite. |
| Bilan de Montbrun en plusieurs pages | 5 376 → 1 177, −78,1 % | 1,816 s | Résumé rédigé et extraits signalés | Trois portions consolidées. La première conserve les deux années de fréquentation en extrait après rejet des valeurs proposées. Budget, exclusion des dons, effectifs, subvention et contrat non signé restent présents. La formulation « L’extension prévu » comporte un accord fautif et rend « envisagée » un peu plus affirmatif. |
| Horaire court | 43 → 43, inchangé | 0,430 s | Synthèse fidèle | L’accueil de Valmont ferme le jeudi à 17 h. Le passage exact évite la perte du sujet et la réduction est inutile. |
| Négations et conditions à Rivière | 383 → 345, −9,9 % | 1,060 s | Synthèse fidèle | Achat non réalisé, aide de 18 000 € soumise au conseil, transport inchangé sans aide, maintien de l’atelier et limite de la gratuité conservés. Le contrôle n’a pas confirmé les liens de la reformulation. |

## Contrôles et limites

- Les tests déterministes ont rejeté les modifications de valeur, d’unité, de date, de nom et de sens d’une évolution. Ils ont aussi rejeté une association année-valeur inversée, une période ajoutée, une condition inversée et une négation supprimée. Le service témoin a vérifié la bascule signalée, les modes extractifs, la copie, l’annulation et les textes traités en partie. L’autotest Core a réussi. [Banc de fidélité et de mesure](../../tests/studio-summary-quality.ps1)
- Dans **Documents**, le fichier Valmont a été ouvert et résumé avant indexation. La recherche et l’ouverture d’une citation vérifiée ont ensuite été exercées avec Ollama réel.
- Les contrôles sont heuristiques. Ils peuvent refuser une reformulation fidèle et laisser passer une nuance modifiée. Les références permettent la relecture. Les résultats mesurés concernent ces cinq cas et ce modèle.

[guide de compilation](../../DEMARRAGE-STUDIO.md)

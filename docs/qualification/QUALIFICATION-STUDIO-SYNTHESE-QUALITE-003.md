# OpenDarkAI Studio · Synthèse Qualité 003

8 décembre 2026 · Release Windows x64 · Ollama local, `qwen2.5:1.5b`

## Diagnostic

- À Montbrun, Ollama a produit « L’extension prévu ». Le lot 002 regroupait « envisagée » et « prévu » dans un même indicateur de projet en attente. Il a donc accepté le passage à un stade plus affirmatif, ainsi que l’accord fautif du participe avec « extension ».
- À Belleville, « Si une pièce manquante » conservait les mots attendus, le délai et la condition apparente. La proposition introduite par « si » avait perdu son verbe conjugué. Le contrôle 002 ne vérifiait pas cette construction.

Les deux sorties ont été reproduites en rejouant le lot 002 sur les documents de qualification. [Rapport du lot 002](QUALIFICATION-STUDIO-SYNTHESE-QUALITE-002.md)

## Modifications

- Le contrôle associe les marqueurs de stade, de certitude, d’obligation et de négation aux termes de leur proposition. Une condition est examinée avec son déclencheur et sa conséquence. Le contrôle distingue par exemple un feu vert de la réalisation, un conseil d’une obligation et une aide attendue d’une aide accordée. Il vérifie les deux sens de la comparaison pour repérer les nuances ajoutées et les nuances omises.
- Le contrôle grammatical français couvre des accords de participes usuels, y compris après un article élidé lorsque le genre est identifiable dans la source, et certaines propositions conditionnelles sans verbe. Studio ne réécrit pas ces passages par substitution automatique. Une nouvelle tentative ciblée passe par les mêmes contrôles de grammaire et de fidélité.
- Le plafond reste d’une génération et d’une tentative de correction par portion. Le repli reprend des phrases de la source. Il est identifié dans le résultat, y compris lorsqu’une portion reprise en extrait côtoie une portion rédigée. Les références, le texte original, le clic unique et l’interface Bleu nuit à deux panneaux sont conservés.

## Comparaison des cinq essais

Les temps vont du clic sur **Synthèse** à l’affichage du résultat dans la fenêtre Windows. Les deux lots utilisent le même modèle et le même corpus. Les temps comprennent l’attente du modèle local, dont le chargement à froid peut ralentir le premier essai. Les longueurs comprennent les espaces et les sauts de ligne. Un passage source a été ouvert et vérifié pour chaque document. [Corpus de recette](../../tests/studio-summary-quality.json)

| Document | Source (car.) | Résultat 002 → 003 (car.) | Temps 002 → 003 (s) | Repli 002 → 003 | Relecture des faits, des nuances et de la forme |
|---|---:|---:|---:|---|---|
| Valmont | 318 | 208 → 274 | 3,122 → 2,756 | Aucun → complet | Chiffres et effectifs conservés dans les deux lots. Le lot 003 restitue aussi le mot « prévus » et maintient l’obtention de la subvention comme condition. Texte clair, moins condensé. |
| Belleville | 500 | 437 → 439 | 0,833 → 2,715 | Aucun → complet | Dates, obligations, plafond, lieu de dépôt et délai de 10 jours conservés. Le repli rétablit « Si une pièce manque » avec les conditions d’examen d’origine. |
| Montbrun | 5 376 | 1 177 → 1 652 | 2,052 → 5,344 | 1 → 2 portions sur 3 | Fréquentation par année, budget, exclusions, effectifs, absence de contrat et condition de subvention conservés. « L’extension envisagée » retrouve son accord et son degré d’engagement. La portion rédigée dit « procédures » là où la source précise « procédures de commande ». |
| Horaire court | 43 | 43 → 43 | 0,466 → 0,798 | Complet → complet | Jour, horaire et lieu repris à l’identique. |
| Rivière | 383 | 345 → 345 | 1,141 → 2,298 | Complet → complet | Achat non réalisé, intention dépendant du conseil, aide de 18 000 €, transport inchangé sans aide, maintien de l’atelier et limite à la gratuité conservés. La formulation extractive reste identique. |

Le lot 003 affiche **quatre replis complets et deux portions de repli** dans Montbrun. Le lot 002 en affichait deux complets et une portion. La protection des nuances et de la syntaxe a donc un coût sur la concision et le nombre de résumés entièrement rédigés avec ce modèle. Les temps mesurés représentent deux passages de recette sur ce poste.

## Vérifications

- 41 cas déterministes couvrent les valeurs, les noms, les dates, les obligations, l’état des conditions, les changements de stade, l’inversion des rôles entre deux propositions, la négation partielle, la différence entre « pas encore » et « jamais », les accords et la syntaxe de « si ». [Banc de fidélité](../../tests/studio-summary-quality.ps1)
- Dans la Release avec Ollama, Valmont a été synthétisé dans l’Assistant et dans les Documents, depuis un collage puis depuis un fichier, avant indexation. La copie, la distinction des modes, la recherche après indexation et la vérification d’une citation ont également été exercées.
- Le service simulé a vérifié la correction grammaticale après une seule nouvelle tentative et le repli explicite si la faute persiste. Il a aussi couvert l’annulation, les erreurs, les valeurs incohérentes, la synthèse partielle et le fonctionnement sans modèle. Les commandes et l’aide ont été vérifiées dans les cinq langues. [Recette de non-régression](../../tests/studio-synthese.ps1)
- L’autotest Core a réussi. Le code de Core n’a pas changé.

## Limites

Les contrôles restent heuristiques. Une paraphrase avec des termes très différents peut être écartée. Une nuance implicite, une ambiguïté ou une faute hors des constructions couvertes peut encore passer. Le contrôle grammatical ajouté porte sur le français. Les cinq langues de l’interface sont conservées. Les mesures portent sur cinq documents et un modèle et ne qualifient pas la qualité générale.

[guide de compilation](../../DEMARRAGE-STUDIO.md)

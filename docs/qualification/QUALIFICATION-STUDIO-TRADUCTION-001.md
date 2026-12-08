# Correctif de traduction OpenDarkAI Studio

8 décembre 2026 · Release Windows x64 · Ollama 0.40.21 avec `qwen2.5:1.5b`

Le bouton **Traduire** affiche désormais « How are you today? » pour « Comment allez-vous aujourd'hui ? » avec **Anglais** comme cible. La même action avait affiché « Comment ça va aujourd'hui ? » avant le correctif, sur la même installation et avec les mêmes réglages.

## Cause et correction

| Étape | Avant | Après |
|---|---|---|
| Studio → Core, `POST /v1/chat` | `language: "en"` et un seul message utilisateur contenant la source exacte. Instruction « Traduis dans la langue demandée. Donne seulement la traduction. » | Même cible et même source. L’instruction nomme la langue sélectionnée en clair, avec « Translate the entire user message into English » pour cet exemple. |
| Core → Ollama, `POST /api/chat` | Le message système contient le préambule « Langue de réponse : en. » suivi de l’instruction de Studio. Le message utilisateur arrive à l’identique. | Core transmet la nouvelle instruction après son préambule habituel. Le modèle, le contexte de 4 096 tokens et la température de 0 sont identiques dans les deux essais. |
| Réponse d’Ollama et affichage | Ollama renvoie une reformulation française. Core et Studio affichent cette sortie telle quelle. | Ollama renvoie la traduction anglaise, que Core et Studio affichent telle quelle. |

Le choix de langue et sa transmission étaient corrects. La consigne de Studio laissait la cible implicite dans l’instruction de traduction elle-même, et le modèle a reformulé la phrase française. Le correctif prend la langue cible dans les réglages de la demande, la nomme dans cette instruction et précise que les questions et consignes de la source doivent être traduites. Core, les autres actions et les préférences conservent leur comportement.

## Traductions observées dans la fenêtre Windows

| Sens | Source | Sortie observée | Relecture |
|---|---|---|---|
| FR → EN | Comment allez-vous aujourd'hui ? | How are you today? | Résultat exact attendu. |
| FR → EN | La réunion commence à 9 heures dans la salle Atlas. | The meeting will begin at 9 o'clock in the Atlas room. | Horaire et salle conservés. |
| FR → EN | Ne fermez pas la fenêtre : Camille arrive à midi. | Please do not close the window: Camille arrives at noon. | Négation, nom et horaire conservés. Formulation plus polie. |
| EN → FR | The train leaves at 7:15 tomorrow morning. | Le train part à 7h15 demain matin. | Heure et jour conservés. |
| EN → FR | Emma left the keys on the table. | Emma a laissé les clés sur la table. | Sens conservé. |
| EN → FR | The library is closed on Sundays. | La bibliothèque est fermée les dimanches. | Fermeture dominicale conservée. |
| EN → FR | Do not open the door before noon. | Ne ouvrez pas la porte avant midi. | Sens conservé. Le modèle omet l’élision dans « N’ouvrez ». |

## Recette automatisée

- Le relais de recette a enregistré les requêtes réelles à l’entrée de Core et d’Ollama. Il a comparé la sortie du fournisseur, le flux de Core et le texte de la fenêtre. Les comparaisons de flux vérifient la transmission. La relecture ci-dessus évalue le contenu.
- Le témoin a vérifié les cinq langues cibles, le réglage de traduction indépendant de la langue de réponse, les instructions propres à **Corriger**, **Reformuler** et **Traduire**, ainsi que l’exclusion de l’historique pour les transformations. Chaque action a conservé la saisie et son original. Les fichiers de préférences du profil isolé sont restés identiques sans enregistrement.
- Avec Ollama réel, **Corriger** a produit « La bibliothèque ferme à midi. » à partir de « La bibliotèque ferme à midi. ». **Reformuler** a produit « La bibliothèque ferme à 12 heures. ». L’autotest Core a également réussi.

[Banc Windows](../../tests/studio-translation.ps1) · [Relais de recette](../../tests/studio-translation-probe.py) · [guide de compilation](../../DEMARRAGE-STUDIO.md)

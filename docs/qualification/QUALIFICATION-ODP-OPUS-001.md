# Refonte réalisée — prête pour validation visuelle

8 décembre 2026 · OpenDarkAI Studio pour Windows x64

La recette de l’Assistant a utilisé la fenêtre Windows à 22 DIP, avec un texte et une réponse fictifs servis par un témoin. [Guide de compilation](../../DEMARRAGE-STUDIO.md)

## Vérifications Windows

- À 96 DPI, les deux panneaux ont été vérifiés côte à côte, empilés en fenêtre étroite, puis rétablis. Le séparateur répond au clavier. Les deux zones ont été testées avec des textes longs et un déplacement clavier jusqu’à leur fin.
- Le service témoin a permis de vérifier Ctrl+Entrée, la réponse diffusée, les propositions avec original, l’indépendance des conversations, le robot et l’annulation depuis Paramètres. La saisie a été conservée après réponse vide, fournisseur indisponible, expiration et HTTP 429. Les titres, listes, emphases et blocs de code ont été affichés et le texte Markdown a été copié avec ses marqueurs.
- Dans Documents, les tests ont couvert le choix d’un document, les extraits exacts, la synthèse rédigée, l’ouverture du passage, l’exclusion d’une référence inventée et la copie des références. Le périmètre partiel et l’annulation sur un long texte ont été exercés.
- La navigation, les aides et l’À propos ont été exercés dans les cinq langues. Le changement de langue a été vérifié après redémarrage, indépendamment de la langue de réponse. Le cas PC a utilisé les sondes de la machine et un essai de génération simulé.
- L’autotest Core a réussi. Le profil de recette Windows a été isolé des préférences habituelles.

## Contrôles restant à faire

- Le HP n’était pas connecté pendant la recette. Les deux écrans disponibles rapportaient 96 DPI. Le contrôle à 150 % sur le HP reste à faire.
- Ollama ne répondait pas sur son adresse locale habituelle. Aucun essai avec un modèle réel n’a été exécuté.
- L’apparence reste à examiner par l’utilisateur dans la fenêtre ouverte.

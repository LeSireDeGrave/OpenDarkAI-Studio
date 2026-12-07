# Qualification « Ce modèle sur mon PC »

Recette Windows x64 du 7 décembre 2026.

## Essais réels

Le HP a été détecté comme portable sur secteur, avec l’économiseur désactivé. Les essais ont utilisé Ollama 0.40.21 et le modèle `qwen2.5:1.5b` en Q4_K_M. Le contexte demandé et le contexte chargé observé étaient de 4 096 tokens. Studio a affiché que le lieu final d’inférence restait non confirmé.

| Passage | Premier texte | Durée totale |
|---|---:|---:|
| Premier passage, aucun modèle signalé comme chargé au départ | 1 692,3 ms | 1 921,1 ms |
| Passage répété | 207,6 ms | 446,0 ms |

Au passage répété, les compteurs d’Ollama indiquaient 19,6 ms de chargement et 20,8 tokens/s. Le test utilise une phrase fictive, avec une sortie plafonnée à 128 tokens. Ces mesures décrivent la latence de cet essai. La correction des réponses et le traitement de documents longs demandent une évaluation distincte.

La recette a vérifié la fiche dans les cinq langues, à 150 % avec le texte réglé à 22 DIP, ainsi que l’aide, l’infobulle au focus clavier et les commandes en fenêtre étroite. Le résultat a été retrouvé par les paramètres IA locale. En ouvrant l’entrée embeddings, le résultat de conversation est devenu historique et le test conversationnel est resté désactivé. Une conversation ordinaire a abouti après fermeture de la fiche. Ollama et Core partagé sont restés disponibles.

## Essais avec témoins

Le témoin Ollama retardé a permis d’observer l’annulation depuis la fiche. Les tests de Core ont distingué expiration, refus de connexion et mémoire insuffisante. Le témoin LM Studio a exercé les métriques absentes, la distinction entre contexte chargé et contexte maximum, ainsi que l’indépendance des fournisseurs conversationnel et documentaire. Des codes de châssis synthétiques ont couvert les types fixe, portable, inconnu et contradictoire.

Le fonctionnement sur batterie, l’absence de GPU, un poste fixe réel et LM Studio réel n’ont pas été testés. L’expiration et l’erreur mémoire ont été vérifiées côté Core avec des témoins.

[Capture de la fiche](../Studio-Ce-modele-sur-mon-PC.png) · [Commandes de recette](../README.md#tests)

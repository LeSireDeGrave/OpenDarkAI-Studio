# OpenDarkAI Studio · Configuration des modèles Ollama

8 décembre 2026 · Release Windows x64 · MSI

- L’instance Ollama habituelle a présenté deux modèles installés. Studio a identifié `qwen2.5:1.5b` pour la conversation et la correction, puis `qwen3-embedding:0.6b` pour les documents. Une seconde instance Ollama, lancée sur un port local avec un répertoire temporaire vide, a déclenché la proposition de première configuration. Aucun téléchargement réel.
- Le service témoin a vérifié la confirmation préalable, la progression par bloc, l’annulation, l’erreur disque, le flux incomplet et l’actualisation de l’inventaire. La correction a utilisé le modèle dédié choisi, à température 0. Le guide a été ouvert dans les cinq langues.
- Le repérage a trouvé un inventaire fictif depuis son dossier parent, rejeté un dossier absent et laissé le manifeste intact. Le dossier choisi s’applique au processus Ollama lancé par Studio. [Configuration Ollama](https://docs.ollama.com/faq#how-do-i-set-them-to-a-different-location)
- L’autotest Core a réussi. Le code de Core et le HP sont restés intacts.

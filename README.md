# OpenDarkAI Studio

OpenDarkAI Studio est une application de bureau pour converser avec des modèles, travailler sur des textes et rechercher des passages dans des documents. OpenDarkAI Core fournit l’API utilisée par Studio et les clients C# et Rust. Studio propose le thème Bleu nuit, cinq langues, des commandes accessibles au clavier et une taille de lecture de 16 à 22 DIP.

## Points forts

### Ce modèle sur mon PC

La fiche est disponible près du sélecteur de modèle dans **Assistant** et depuis **Paramètres → IA locale**. Elle présente le matériel et l’alimentation détectés, le rôle et les réglages du modèle, ainsi que les informations indisponibles. L’essai facultatif envoie une phrase fictive via Core et mesure le délai jusqu’au premier texte et la durée totale. Les conseils distinguent la rapidité, les usages du modèle et la fiabilité des réponses.

La recette réelle a été exécutée sur le HP branché, avec Ollama et `qwen2.5:1.5b`. Le premier texte est arrivé après 1,69 s au premier passage, puis 208 ms au passage répété. L’annulation, l’expiration, l’erreur mémoire et les champs LM Studio ont été exercés avec des témoins. Le fonctionnement sur batterie et LM Studio réel n’ont pas été testés.

[Capture de la fiche](Studio-Ce-modele-sur-mon-PC.png) · [Détail de la qualification](docs/ce-modele-sur-mon-pc.md)

## Compiler et démarrer

La procédure Windows x64 décrit les prérequis, la restauration NuGet, la compilation de Studio et Core dans `Release/`, puis le démarrage. [Guide de compilation et de démarrage](DEMARRAGE-STUDIO.md)

Le modèle de conversation et le modèle d’embeddings se règlent séparément dans **Paramètres → IA locale**. Ollama reste le choix initial. LM Studio requiert son serveur local et des modèles déjà installés. Si le lieu d’exécution reste inconnu, la fiche le signale. [Contrat HTTP et NDJSON](API.md)

## Tests

Depuis la racine, après avoir compilé la livraison Windows, les commandes suivantes exécutent les tests Core, les témoins fournisseurs et l’annulation de la fiche avec un témoin. Les scripts emploient des textes fictifs et des profils temporaires.

```powershell
dotnet .\Release\OpenDarkAI.Core.dll self-test
python -B .\tests\local-ai.py
python -B .\tests\local-ai.py --studio-cancel
```

Pour rejouer la recette réelle de la fiche avec Ollama en service et les modèles `qwen2.5:1.5b` et `qwen3-embedding:0.6b` déjà installés, exécuter `powershell.exe -NoProfile -File .\tests\studio-local-ai.ps1 -PcAdvice -SharedCore` dans une session Windows interactive.

La qualification de la synthèse couvre les modes rédigé, mixte et extractif, ainsi que l’indication d’un résultat incomplet. Les rapports et les preuves sur corpus fictif sont consultables dans le dépôt. [Qualifications de Studio](docs/qualification/README.md) · [Comparaison sur le HP OMEN](docs/test-hp-omen.md)

## Licence et crédits

Offert par **Le Sire De Grave**. Créé avec l’aide de l’IA · ChatGPT.

La licence du projet Studio est non déclarée. Avalonia 12.1.1 est sous licence MIT. [Licence d’Avalonia](https://github.com/AvaloniaUI/Avalonia/blob/12.1.1/licence.md)

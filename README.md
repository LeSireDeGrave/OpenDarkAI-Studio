# OpenDarkAI Studio

**Votre IA locale. Vos idées. Votre contrôle.**

OpenDarkAI Studio est une application Windows qui réunit la conversation avec des modèles locaux, l'assistance au développement et le travail documentaire. Elle s’appuie sur OpenDarkAI Core et Ollama, avec une interface Bleu nuit, cinq langues et des réglages de confort.

## Découvrez Studio v1.0.0

- **Assistant** — conversations, correction, reformulation, traduction et synthèse avec accès aux sources.
- **Programmation Premium** — chat dédié, code Markdown coloré, copie et enregistrement des blocs, profils de génération et espace projet avancé.
- **Documents** — indexation, recherche de passages, extraits exacts, synthèses et réponses ancrées dans les sources.
- **IA locale** — détection et configuration des modèles de conversation, correction et recherche documentaire.
- **Performances** — diagnostic matériel, mesures réelles de génération et informations sur la résidence du modèle en mémoire GPU.

### Assistant

Retrouvez vos échanges au-dessus de la saisie et accédez directement aux cinq commandes de travail sur le texte.

![Assistant](docs/images/assistant.png)

### Programmation

Un espace de développement Bleu nuit avec le grimoire magique, le modèle et le profil de génération de votre choix.

![Programmation](docs/images/programmation.png)

### Programmation — Code

Les blocs identifient le langage et le nom du fichier, avec des actions Copier et Enregistrer indépendantes. Les explications restent dans le fil de conversation.

![Programmation — Code](docs/images/programmation-code.png)

### Documents

Collez un texte ou ouvrez un document UTF-8, indexez-le et retrouvez des passages dans la source.

![Documents](docs/images/documents.png)

### IA locale

Vérifiez Ollama et choisissez les modèles locaux adaptés à vos usages.

![IA locale](docs/images/ia-locale.png)

### Performances GPU

La fiche du modèle affiche les caractéristiques détectées et les mesures d'une demande réelle sur le poste. Les résultats varient selon le matériel et le modèle.

![Performances GPU](docs/images/performances-gpu.png)

## Installation Windows

**[Télécharger l’installateur Windows x64 v1.0.0 (recommandé)](https://github.com/LeSireDeGrave/OpenDarkAI-Studio/releases/download/v1.0.0/OpenDarkAI-Studio-Setup-v1.0.0.exe)**

[Télécharger la version portable ZIP](https://github.com/LeSireDeGrave/OpenDarkAI-Studio/releases/download/v1.0.0/OpenDarkAI-Studio-v1.0.0-Windows-x64.zip)

1. Téléchargez et lancez l’installateur, puis choisissez votre dossier d’installation. Pour la version portable, extrayez tous les fichiers du ZIP dans un dossier de votre choix.
2. Installez ou démarrez [Ollama](https://ollama.com/) sur votre ordinateur.
3. Lancez OpenDarkAI Studio depuis le menu Démarrer ou double-cliquez sur `OpenDarkAI.Studio.exe` dans le dossier portable.
4. Dans **Paramètres → IA locale**, choisissez un modèle de conversation et, pour la recherche documentaire, un modèle d'embeddings déjà installé.

Les deux distributions Windows x64 incluent le runtime .NET et les bibliothèques nécessaires. L’installateur ajoute le logiciel pour l’utilisateur courant et propose un raccourci Bureau facultatif. La désinstallation se fait depuis les paramètres Windows, avec conservation des préférences et de l’historique local. Le Setup n’est pas signé numériquement et Windows SmartScreen peut afficher un avertissement.

Les modèles IA et Ollama sont installés séparément. La mémoire nécessaire dépend du modèle et du contexte choisi. Le modèle `qwen3.5:9b` est utilisé dans les exemples de la galerie.

[Versions disponibles et empreintes SHA-256](https://github.com/LeSireDeGrave/OpenDarkAI-Studio/releases) · [Guide de compilation](DEMARRAGE-STUDIO.md) · [Installateur et licence Inno Setup](installer/README.md)

## Documentation et limites

Les sorties des modèles peuvent contenir des erreurs. Relisez les propositions, les traductions et le code avant utilisation. Les synthèses proposent des passages exacts et des contrôles de fidélité, mais la qualification du moteur de synthèse demeure incomplète. Les performances GPU dépendent de la configuration réelle du poste. La V1 ne constitue pas une qualification exhaustive des modèles IA.

- [Guide technique et API](API.md)
- [Conseil d’usage du modèle sur votre PC](docs/ce-modele-sur-mon-pc.md)
- [Qualifications détaillées](docs/qualification/README.md)

## Crédits et licence

Offert par **Le Sire De Grave**. Créé avec l'aide de l'IA · **ChatGPT**.

La licence du projet OpenDarkAI Studio est actuellement non déclarée. Les dépendances conservent leurs licences respectives, dont [Avalonia 12.1.1 sous licence MIT](https://github.com/AvaloniaUI/Avalonia/blob/12.1.1/licence.md).

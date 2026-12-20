# Installateur Windows OpenDarkAI Studio

L’installateur est fabriqué avec [Inno Setup 6.7.4](https://jrsoftware.org/inno-setup/downloads), à partir de la distribution Windows x64 autonome publiée. Le code de Studio reste identique à celui de la version portable.

## Construire la V1.0.0

Télécharger la [distribution portable V1.0.0](https://github.com/LeSireDeGrave/OpenDarkAI-Studio/releases/tag/v1.0.0), vérifier son empreinte SHA-256 `7cf4c7e2284186b01f6530347c10574e5726c542130eca8ebc2b35187dce929d` et l’extraire dans un dossier de préparation temporaire. Utiliser le compilateur officiel Inno Setup. Depuis la racine du dépôt, définir les chemins du compilateur, du dossier extrait et du dossier de sortie dans la commande suivante.

```powershell
& $compiler "/DPayloadDir=$payload" "/DOutputDir=$output" .\installer\OpenDarkAI-Studio.iss
```

Le fichier produit est `OpenDarkAI-Studio-Setup-v1.0.0.exe`. Pour les versions ultérieures, fournir `/DAppVersion=...` avec le dossier de distribution vérifié de la version correspondante. Conserver l’`AppId` de l’installateur et le dossier d’installation précédent afin de permettre les mises à jour sur place.

L’installation par utilisateur utilise par défaut `%LOCALAPPDATA%\Programs\OpenDarkAI Studio`. Elle crée un raccourci dans le menu Démarrer et, si demandé, sur le Bureau. L’application et l’outil de désinstallation portent l’identité d’OpenDarkAI Studio. Ollama et les modèles IA sont gérés séparément.

Les préférences et l’historique de Programmation restent dans `%LOCALAPPDATA%\OpenDarkAI Studio`. La désinstallation retire les fichiers installés et les raccourcis créés par Setup et conserve ces données utilisateur.

## Licence et signature

Inno Setup est créé par Jordan Russell et Martijn Laan. Sa [licence officielle](https://github.com/jrsoftware/issrc/blob/is-6_7_4/license.txt) autorise notamment la création d’installateurs. Le projet Inno Setup [demande aux utilisateurs commerciaux d’acquérir une licence](https://jrsoftware.org/inno-setup/purchase). La licence d’OpenDarkAI Studio reste non déclarée.

Le Setup V1.0.0 est distribué sans signature Authenticode. Windows SmartScreen peut afficher un avertissement. L’empreinte SHA-256 publiée permet de vérifier l’intégrité du fichier téléchargé.

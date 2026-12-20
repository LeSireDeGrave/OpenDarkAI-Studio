# OpenDarkAI Studio · démarrage Windows

Extraire l’archive Windows x64 de la Release dans un dossier et lancer `OpenDarkAI.Studio.exe`. La distribution autonome inclut les runtimes .NET 10 nécessaires. Installer et démarrer Ollama si c’est le fournisseur choisi, puis choisir des modèles locaux. Ollama répond par défaut sur `127.0.0.1:11434`. Studio et Core partagent le même répertoire de livraison.

1. Dans **Assistant**, choisir un modèle conversationnel et poser une question. **Entrée** envoie la demande, **Maj+Entrée** ajoute une ligne. **Arrêter** interrompt la lecture et demande l’annulation à Core. **Copier** prend uniquement la réponse.
2. **Corriger** et **Reformuler** conservent l’original avec la proposition. Corriger demande une modification minimale et utilise une température fixe de 0. Studio signale les différences détectées dans les pronoms personnels, les chiffres ou les retours à la ligne. Relis aussi le sens, les noms et les informations avant de copier. **Traduire** utilise la langue cible sélectionnée. **Nouvelle conversation** crée une conversation distincte accessible dans la liste de session.
3. Dans **Assistant** et **Documents**, **Synthèse** traite directement le texte saisi ou le document ouvert. Studio indique si le résultat est rédigé, mixte, extractif ou incomplet. **Sources et passages exacts** permet de vérifier les citations. Dans **Documents**, **Extraits exacts** s’utilise également avant l’indexation. Pour rechercher dans l’index ou obtenir une valeur ancrée, ajouter le document à l’index et renseigner au besoin le sujet, le champ et sa valeur. Une citation ouvre le passage surligné. **Retirer de l’index** laisse le fichier d’origine intact.
4. Dans **Paramètres**, choisir langue, Thinking, contexte et créativité. La créativité configurable s’applique aux autres actions de génération. **Enregistrer** conserve les préférences techniques. Si une instance Core partagée tourne déjà, utiliser son jeton via Paramètres ou une valeur `ODAI_TOKEN` fournie pour le processus. Les jetons restent en mémoire, et l’historique de Programmation est conservé localement.
5. Dans **Programmation**, demander du code ou des explications. Les blocs de code disposent de leurs propres boutons Copier et Enregistrer. Le mode projet avancé permet de choisir des fichiers, proposer ou appliquer des modifications et lancer les vérifications disponibles.

Si Studio démarre son propre Core, il demande l’arrêt de ce processus à la fermeture de la fenêtre. Une instance partagée reste en service. Les textes de session restent uniquement dans la mémoire de Studio. En cas de redémarrage de Core, les documents conservés dans la fenêtre sont marqués **à réindexer**. En cas d’erreur, relire la saisie puis renvoyer manuellement si nécessaire.

## Construire la livraison

Installer le SDK .NET 10. Les versions des dépendances sont répertoriées dans les fichiers de verrouillage. Le fichier `NuGet.Config` désactive les sources par défaut. La commande de restauration indique la source publique NuGet et réutilise le cache quand les paquets y sont présents.

```powershell
dotnet restore .\Studio\OpenDarkAI.Studio.csproj -r win-x64 -p:SelfContained=true --locked-mode -s https://api.nuget.org/v3/index.json
dotnet publish .\Studio\OpenDarkAI.Studio.csproj -c Release -r win-x64 --self-contained true -o .\Release --no-restore --nologo
.\Release\OpenDarkAI.Core.exe self-test
```

La publication exclut les symboles natifs Skia et HarfBuzz, inutiles à l’exécution.

### Apparence

Studio s’ouvre en **Bleu nuit**, même si Windows est en thème clair. Dans **Paramètres → Apparence → Taille du texte et décorations**, règle la lecture entre **16 et 22 DIP** et choisis si les petits robots doivent s’afficher. **Appliquer** mémorise les préférences propres à Studio. Les textes, citations et fichiers source gardent leur contenu. Le sélecteur de fichiers natif peut suivre l’apparence de Windows.

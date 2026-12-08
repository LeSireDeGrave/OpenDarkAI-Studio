# Comparer les modèles de synthèse sur le HP OMEN

La référence du MSI utilise `qwen2.5:1.5b` et les dix textes fictifs du corpus 004. Les mêmes sources permettent de mesurer `qwen3.5:9b` sur le HP OMEN. Le dernier lot qualifie le comportement sur ce corpus et conserve son verdict NO-GO pour une publication publique du moteur. [Corpus figé](../tests/synthesis-qualification/corpus-004.json) · [Qualification 006](qualification/QUALIFICATION-STUDIO-SYNTHESE-006.md)

## Récupérer les sources

Pour une première récupération, cloner le dépôt depuis un dossier de travail choisi sur le HP.

```powershell
git clone --branch main https://github.com/LeSireDeGrave/OpenDarkAI-Studio.git
Set-Location .\OpenDarkAI-Studio
```

Si une copie existe déjà, vérifier le dépôt, la branche et les travaux locaux avant de récupérer `origin/main`.

```powershell
git remote -v
git status --short --branch
git fetch origin main
git log --oneline --left-right main...origin/main
```

Avec un espace de travail propre sur `main` et aucun commit local divergent, `git merge --ff-only origin/main` actualise la branche. Si des modifications ou des commits locaux sont présents, utiliser une arborescence de travail de recette. Saisir le SHA exact du lot indiqué dans le rapport de publication pour rejouer la version qualifiée même si `main` a avancé.

```powershell
$lot = Read-Host 'SHA du commit de qualification'
git worktree add --detach ..\OpenDarkAI-Studio-qualification $lot
Set-Location ..\OpenDarkAI-Studio-qualification
git rev-parse HEAD
```

## Compiler et vérifier

Utiliser le SDK .NET 10 sur Windows x64, puis Python 3.10 ou plus récent pour le banc. Depuis la racine de l’arborescence de recette, compiler dans `Release`. Les fichiers de verrouillage fixent les dépendances.

```powershell
dotnet --list-sdks
dotnet restore .\Studio\OpenDarkAI.Studio.csproj -r win-x64 --locked-mode -s https://api.nuget.org/v3/index.json
dotnet publish .\Studio\OpenDarkAI.Studio.csproj -c Release -r win-x64 --self-contained false --no-restore -o .\Release --nologo
dotnet .\Release\OpenDarkAI.Core.dll self-test
powershell.exe -NoProfile -File .\tests\studio-summary-quality.ps1 -RulesOnly
```

La fenêtre de Studio est disponible dans `Release\OpenDarkAI.Studio.exe`. [Démarrage Windows](../DEMARRAGE-STUDIO.md)

## Vérifier Ollama et mesurer le même corpus

Vérifier le serveur Ollama déjà installé sur l’adresse locale et relever la version ainsi que le modèle dans l’inventaire. Si le serveur ou le modèle requis manque, le banc indique la cause et s’arrête.

```powershell
(Invoke-RestMethod 'http://127.0.0.1:11434/api/version').version
(Invoke-RestMethod 'http://127.0.0.1:11434/api/tags').models |
    Where-Object name -in @('qwen3.5:9b','qwen2.5:1.5b') |
    Select-Object name,digest
```

Rejouer les dix textes sur le HP. Si les deux modèles sont déjà installés sur ce poste, un second passage avec le petit modèle permet de les comparer sur le même matériel.

```powershell
python -B .\tests\synthesis-qualification\rejouer.py --machine HP-OMEN --model qwen3.5:9b
# Facultatif sur le HP si le modèle est déjà installé
python -B .\tests\synthesis-qualification\rejouer.py --machine HP-OMEN --model qwen2.5:1.5b
# Référence à rejouer sur le MSI
python -B .\tests\synthesis-qualification\rejouer.py --machine MSI --model qwen2.5:1.5b
```

Chaque exécution produit un JSONL horodaté et un fichier de métadonnées dans `.qualification-synthese-resultats`. Le nom commence par le poste et le modèle. Les anciens résultats sont conservés. Une exécution partielle laisse les données disponibles avec `complete: false` dans les métadonnées.

Vérifier le SHA-256 du corpus, le contexte de 4 096 tokens et les modèles dans les métadonnées. Comparer les modes rédigé, mixte et extractif, les faits indispensables, les erreurs, les rejets et la réduction texte par texte. Pour les temps, tenir compte du chargement à froid et du matériel. La référence hors interface se trouve dans la trace 005. La trace 006 mesure le parcours en fenêtre. [Résultats MSI hors interface](../tests/synthesis-qualification/preuves/005-msi.jsonl) · [Résultats MSI en fenêtre](../tests/synthesis-qualification/preuves/006-interface-msi.jsonl)

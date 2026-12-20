# Publication des sources 007

8 décembre 2026 · OpenDarkAI Studio · Branche `main`

Cette version réunit la refonte de Studio, la configuration IA locale, la traduction et la synthèse directe, avec les correctifs de fidélité et la recette Windows jusqu’au lot 006. Le commit sert de base au rejeu sur le HP OMEN. Le verdict 006 reste **NO-GO pour une publication publique du moteur**. [Qualification 006](QUALIFICATION-STUDIO-SYNTHESE-006.md) · [Procédure HP OMEN](../test-hp-omen.md)

## Vérifications

- La compilation Windows x64 via .NET 10 a reproduit les empreintes des DLL effectivement testées sur le MSI. Studio `ee0bd3efb7fc67ad8e55c4850c6792bdff815fd7a41b5843c921658ea8880e24`. Core `67f25d00f990ab355ddcf8149588842bb276969612536234e50a63a97582ea9b`.
- Un export de l’index Git a également été restauré en mode verrouillé, compilé et soumis à l’autotest Core et aux 90 contrôles Studio. La restauration verrouillée a ensuite été rejouée avec accès à la source officielle NuGet.
- L’autotest Core, les **90 contrôles déterministes de fidélité** et les contrats avec les témoins locaux LM Studio et Ollama ont réussi. [Tests Studio](../../tests/studio-summary-quality.ps1) · [Témoins fournisseurs](../../tests/local-ai.py)
- Le test Core 002 a vérifié la recherche documentaire, l’extraction, la génération, la concurrence et le cycle d’arrêt et redémarrage avec `qwen2.5:1.5b` explicitement sélectionné. L’exécution avec le modèle par défaut s’est arrêtée sur `model_missing` après les contrôles déterministes, car le MSI ne dispose pas de `qwen3.5:9b`. [Scénarios Core 002](../../tests/core002.py)
- Le banc transportable a rejoué les dix textes avec le véritable `qwen2.5:1.5b` du MSI. Il a produit huit résultats extractifs, un mixte et un rédigé. Le corpus a l’empreinte `e3bfd655a801e049be39a00463f7811c9dbc2c1bc9720aa5d46db7ca2eb6e5f1`. [Corpus](../../tests/synthesis-qualification/corpus-004.json) · [Banc de rejeu](../../tests/synthesis-qualification/rejouer.py)
- Le banc diagnostique du dépôt a reproduit les 25 verdicts du lot 005. La recette Windows complète reste celle du lot 006, effectuée sur les mêmes DLL dans la fenêtre réelle. [Trace diagnostique](../../tests/synthesis-qualification/preuves/006-rejets.jsonl) · [Journal Windows](../../tests/synthesis-qualification/preuves/006-interface-msi.jsonl)

## Périmètre du commit

Le commit contient les sources Studio et les assets nécessaires, les scripts de test, les corpus fictifs, les rapports et les traces textuelles issues de ces seuls corpus. Il exclut les modèles Ollama, les profils et historiques utilisateur, les secrets, les paramètres de poste, les captures d’écran locales, les caches et les exécutables générés. Les fichiers de verrouillage GitHub décrivent la cible Windows x64 utilisée par la procédure de compilation. L’export Git conserve les octets du corpus 004, y compris ses fins de ligne.

La licence du projet Studio est **non déclarée**, comme l’indique le README. Les crédits et la licence déclarée par la dépendance Avalonia sont documentés dans le même fichier. [Licence et crédits](../../README.md#licence-et-crédits)

**Comparaison HP non effectuée.** Le guide décrit comment conserver séparément les résultats des deux postes et vérifier le modèle, le contexte et l’empreinte du corpus avant de les comparer. [Procédure HP OMEN](../test-hp-omen.md)

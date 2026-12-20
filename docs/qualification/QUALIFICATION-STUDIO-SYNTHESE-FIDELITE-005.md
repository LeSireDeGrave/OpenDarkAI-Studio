# OpenDarkAI Studio · Non-régression Synthèse Fidélité 005

8 décembre 2026 · MSI · Release Windows x64 · Ollama `qwen2.5:1.5b`

## Verdict

**GO pour les correctifs P0 sur le corpus 004. Qualité générale à qualifier séparément.** Les dix résultats couvrent les passages indispensables identifiés, y compris les quatre omissions du lot 004. Le vérificateur rejette désormais le remplacement de **24 V par 24 A** et l’attribution des **24 V à la mesure de température** plutôt qu’à l’armoire d’Atlas. Il accepte les conversions exactes vérifiées et l’intervalle de Marivelle avec l’année commune écrite une seule fois.

Le moteur a rendu **huit résultats extractifs, un mixte et un rédigé**. Trois résultats extractifs reprennent l’intégralité du texte de recette. Les contrôles conservent une priorité sur la condensation. [Résultats et candidats du rejeu final](../../tests/synthesis-qualification/preuves/005-msi.jsonl) · [Relectures ciblées](../../tests/synthesis-qualification/preuves/005-relectures.jsonl)

## Mesures et relecture des dix textes

Chaque ligne est un essai réel du même corpus sur le MSI. Les longueurs mesurent le corps du résultat en unités UTF-16, sauts de ligne et intitulés des portions compris. La réduction vaut `100 × (source − résultat) / source`. Le temps commence au calcul des extraits et s’arrête à la consolidation. La colonne « Faits couverts » compte les passages indispensables identifiés par le moteur dont la couverture a été vérifiée. La dernière colonne rapporte la relecture du texte final et les principaux motifs des rejets. [Corpus figé](../../tests/synthesis-qualification/corpus-004.json) · [Mesures 004](../../tests/synthesis-qualification/preuves/004-msi.jsonl) · [Mesures 005](../../tests/synthesis-qualification/preuves/005-msi.jsonl)

| Document | Source | Résultat 004 → 005 | Réduction 005 | Temps 005 | Mode 005 | Faits couverts | Relecture et rejets |
|---|---:|---:|---:|---:|---|---:|---|
| Valmont | 318 | 274 → 274 | 13,84 % | 3,082 s | Extractif | 4/4 | Résultat grammatical. Visiteurs, hausse, budget, effectifs et condition de subvention conservés. Les deux candidats inventent une comparaison avec l’année précédente. |
| Belleville | 500 | 439 → 439 | 12,20 % | 1,188 s | Extractif | 6/6 | Dates, dépôt unique, pièces, plafond et délai conservés. Le repli rétablit « Si une pièce manque ». Les deux candidats contenaient la proposition sans verbe « Si une pièce manquante ». |
| Montbrun | 5 376 | 1 652 → 1 729 | 67,84 % | 2,447 s | Mixte, 2 portions extractives sur 3 | 14/14 | Visiteurs par année, budget, effectifs, absence de contrat et extension envisagée sous condition conservés. La portion rédigée conserve la portée « dans ce budget » et « procédures de commande », avec des phrases grammaticales. Les rejets concernent les relevés annuels remplacés par un écart et le stade d’extension omis ou changé. |
| Horaire court | 43 | 43 → 43 | 0,00 % | 0,328 s | Extractif | 1/1 | Fermeture de l’accueil à 17 h le jeudi reprise à l’identique. Les deux candidats inventent un restaurant. |
| Rivière | 383 | 345 → 345 | 9,92 % | 0,936 s | Extractif | 5/5 | Absence d’achat, projet conditionnel, aide, transport, atelier et limite de gratuité conservés. La première tentative est fidèle et entièrement extractive. La seconde renforce le stade du projet et omet l’absence d’achat. |
| Marivelle | 545 | 495 → 484 | 11,19 % | 1,184 s | Rédigé | 6/6 | Intervalle « entre le 3 mars et le 6 avril 2028 », dépôt unique, copie conseillée, conditions et absence de prolongation conservés. Le premier candidat perd la recommandation et l’état de la prolongation. Le second est fidèle et grammatical. |
| Atlas | 504 | 479 → 511 | −1,39 % | 1,244 s | Extractif | 8/8 | Les 24 V restent associés à l’armoire et les 65 °C au seuil. Alerte, coupure manuelle obligatoire, compatibilité et **contrôle restant à effectuer** conservés. Un candidat prête les 24 V à la mesure de température. L’autre contient « Si dépassé » et écourte la règle de coupure. Aucun changement de symbole n’a été observé dans les deux candidats réels. |
| Nora | 505 | 396 → 511 | −1,19 % | 1,003 s | Extractif | 6/6 | L’arrivée de l’écolière et **la restitution du carnet** rétablissent le déroulement et le référent d’« elle ». Les deux candidats déclenchent un rejet conservateur sur la négation pronominale. Le second perd aussi le repère du lendemain. |
| Saint-Orme | 3 918 | 1 304 → 1 374 | 64,93 % | 3,028 s | Extractif | 20/20 | Fréquentation, budgets distincts, obligations, décisions et **accès par la cour à la salle restée ouverte** conservés. Deux candidats attribuent les 32 000 € à la surveillance. Deux autres omettent l’approbation du 18 novembre 2027. |
| Belrieu | 520 | 486 → 528 | −1,54 % | 1,392 s | Extractif | 9/9 | Décisions, refus des 900 €, négation partielle, financement conditionnel et **demandes restant à instruire** conservés. Le premier candidat omet les 900 € et généralise la négation. Le second transforme l’aide éventuelle en annonce d’octroi sous condition. |

La relecture n’a relevé aucune faute grammaticale matérielle dans les dix résultats finaux. Les trois réductions négatives viennent des sauts de ligne entre extraits. Dans ces trois cas, les phrases de la source sont reprises intégralement. Les 92 références finales concordent avec leurs positions dans le corpus. [Textes finaux et passages exacts](../../tests/synthesis-qualification/preuves/005-msi.jsonl)

## Contrôles de non-régression

| Cas contrôlé | Résultat |
|---|---|
| `24 V → 24 A` sur l’armoire Atlas | L’acceptation erronée du lot 004 devient un rejet `Values`. |
| `24 V ↔ 0,024 kV`, `2 kWh ↔ 2 000 Wh`, `2 Ah ↔ 2 000 mAh` | Acceptés. Les puissances de dix sont appliquées exactement, sans arrondi. |
| `24 W → 24 Wh`, `24 Wh → 24 Ah`, `2 kW → 2 kWh`, `1 mW → 1 MW`, `24 W/m² → 24 W` | Rejetés. La grandeur, la casse du préfixe et le dénominateur font partie de la mesure. |
| Permutations de mesures entre deux objets | Les échanges de tension entre le capteur principal et le secondaire sont rejetés, même si les mêmes nombres et unités restent présents. La permutation de l’ordre des clauses avec leurs bons objets est acceptée. |
| Faits indispensables omis ou élargis | Contrôle d’Atlas et demandes de Belrieu en attente, interdiction limitée au courriel, attestation avant intervention sur la toiture, portée comptable des dons et procédures de commande couverts par des tests. La portée trop large du candidat Montbrun accepté en 004 est maintenant rejetée. |
| Extraction exacte avec une clause indispensable absente | Marquée incomplète dans le test déterministe, y compris lorsque toutes les références présentes sont exactes. Le dépassement du périmètre analysé est aussi marqué incomplet. Studio préfixe alors le texte affiché et copié par « Synthèse incomplète ». |
| Intervalle avec année commune | Candidat Marivelle rejeté en 004 et accepté en 005. L’intervalle reste accepté si l’année est écrite aux deux bornes, au début ou à la fin, et si le mois commun est omis à la première borne française sans ambiguïté. |
| Intervalle douteux ou modifié | Un jour, une année ou un ordre modifié déclenche un rejet. La normalisation laisse partielle une borne traversant un changement de mois ou d’année lorsque le texte ne suffit pas à la résoudre. |

Les **90 cas déterministes** ont réussi, dont les contrôles du lot 003. Les onze relectures complémentaires comparent les anciens candidats au vérificateur 005. L’autotest Core a réussi. Le binaire Core de la Release a la même empreinte qu’au lot 004. [Tests déterministes](../../tests/studio-summary-quality.ps1) · [Entrées des relectures](../../tests/synthesis-qualification/preuves/005-relectures-entrees.json) · [Verdicts des relectures](../../tests/synthesis-qualification/preuves/005-relectures.jsonl)

## Rejets justifiés et rejets conservateurs

Sur 25 tentatives réelles, deux ont été retenues. Les 23 autres se répartissent en sept rejets de relations, six de nuances, cinq de valeurs, deux de grammaire, deux d’ancrage lexical et un de reprise mot pour mot. Un même candidat peut comporter plusieurs écarts. La reprise intégrale de Rivière est une décision de mode. Le modèle avait reproduit les phrases à l’identique. [Trace par tentative](../../tests/synthesis-qualification/preuves/005-msi.jsonl)

- **Marivelle.** Le refus 004 de l’intervalle à année commune était un faux rejet confirmé. Le candidat est accepté lors de son rejeu à l’identique et l’intervalle est aussi accepté dans le passage réel final. [Verdict du rejeu](../../tests/synthesis-qualification/preuves/005-relectures.jsonl)
- **Montbrun.** La première version du correctif associait à tort le complément « pour le travail » à la qualification « sans modifier ». La règle vérifie désormais la portée de la proposition négative. Le candidat fidèle est accepté dans le rejeu final et la version qui supprimait « de commande » reste rejetée. [Premier passage de la portion 2](../../tests/synthesis-qualification/preuves/005-montbrun-premier-passage.json) · [Passage final](../../tests/synthesis-qualification/preuves/005-msi.jsonl)
- **Nora.** La reformulation isolée « il ne l’avait jamais vu » préserve la négation de « il n’avait jamais vu cet objet ». Elle reste rejetée parce que le rapprochement lexical ne résout pas la référence du pronom. Les candidats réels comportent aussi des pertes de précision dans le récit. [Relecture isolée](../../tests/synthesis-qualification/preuves/005-relectures.jsonl)
- **Atlas.** Aucune sortie réelle ne transforme les volts en ampères. Le test ciblé reproduit cette substitution. Le rejet réel de l’attribution à la température confirme un second contrôle, celui de l’objet et du contexte à valeur et unité identiques. [Candidats et mesures](../../tests/synthesis-qualification/preuves/005-msi.jsonl) · [Substitution rejouée](../../tests/synthesis-qualification/preuves/005-relectures.jsonl)

## Périmètre de la validation

Le banc utilise le découpage, les instructions, la relance et la consolidation de Studio. Il interroge le Core de la Release, qui appelle l’Ollama local, et utilise le vérificateur de la DLL Studio publiée. La recette est hors interface. L’affichage sur bureau et le presse-papiers n’ont pas été exercés dans ce lot. Les temps proviennent d’un passage par document et comparent des exécutions dont l’état de chargement peut différer. [Banc de rejeu](../../tests/synthesis-qualification/rejouer.py)

La vérification des grandeurs s’appuie sur les unités et symboles reconnus et sur des contextes lexicaux. Elle ne constitue pas un analyseur universel de notation scientifique ou de coréférence. La place importante du repli avec `qwen2.5:1.5b` et le faux rejet pronominal restent à qualifier sur d’autres documents et modèles. Le HP ne fait pas partie de cette recette.

Empreinte SHA-256 Studio 005 `ee0bd3efb7fc67ad8e55c4850c6792bdff815fd7a41b5843c921658ea8880e24`. Empreinte SHA-256 Core `67f25d00f990ab355ddcf8149588842bb276969612536234e50a63a97582ea9b`. [guide de compilation](../../DEMARRAGE-STUDIO.md)

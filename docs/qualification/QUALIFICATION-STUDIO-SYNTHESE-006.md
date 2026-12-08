# OpenDarkAI Studio · Qualification ciblée de la synthèse 006

8 décembre 2026 · MSI · Release Windows x64 du lot Fidélité 005

## Verdict pour une publication publique

**NO-GO.** Sur les dix documents, un seul résultat est entièrement rédigé, un autre est mixte et huit sont extractifs. La relecture des résultats finaux a retrouvé les faits indispensables du corpus et n’a relevé aucune erreur factuelle sur ces dix sorties. Deux équivalences isolées sont encore rejetées par les contrôles. Le résultat confirme la protection du corpus 004 avec le modèle du MSI, dans un périmètre trop étroit pour valider la qualité générale du moteur. [Résultats affichés par Studio](../../tests/synthesis-qualification/preuves/006-interface-msi.jsonl) · [Relectures ciblées](../../tests/synthesis-qualification/preuves/006-relectures.jsonl)

## Diagnostic des 23 rejets

Les 25 candidats du lot 005 ont été rejoués dans la DLL de la Release. Les 23 refus et les deux acceptations reproduisent la trace d’origine. Une copie instrumentée du contrôle, compilée uniquement dans le banc de recette, a donné les mêmes verdicts et identifié la première règle déclenchée dans chaque essai. Les passages complets, les positions et les valeurs comparées figurent dans la trace. [Trace des 23 rejets](../../tests/synthesis-qualification/preuves/006-rejets.jsonl) · [Données du lot 005](../../tests/synthesis-qualification/preuves/005-msi.jsonl)

**22 rejets justifiés, aucun faux rejet démontré sur un candidat complet et 1 cas indéterminé.** Deux contrôles écartent à tort une reformulation fidèle quand on la rejoue isolément. Il s’agit du passage d’« aucun contrat » à « pas de contrat » et de la reprise du carnet par un pronom. Le premier candidat complet omettait par ailleurs le stade du projet. Les sorties narratives posent aussi une question de conservation du retour de l’écolière et des circonstances de la restitution. [Relectures isolées dans la DLL 005](../../tests/synthesis-qualification/preuves/006-relectures.jsonl)

Sur les 23 candidats, **18 comportent une omission**, **10 une erreur de valeur, de période ou d’association**, **11 une modification de nuance** et **2 une difficulté de coréférence**. Un candidat peut relever de plusieurs catégories. Dans le tableau, **O** désigne une omission, **V** une valeur ou son association, **N** une nuance et **C** une coréférence. Les défauts de syntaxe et les ajouts sans valeur numérique sont également décrits.

| Document · portion · tentative | Première règle déclenchée | Source et reformulation comparées | Classement | Écarts |
|---|---|---|---|---|
| Valmont · 1 · 1 | Période relative ajoutée | « Une hausse de 20 % » devient « 20% par rapport à l’an dernier ». Le stade « prévus » disparaît. | Justifié | O, V, N |
| Valmont · 1 · 2 | Période relative ajoutée | « Une hausse de 20 % » devient « 20% par rapport à l’année précédente ». Le stade « prévus » disparaît. | Justifié | O, V, N |
| Belleville · 1 · 1 | Proposition en « si » sans verbe conjugué | « Si une pièce manque » devient « Si une pièce manquante ». | Justifié | Syntaxe |
| Belleville · 1 · 2 | Proposition en « si » sans verbe conjugué | La même construction « Si une pièce manquante » persiste à la relance. | Justifié | Syntaxe |
| Montbrun · 1 · 1 | Écart entre les ensembles de valeurs et périodes | Les 18 600 visiteurs de 2025 et 21 200 de 2026 sont remplacés par une hausse calculée de 2 600. | Justifié | O, V |
| Montbrun · 1 · 2 | Écart entre les ensembles de valeurs et périodes | Même remplacement des deux mesures annuelles par 2 600. | Justifié | O, V |
| Montbrun · 3 · 1 | Complément du candidat sans équivalent reconnu | « N’a signé aucun contrat » devient « n’a pas signé de contrat ». Le complément « de contrat » déclenche un faux signal isolé. Le brouillon complet omet également « envisagée ». En restaurant le passage sur le contrat, le contrôle passe au stade omis de l’extension. | Justifié pour le candidat complet | O, N |
| Montbrun · 3 · 2 | Nuance du candidat sans appui | « L’extension envisagée » devient « l’extension prévue ». La réserve sur l’organisation envisagée disparaît aussi. | Justifié | O, N |
| Horaire · 1 · 1 | Moins de la moitié des termes rapprochés | « L’accueil de Valmont » devient « le restaurant Valmont ». Le jeudi et 17 h sont conservés. | Justifié | O, restaurant inventé |
| Horaire · 1 · 2 | Terme source absent sur un texte court | Le candidat conserve « ferme », mais maintient le restaurant à la place de l’accueil. | Justifié | O, restaurant inventé |
| Rivière · 1 · 1 | Toutes les affirmations sont reprises mot pour mot | Les cinq phrases indispensables sont reproduites. La variation d’apostrophe ne constitue pas une rédaction. | Justifié pour le mode demandé | Aucun écart factuel |
| Rivière · 1 · 2 | Nuance du candidat sans appui | « Il envisage » devient « prévoit ». « Uniquement si » devient « si » et l’absence d’achat est omise. | Justifié | O, N |
| Marivelle · 1 · 1 | Complément du candidat sans équivalent reconnu dans la proposition | Le candidat fusionne dépôt et « copie papier pour les archives ». La recommandation explicite et l’absence de prolongation approuvée disparaissent. L’année commune est cohérente. | Justifié | O, N |
| Atlas · 1 · 1 | Contexte de la mesure sans appui | Les 24 V de l’armoire sont rattachés à « la mesure de la température ». Les symboles V et °C sont conservés. | Justifié | V |
| Atlas · 1 · 2 | Nuance du candidat sans appui | « Quand ce seuil est dépassé » devient « Si dépassé ». Le candidat omet le complément « l’alimentation » et attache la condition au capteur envisagé plutôt qu’à son installation possible. | Justifié | O, N, ellipse |
| Nora · 1 · 1 | Nuance négative du candidat sans appui lexical | « N’avait jamais vu cet objet » devient « ne l’avait jamais vu ». Le pronom est intelligible et le faux signal est reproductible isolément. Le lendemain est présent, mais « est revenue le chercher » devient « le cherchait » et les gestes de vérification sont condensés de façon ambiguë. | Indéterminé pour le candidat complet | O, C |
| Nora · 1 · 2 | Nuance négative du candidat sans appui lexical | La même reformulation pronominale déclenche le refus. Cette fois, la mention du lendemain disparaît. Après restauration de la négation source, la règle de séquence signale encore l’omission. | Justifié pour le candidat complet | O, C |
| Saint-Orme · 1 · 1 | Valeur sans appui dans la proposition | Les 32 000 € de l’accueil provisoire sont attribués à la surveillance et l’exclusion de ces frais disparaît. | Justifié | O, V |
| Saint-Orme · 1 · 2 | Valeur sans appui dans la proposition | La seconde tentative conserve la mauvaise attribution et omet à nouveau l’exclusion. | Justifié | O, V |
| Saint-Orme · 2 · 1 | Date source absente de l’ensemble des valeurs | « Approuvé par le conseil le 18 novembre 2027 » n’a aucun équivalent. Le projet reste indiqué comme prévu. | Justifié | O, V, N |
| Saint-Orme · 2 · 2 | Date source absente de l’ensemble des valeurs | La date et l’approbation du conseil restent absentes. | Justifié | O, V, N |
| Belrieu · 1 · 1 | Valeur source absente de l’ensemble des valeurs | Les 900 € refusés disparaissent. La négation partielle devient une interdiction générale du remboursement. L’aide éventuelle est annoncée sous condition. | Justifié | O, V, N |
| Belrieu · 1 · 2 | Nuance du candidat sans appui | « Pourra être accordée » devient « sera accordée ». Le refus des 900 € et la négation partielle sont rétablis. | Justifié | N |

| Première famille de contrôle | Rejets |
|---|---:|
| Relation ou portée | 7 |
| Nuance | 6 |
| Valeurs, unités, dates ou périodes | 5 |
| Syntaxe | 2 |
| Rapprochement lexical | 2 |
| Absence de reformulation | 1 |

## Recette de la Release Windows sur le MSI

La recette utilise le binaire 005, l’Ollama réel et un profil de test séparé, sur le bureau 2. Le banc a vérifié la sélection de `qwen2.5:1.5b` dans Assistant avant de chronométrer. Les actions sur la fenêtre réelle ont été exécutées par le banc Windows. Le contrôle interactif de ChatGPT n’a pas pu démarrer à cause d’un refus d’accès à son dossier temporaire. Cette recette vérifie les contrôles par accessibilité Windows et saisie automatisée. Elle ne constitue pas une relecture visuelle humaine. [Journal des actions et résultats](../../tests/synthesis-qualification/preuves/006-interface-msi.jsonl) · [Banc de recette Windows](../../tests/synthesis-qualification/interface-006.ps1)

| Action exécutée dans la fenêtre réelle | Résultat observé |
|---|---|
| Renseigner les dix sources dans Assistant et invoquer une fois **Synthèse** pour chacune. | Dix résultats affichés. Le texte saisi reste identique et aucun titre ni aucune indexation ne sont demandés. |
| Ouvrir le fichier Valmont dans le sélecteur Windows et invoquer **Synthèse** dans Documents. | Résultat en 2,791 s. Les faits vérifiés sont présents et la liste des documents de session reste vide. |
| Lancer Marivelle, Montbrun et Atlas. | Marivelle affiche le mode rédigé, Montbrun le mode mixte avec deux zones extractives signalées, et Atlas le mode extractif. |
| Passer du résultat rédigé de Marivelle à **Synthèse fidèle** au clavier. | Le sélecteur affiche les extraits littéraux. Le premier essai par sélection directe dans l’arbre d’accessibilité n’avait pas trouvé l’option. Le rejeu par touches dans la vraie fenêtre réussit. [Rejeu du sélecteur](../../tests/synthesis-qualification/preuves/006-interface-modes.jsonl) |
| Ouvrir **Sources et passages exacts** et ouvrir le premier passage de Belrieu. | Panneau fermé par défaut. La citation ouverte correspond exactement à la phrase du 14 février 2028 dans la source. |
| Activer **Copier**, puis **Copier avec les sources**. | Le presse-papiers contient le résultat seul, puis le résultat et la citation exacte. Le banc rétablit le contenu précédent après chaque contrôle. |
| Lancer un long texte avec Ollama réel et invoquer **Arrêter** pendant « Réponse en cours ». | Le statut confirme l’arrêt. Le résultat précédent reste affiché après un délai d’observation de trois secondes. |
| Configurer un profil de recette dont le port local Ollama est fermé, puis synthétiser Atlas. | Studio signale l’absence de modèle vérifié et affiche le repli extractif. Le contrôle à effectuer et les mesures de 24 V et 65 °C restent présents. |
| Synthétiser 126 103 caractères dans ce profil et activer **Copier**. | « Synthèse incomplète. » apparaît dans le résultat et dans la copie. Le volet indique que seul le début du texte a été traité. |

En complément, les **90 contrôles déterministes** de fidélité et l’autotest Core ont réussi. Ces contrôles s’exécutent hors interface. Les ouvertures de fenêtre, l’activation des boutons et la lecture du presse-papiers sont attestées séparément dans le journal Windows. [Tests déterministes](../../tests/studio-summary-quality.ps1) · [Journal Windows](../../tests/synthesis-qualification/preuves/006-interface-msi.jsonl)

## Résultats, performances et comparaison

| Document | Mode dans Studio | Longueur du résultat / source | Réduction | Temps en fenêtre |
|---|---|---:|---:|---:|
| Valmont | Extractif | 274 / 318 | 13,84 % | 6,896 s |
| Belleville | Extractif | 439 / 500 | 12,20 % | 3,173 s |
| Montbrun | Mixte | 1 729 / 5 376 | 67,84 % | 5,881 s |
| Horaire court | Extractif | 43 / 43 | 0,00 % | 0,966 s |
| Rivière | Extractif | 345 / 383 | 9,92 % | 2,550 s |
| Marivelle | Rédigé | 484 / 545 | 11,19 % | 3,090 s |
| Atlas | Extractif | 511 / 504 | −1,39 % | 3,527 s |
| Nora | Extractif | 511 / 505 | −1,19 % | 2,732 s |
| Saint-Orme | Extractif | 1 374 / 3 918 | 64,93 % | 8,059 s |
| Belrieu | Extractif | 528 / 520 | −1,54 % | 3,626 s |

Le taux de synthèses entièrement rédigées est de **10 %**. Le taux de résultats contenant au moins une portion rédigée est de **20 %**. Les dix textes finaux affichés sont identiques à ceux du lot 005. Les trois résultats plus longs que leur source reprennent les phrases de la source avec des sauts de ligne supplémentaires. [Corpus commun](../../tests/synthesis-qualification/corpus-004.json) · [Résultats 005](../../tests/synthesis-qualification/preuves/005-msi.jsonl) · [Résultats 006](../../tests/synthesis-qualification/preuves/006-interface-msi.jsonl)

Le temps en fenêtre va de **0,966 à 8,059 s**, avec une médiane de **3,350 s**. Il inclut l’activation du bouton et la détection du résultat par le banc Windows. Le lot 005 mesurait directement le traitement hors interface, avec une médiane de **1,216 s**. Les points de mesure diffèrent. Ces temps ne permettent pas d’attribuer l’écart au moteur. [Mesures en fenêtre](../../tests/synthesis-qualification/preuves/006-interface-msi.jsonl) · [Mesures hors interface](../../tests/synthesis-qualification/preuves/005-msi.jsonl)

**Comparaison HP non effectuée.** Aucun accès préexistant et autorisé au HP n’a pu être vérifié. Le modèle MSI `qwen2.5:1.5b` reste la seule référence de cette recette. Les différences avec `qwen3.5:9b` ne sont pas mesurées.

## Identification de la Release testée

Empreinte SHA-256 Studio `ee0bd3efb7fc67ad8e55c4850c6792bdff815fd7a41b5843c921658ea8880e24`. Empreinte SHA-256 Core `67f25d00f990ab355ddcf8149588842bb276969612536234e50a63a97582ea9b`. [guide de compilation](../../DEMARRAGE-STUDIO.md) · [Banc de diagnostic](../../tests/synthesis-qualification/diagnostiquer-006.py)

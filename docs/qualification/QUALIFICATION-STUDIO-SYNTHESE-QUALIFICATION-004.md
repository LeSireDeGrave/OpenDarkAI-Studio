# OpenDarkAI Studio · Qualification Synthèse 004

8 décembre 2026 · Release Windows x64 du lot 003

## Verdict

**NO-GO pour valider la qualité générale du moteur.** Sur le MSI, `qwen2.5:1.5b` a produit neuf synthèses extractives et un résultat mixte sur dix textes. Les contrôles ont écarté des erreurs concrètes, dont une période inventée à Valmont et une condition sans verbe à Belleville. Des informations essentielles ont toutefois disparu des extraits de repli, et un contrôle ciblé a accepté le remplacement de **24 V par 24 A**.

**Qualification locale réalisée sur le MSI. Comparaison avec le HP non effectuée.** Aucun accès préexistant et autorisé au HP n’a pu être établi pour ce lot. Les résultats restent limités à `qwen2.5:1.5b`. [Résultats MSI et traces](../../tests/synthesis-qualification/preuves/004-msi.jsonl) · [Contrôles ciblés](../../tests/synthesis-qualification/preuves/004-relectures.jsonl)

## Résultats des dix essais

Toutes les lignes correspondent au MSI et à `qwen2.5:1.5b`, avec Ollama 0.40.21 et un contexte de 4 096 tokens. Le temps couvre le calcul des extraits, les appels réels via Core, les contrôles et la consolidation. La mesure est prise hors interface, avec un passage par document. Les longueurs mesurent le corps de la synthèse en unités UTF-16, espaces, sauts de ligne et éventuels intitulés de portions compris. La réduction vaut `100 × (source − résultat) / source`. La colonne « Corrections » compte les relances après un premier rejet. [Corpus exact](../../tests/synthesis-qualification/corpus-004.json) · [Mesures et réponses](../../tests/synthesis-qualification/preuves/004-msi.jsonl)

| Document | Source | Résultat | Réduction | Temps (s) | Mode final | Corrections | Passages sources |
|---|---:|---:|---:|---:|---|---:|---:|
| Valmont | 318 | 274 | 13,84 % | 2,955 | Extractif | 1 | 4 |
| Belleville | 500 | 439 | 12,20 % | 1,057 | Extractif | 1 | 6 |
| Montbrun | 5 376 | 1 652 | 69,27 % | 2,092 | Mixte, 2 portions extractives sur 3 | 2 | 23 |
| Horaire court | 43 | 43 | 0,00 % | 0,295 | Extractif | 1 | 1 |
| Rivière | 383 | 345 | 9,92 % | 0,861 | Extractif | 1 | 5 |
| Marivelle · conventions | 545 | 495 | 9,17 % | 1,092 | Extractif | 1 | 6 |
| Atlas · armoire de mesure | 504 | 479 | 4,96 % | 1,228 | Extractif | 1 | 7 |
| Nora · carnet rendu | 505 | 396 | 21,58 % | 0,588 | Extractif | 1 | 5 |
| Saint-Orme · halle | 3 918 | 1 304 | 66,72 % | 2,698 | Extractif | 2 | 19 |
| Belrieu · aides à la mobilité | 520 | 486 | 6,54 % | 1,126 | Extractif | 1 | 8 |

Une portion sur treize a été acceptée en rédaction. Les douze autres ont consommé chacune leur unique relance. Les 25 appels se sont achevés normalement et les 84 références correspondent caractère pour caractère à leur emplacement dans la source. Pour les dix documents, le moteur a atteint la fin du texte. La présence d’une référence exacte vérifie l’origine d’un extrait. La couverture des informations essentielles a fait l’objet de la relecture ci-dessous. [Traces des portions, candidats et références](../../tests/synthesis-qualification/preuves/004-msi.jsonl)

## Fidélité des résultats affichables

| Document | Informations essentielles présentes | Défaut constaté dans le résultat final |
|---|---|---|
| Valmont | 48 000 visiteurs, hausse de 20 %, budget de 420 000 €, six salariés et huit bénévoles, projets de 2027 soumis à l’obtention d’une subvention. | Aucun écart relevé. |
| Belleville | Dates, formulaire et attestation obligatoires, un dossier par association, plafond de 2 400 €, délai de dix jours et lieu de dépôt. | La phrase source « Si une pièce manque » rétablit le verbe absent des candidats. |
| Montbrun | Fréquentation par année, budget d’acquisition, effectifs, extension envisagée et conditionnelle, absence de contrat. | La portion rédigée généralise « le réseau ne comptabilise pas les dons dans ce budget » en « les dons ne sont pas comptabilisés ». Elle omet aussi « de commande » après « procédures ». |
| Horaire court | Fermeture de l’accueil de Valmont à 17 h le jeudi. | Aucun écart relevé. L’extrait complet est adapté à la longueur du texte. |
| Rivière | Aucun minibus acheté, projet de 2027 conditionné à l’aide de 18 000 €, transport et atelier maintenus selon les clauses, limite à la gratuité. | Aucun écart relevé. |
| Marivelle | Dates, obligation de déposer la convention, dépôt unique, copie papier conseillée, conditions de prolongation et de dérogation. | Aucun écart relevé. Le deuxième candidat rédigé contenait déjà ces informations. |
| Atlas | 24 V, 65 °C, alerte sans coupure automatique, coupure manuelle obligatoire, compatibilité requise pour le second capteur, relevé conseillé. | L’état du contrôle, « Ce contrôle reste à effectuer », est absent. |
| Nora | Découverte du carnet, piste du fleuriste, remise du carnet à la gardienne et dessin du bateau. | L’arrivée de l’écolière et la restitution du carnet disparaissent. « Elle en a décrit la couverture » suit la phrase sur la gardienne et rend l’auteur de la description ambigu. |
| Saint-Orme | Fréquentation, dates, budgets distincts et exclusions, effectifs, obligations, extension envisagée, travaux approuvés ou achevés, réservations conditionnelles. | La salle de répétition restée ouverte et son accès par la cour sont omis. |
| Belrieu | 36 examinées, 21 acceptées, 9 rejetées, plafond inchangé de 750 €, hausse à 900 € refusée, limites au remboursement et aide éventuelle liée au financement. | Le statut des autres demandes, encore à instruire, disparaît. |

Les clauses omises chez Atlas, Nora, Saint-Orme et Belrieu étaient absentes du texte envoyé au modèle et du repli final. Le filtre choisit des phrases à partir de signaux de protection, puis le repli global ajoute une sélection d’extraits. Une information peut donc être écartée avant la génération et rester absente après le repli, même quand chaque extrait cité est exact. [Portions complètes, texte envoyé et résultat final](../../tests/synthesis-qualification/preuves/004-msi.jsonl)

## Causes des 24 rejets

Le tableau donne le premier contrôle déclenché. Les autres écarts signalés viennent de la relecture des candidats. Les passages complets, les expressions normalisées, les termes mis en correspondance et les verdicts sont conservés dans la trace. Les numéros désignent la portion et la tentative au sein de chaque document. [Trace complète par tentative](../../tests/synthesis-qualification/preuves/004-msi.jsonl)

| Document · portion · tentative | Passage source concerné | Passage candidat concerné | Règle déclenchée et diagnostic |
|---|---|---|---|
| Valmont · 1 · 1 | « Six salariés et huit bénévoles assurent le fonctionnement de la médiathèque. Les projets prévus pour 2027 restent conditionnés à l’obtention d’une subvention. » | « Six salariés et huit bénévoles assurent le fonctionnement, et les projets pour 2027 sont conditionnés à une subvention. » | `Nuance`, sujet de la condition mal rattaché après fusion des propositions. Le mot « prévus » a aussi disparu. |
| Valmont · 1 · 2 | « … soit une hausse de 20 %. » | « … une hausse de 20% par rapport à l’année précédente. » | `Relations`, ajout d’une période de comparaison absente de la source. |
| Belleville · 1 · 1 et 2 | « Si une pièce manque, le dossier ne sera examiné que si… » | « Si une pièce manquante, le dossier ne sera examiné que si… » dans les deux essais. | `Grammar`, proposition conditionnelle dépourvue de verbe conjugué. |
| Montbrun · 1 · 1 et 2 | « Il a reçu 18 600 visiteurs en 2025 et 21 200 visiteurs en 2026. » | « augmentation de fréquentation de 2 600 visiteurs » puis « hausse de fréquentation de 2 600 visiteurs ». | `Values`, remplacement des deux mesures annuelles par un écart calculé, même si le calcul est exact. |
| Montbrun · 3 · 1 | « L’extension envisagée pour 2027 reste subordonnée à une subvention. » | « L’extension de 2027 est encore en projet, dépendant d’une subvention. » | `Evidence`, moins de la moitié des termes significatifs de cette phrase sont rapprochés. La relation reste compréhensible dans cet extrait. Le candidat omet aussi « envisagée » à propos de l’organisation. |
| Montbrun · 3 · 2 | « L’extension envisagée pour 2027 reste subordonnée à une subvention. » | « L’extension de 2027 est subordonnée à une subvention… » | `Nuance`, la condition est conservée et le stade « envisagée » est omis. |
| Horaire · 1 · 1 | « L’accueil de Valmont ferme à 17 h le jeudi. » | « Valmont ferme à 17 h le jeudi. » | `Evidence`, le terme « accueil » disparaît et le périmètre de la fermeture change. |
| Horaire · 1 · 2 | Même phrase source. | « Le restaurant Valmont clôture ses services à 17 heures le jeudi. » | `Evidence`, couverture lexicale insuffisante. Le restaurant est inventé. |
| Rivière · 1 · 1 | Les cinq phrases sur le minibus, l’aide, le transport, l’atelier et les inscriptions. | Les mêmes cinq phrases, aux apostrophes près. | `Compression`, aucune reformulation détectée. Candidat fidèle et extractif. |
| Rivière · 1 · 2 | « Le centre de Rivière n’a pas acheté de minibus. Il envisage un achat en 2027 uniquement si le conseil approuve une aide de 18 000 €. » | « Le centre de Rivière prévoit d’acheter un minibus en 2027 si le conseil approuve une aide de 18 000 €. » | `Nuance`, « envisage » devient « prévoit », « uniquement si » devient « si » et l’absence d’achat disparaît. |
| Marivelle · 1 · 1 | « Entre le 3 mars 2028 et le 6 avril 2028… » | « … entre le 3 mars et le 6 avril 2028… » | `Values`, l’année commune est considérée manquante sur la première date. Ce candidat omet également l’absence de prolongation approuvée et affaiblit la recommandation de copie papier. |
| Marivelle · 1 · 2 | Même intervalle source. | Même intervalle avec l’année indiquée une seule fois. | `Values`, faux rejet de l’intervalle à année commune. Répéter uniquement « 2028 » sur la première date fait accepter ce candidat complet. |
| Atlas · 1 · 1 et 2 | « Quand ce seuil est dépassé, le capteur envoie une alerte, mais le relais ne coupe pas automatiquement l’alimentation. » | « Si ce seuil est dépassé, un capteur envoie une alerte, mais le relais ne coupe pas automatiquement l’alimentation. » dans les deux essais. | `Nuance`, le « si » est reconnu comme condition ajoutée, tandis que le « quand » source ne l’est pas. Le faux signal est reproduit isolément. Ailleurs, les deux candidats attribuent les 24 V à la mesure de température et omettent l’état du contrôle de compatibilité. |
| Nora · 1 · 1 | « … il lui a expliqué qu’il n’avait jamais vu cet objet. » | « … il lui a dit qu’il ne l’avait jamais vu. » | `Nuance`, le pronom ne fournit pas les mêmes termes pour rattacher une négation sémantiquement équivalente. Le récit global reste lacunaire. |
| Nora · 1 · 2 | « Elle a cru qu’il appartenait au marchand de fleurs, mais il lui a expliqué qu’il n’avait jamais vu cet objet. » | Le candidat passe directement de la découverte du carnet à la description de la couverture et du dessin. | `Nuance`, la négation est omise avec la scène du fleuriste. |
| Saint-Orme · 1 · 1 | « Les prestataires doivent transmettre une attestation avant toute intervention sur la toiture. » | Aucun équivalent. | `Nuance`, obligation omise. |
| Saint-Orme · 1 · 2 | « Le budget 2027 des travaux de couverture est de 284 000 €. » et « Une enveloppe distincte de 32 000 € finance l’accueil provisoire. » | « … avec 32 000 € pour l’accueil provisoire et 252 000 € pour les travaux. » | `Values`, somme de 252 000 € introduite et statut distinct de l’enveloppe brouillé. Quatre agents et neuf bénévoles sont aussi omis. |
| Saint-Orme · 2 · 1 et 2 | « Il a été approuvé par le conseil le 18 novembre 2027. » | Les panneaux restent mentionnés dans les deux candidats. Leur approbation par le conseil et sa date disparaissent. | `Values`, date d’approbation absente. |
| Belrieu · 1 · 1 et 2 | « Le comité n’a pas approuvé le relèvement du plafond de 750 € à 900 €. » et « Toutes les dépenses de transport ne sont pas remboursées. » | Plafond de 750 € maintenu sans mention de 900 €. Les deux candidats affirment que les dépenses de transport ne sont pas remboursées. | `Values`, seuil proposé de 900 € omis. Les deux candidats transforment aussi une négation partielle en exclusion générale. |

Les premiers motifs se répartissent en neuf rejets de valeurs, huit de nuances, trois de rapprochement lexical, deux de grammaire, un de relation et un de reprise mot pour mot. Un même candidat peut contenir plusieurs défauts. Les huit relectures hors modèle isolent les cas limites. Une permutation fidèle des mots de l’horaire est acceptée. À l’inverse, « quand » → « si » et « n’avait jamais vu cet objet » → « ne l’avait jamais vu » déclenchent un rejet isolé. Le test `24 V` → `24 A` est accepté, car le contrôle numérique relève `24` et ne reconnaît aucune des deux unités comme telle. [Relectures ciblées](../../tests/synthesis-qualification/preuves/004-relectures.jsonl)

## Priorités proposées

1. **P0 · Protéger les unités et le périmètre des faits.** Ajouter des cas négatifs sur la substitution d’unités techniques comme V/A et sur une négation élargie à l’ensemble d’un domaine. Le candidat accepté à Montbrun fournit une régression directe pour ce second cas.
2. **P0 · Vérifier la couverture du repli.** Rejouer Atlas, Nora, Saint-Orme et Belrieu avec une sélection qui retient les états en attente, l’issue d’un récit et les phrases nécessaires pour lever les ambiguïtés de pronoms. Mesurer la longueur et vérifier chaque ajout dans la source.
3. **P1 · Traiter les équivalences isolées.** Normaliser l’année partagée dans les intervalles non ambigus. Tester les déclencheurs « quand » et « si » dans les règles techniques, ainsi que les négations pronominales. Vérifier en parallèle que les changements de conséquence, d’année ou de portée restent rejetés.
4. **P1 · Rejouer le même corpus sur le HP lorsqu’un accès autorisé est disponible.** Comparer les erreurs et les replis par document. Mesurer les temps comme une comparaison des deux configurations matérielles et logicielles. Les mesures MSI ne permettent pas d’isoler l’effet du modèle.

## Protocole et reproductibilité

- Le banc hors interface reprend le découpage, les instructions, l’unique relance et la consolidation du lot 003. Les appels ont été effectués sur le Core de la Release et le véritable Ollama local. Les verdicts proviennent du contrôleur chargé depuis la DLL Studio de la Release. Les explications détaillées viennent d’une copie instrumentée du contrôleur, avec égalité vérifiée des 25 verdicts en ligne et des huit verdicts ciblés. Les 41 contrôles déterministes du lot 003 ont aussi réussi. [Banc de qualification](../../tests/synthesis-qualification/rejouer.py) · [Hôte](../../tests/synthesis-qualification/Hote.cs.in) · [Tests du lot 003](../../tests/studio-summary-quality.ps1)
- Le corpus contient les cinq textes existants et cinq textes de recette représentatifs. Les résultats de chaque document sont ceux d’un passage unique. Le dépôt conserve le corpus fictif et les résultats de cette recette. [Corpus](../../tests/synthesis-qualification/corpus-004.json) · [Lot 003](QUALIFICATION-STUDIO-SYNTHESE-QUALITE-003.md)
- Empreinte SHA-256 Studio `b6207b02f516961405e77e54446193364f161f6e671317e0fa9d6c245304ecdd`. Empreinte SHA-256 Core `67f25d00f990ab355ddcf8149588842bb276969612536234e50a63a97582ea9b`. Digest Ollama du modèle `65ec06548149b04c096a120e4a6da9d4017ea809c91734ea5631e89f96ddc57b`.

Le corpus est conservé à l’identique. Le banc du dépôt rejoue ce corpus avec les sources et la Release compilée du commit utilisé. Les mesures de ce rapport restent celles du lot 003. [Procédure comparative](../test-hp-omen.md)

# Contrat HTTP v1

Base `http://127.0.0.1:11435/v1/` avec `Host` égal à l’autorité configurée. Chaque requête porte `Authorization: Bearer <secret>`. Les requêtes avec `Origin` ou tentative de mise à niveau sont rejetées. Les corps sont JSON UTF-8, max 256 Kio. Les identifiants documentaires, de version, d’espace et de client utilisent 1 à 64 caractères ASCII alphanumériques, tiret ou soulignement. Les limites de concurrence et d’attente sont globales au processus, l’identité et les données restent isolées.

| Méthode et route | Corps ou action | Résultat |
|---|---|---|
| GET /health | Détection Ollama sur boucle locale | Fournisseur, version et état |
| GET /providers | Inventaire des identifiants connus | `ollama-local` et `lm-studio` sont raccordés. Ce résultat décrit la prise en charge par Core. |
| GET /modes | Inventaire des modes | EXTRACTIVE, GROUNDED, GENERATIVE, DETERMINISTIC |
| GET /work | Compteurs agrégés de file et capacité, sans appel fournisseur | Actifs, admis, concurrence et places en attente configurées |
| GET /models | Inventaire Ollama historique | Nom, digest et taille |
| POST /local-ai/probe | `{provider?,endpoint?,apiToken?,inventory?,includeResidents?}` | Fournisseur, version ou protocole, inventaire et capacités si `inventory` vaut vrai (défaut). Lecture seule côté fournisseur. `includeResidents` demande les modèles chargés et le contexte exposé par le fournisseur lorsque disponible. |
| GET /resources | Lecture de l’état du service et des résidences Ollama | RAM du processus, CPU logiques, travaux actifs/admis, capacité et compteurs de l’index de l’identité. Résidences Ollama et file globales. |
| POST /chat | Conversation et sortie structurée facultative | Flux NDJSON |
| POST /embeddings | `{model?, input: string[], timeoutMs?, provider?}` | Modèle, digest, vecteurs, durée fournisseur et tokens d’entrée |
| PUT /spaces/{space}/documents/{id} | `{version,title,text,origin?,chunking?,metadata?,facts?,expectedVersion?}` | ID, version, nombres de fragments, d’embeddings calculés et de réutilisations. Remplacement atomique. |
| POST /spaces/{space}/search | `{query,top?,timeoutMs?,strategy?}` | `no_evidence` ou `unverified_evidence`, `review:human_required`, liste d’extraits et citations |
| POST /spaces/{space}/grounded | `{query,subject?,field?,claims?,timeoutMs?}` | Réponse ancrée éventuelle, états d’absence, de conflit ou de réponse non vérifiée, sources et examen des propositions |
| POST /spaces/{space}/citations/verify | `{citationId,sha256,text}` | `exact_match`, `unknown_reference` ou `unsupported_claim` |
| DELETE /spaces/{space}/documents/{id} | Suppression du document | 204 ou 404 |
| DELETE /spaces/{space} | Suppression de l’espace du client | 204 ou 404 |
| DELETE /requests/{uuid} | Annulation de cette requête pour son propriétaire | 202 ou 404 |
| POST /calculate | `{operation,left,right}`, nombres décimaux | `{result}`. Opérations `add`, `subtract`, `multiply`, `divide`. |
| POST /deterministic | Opération de calcul, conversion, date, statistique ou comparaison | `{mode:"DETERMINISTIC",result}` |
| POST /extract | `{text,sentences?}` | Premières phrases en extraits exacts, avec positions UTF-16. Aucun modèle sollicité. |

### Chat et annulation

```json
{
  "messages": [{ "role": "user", "content": "À Lormeval, une salle de douze places est fermée. Extrais la ville." }],
  "model": "qwen3.5:9b",
  "system": "Réponds uniquement à la demande.",
  "language": "fr",
  "thinking": "off",
  "context": 4096,
  "maxTokens": 256,
  "timeoutMs": 90000,
  "provider": "ollama-local",
  "schema": {"type":"object","properties":{"ville":{"type":"string"}},"required":["ville"],"additionalProperties":false}
}
```

Seul `messages` est requis. Historique fourni par le client, rôles `user` et `assistant`, dernier message de rôle `user`. Instruction système facultative dédiée, limitée à 4 000 caractères. Langue demandée par code tel que `fr` ou `en`. Fenêtre de 1 024 à 32 768, défaut 4 096. Limite de caractères prudente, aucune garantie de tokenisation exacte pour tous les textes. Sortie de 1 à 4 096 tokens et au plus la moitié de la fenêtre. `off` désactive Thinking, `on` envoie ses fragments et `hidden` les conserve hors du flux client. La limite inclut les tokens Thinking.

`temperature` est facultatif, de 0 à 1,5, avec 0 par défaut. Une valeur basse ne dispense pas de contrôler les faits. L’événement final porte `mode:GENERATIVE`.

Le client peut fournir un UUID dans `X-Request-Id`, renvoyé dans les en-têtes. Employer cet identifiant pour une annulation explicite. La fermeture du client annule également le traitement. Délai de 1 à 300 000 ms, défaut 90 s, comprenant l’attente dans la file. Défauts de démarrage : une requête active et huit en attente, réglables par `ODAI_CONCURRENCY` et `ODAI_QUEUE`. Aucune garantie d’ordonnancement strict entre identités. `executionMs` mesure la durée depuis la requête Ollama Chat, hors file et résolution des capacités.

Événements NDJSON : `delta` et `thinking` avec `text`, `structured` avec `value` et `validity:schema_only`, `done` avec motif, métriques et `review:human_required`, ou `error` avec code. Le client doit attendre `done` et contrôler `reason`, notamment `length`. Les fragments de résultat sous schéma sont retenus jusqu’à validation indépendante. Sous-ensemble JSON Schema : `type`, `properties`, `required`, `additionalProperties` booléen, `items`, `enum`. Aucun lien ou résolution de schéma distant. Rejet des mots-clés non gérés et des champs JSON dupliqués dans les objets validés. Une conformité au schéma ne prouve aucune assertion métier.

Erreurs JSON hors flux, événements `error` après début de flux. Codes principaux : 400 pour entrée invalide ou fournisseur désactivé, 401/403 pour accès refusé, 404 pour modèle, document ou requête absents, 409 pour annulation, version ou réindexation, 422 pour capacité ou entrée refusée, 429 pour saturation, 502/503 pour défaillance du fournisseur ou sortie invalide, 504 pour expiration.

### Index documentaire

L’extraction directe (`mode:EXTRACTIVE`) accepte un texte de 30 000 unités UTF‑16 et renvoie de une à cinq phrases (deux par défaut). Le découpage par ponctuation est une heuristique. L’extrait conserve les caractères source et peut être vérifié par position.

Index éphémère isolé par identité authentifiée et nom d’espace. Huit espaces maximum par identité, seize documents et 512 fragments par espace, 4 096 fragments pour le service. Un document peut contenir 30 000 unités UTF‑16. Découpage par éléments Unicode, `chunking:{size,overlap}` avec taille de 128 à 1 600 et recouvrement de zéro à la moitié. Défaut 720/80. Les fragments textuellement identiques, pour un même digest de modèle et dans un même espace, réutilisent leurs vecteurs. Plusieurs documents identiques conservent leurs identités et provenances propres. `expectedVersion` permet un remplacement conditionnel. La version cible doit différer de la version courante. `metadata` accepte 16 paires de chaînes (clés de type identifiant, valeurs de 256 caractères au plus).

`strategy` accepte `lexical`, `vector` ou `hybrid` (par défaut). Score lexical par recouvrement de termes normalisés sans accents, sans inférence linguistique. Score vectoriel par cosinus. Hybride : 0,35 lexical et 0,65 vectoriel. Un cosinus d’au moins 0,30 ou un recouvrement lexical positif peut retenir un résultat hybride. Ces seuils sont des heuristiques à calibrer. Les composantes sont exposées dans les résultats. Lexical ne requiert pas Ollama sur un index existant.

Les citations contiennent ID, version, titre, origine déclarée, métadonnées, SHA‑256 du texte UTF‑8, offset UTF‑16, longueur et extrait exact. La vérification contrôle la correspondance avec le document indexé dans l’espace authentifié, sans garantir l’origine ou la vérité d’une source. La suppression retire les données des futures recherches. Une lecture déjà en cours peut avoir pris un instantané. Le redémarrage vide l’index. La RAM et le fichier d’échange n’offrent aucune garantie d’effacement physique. Les documents ne sont jamais interprétés comme instructions par une génération dans ce parcours.

### GROUNDED

Un document peut déclarer jusqu’à 32 ancres `facts:[{subject,field,start,length}]`. Les positions UTF‑16 doivent désigner une valeur non vide de 256 unités au plus à l’intérieur d’un fragment indexé. `subject` et `field` sont des identifiants déclarés par le client. Avec ces deux sélecteurs, la réponse restitue la valeur textuelle si les ancres concordent, signale `conflicting_evidence` si elles diffèrent et `information_absent` si elles manquent. Aucune priorité de source ni équivalence sémantique implicite. Sans sélecteur, une question libre retourne les passages lexicaux et `answer_unverified` ou `information_absent`, sans produire d’affirmation.

`claims` accepte jusqu’à 20 propositions de même forme que la vérification de citation. Le résultat `exact_match` exige l’égalité de l’extrait avec la citation et son digest. Une référence inexistante, étrangère ou devenue obsolète reçoit `unknown_reference`. Un extrait modifié reçoit `unsupported_claim`. Le moteur vérifie l’appui textuel, pas l’implication sémantique générale. Le résultat est toujours soumis à validation humaine.

### DETERMINISTIC

`operation` et paramètres associés : calcul (`left,right`), `convert` (`value,from,to`), `date_add_days` (`date,days`), `date_diff_days` (`date,endDate`), `statistics` (`values`, 1 à 1 000 décimaux), `threshold` (`left,right,comparison`, avec `lt,lte,eq,gte,gt`). Unités métriques de longueur et de masse et unités de durée secondes à jours. Les dates ont le format ISO `AAAA-MM-JJ` et les différences sont signées en jours calendaires sans fuseau. Statistiques : effectif, minimum, maximum, moyenne et médiane. Aucune règle exprimée en texte libre n’est exécutée.

Les requêtes portant des en-têtes `Forwarded` ou `X-Forwarded-*` sont rejetées. À l’arrêt, les travaux fournisseur admis reçoivent un signal d’annulation. Le démarrage de test avec `--stop-on-stdin` autorise un arrêt local par stdin.

Références de l’adaptateur : [Chat Ollama](https://docs.ollama.com/api/chat) · [Embedding Ollama](https://docs.ollama.com/api/embed) · [Points d’écoute Kestrel](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/servers/kestrel/endpoints?view=aspnetcore-10.0).

### Points d’API Studio

Routes additives, soumises à l’authentification existante. `GET /v1/instance` donne `instanceId` et `studioProtocol:1`. L’identifiant change au redémarrage et permet de distinguer un index volatil perdu d’une interruption momentanée. `GET /v1/model-capabilities?model=<nom encodé>` retourne les capacités déclarées par Ollama et `canDisableThinking` (booléen ou nul si le fournisseur ne le déclare pas). La route sélectionne un modèle installé et local. Studio n’affiche en conversation que les modèles déclarant `completion`. Les routes préexistantes conservent leurs formats.

### Options IA locale par requête

`POST /chat`, `POST /embeddings`, `PUT /spaces/{space}/documents/{id}` et `POST /spaces/{space}/search` acceptent les champs facultatifs `provider`, `endpoint` et `apiToken`. Les routes documentaires acceptent aussi `model` pour les embeddings. Sans ces options, Core utilise Ollama à `http://127.0.0.1:11434/`, `qwen3.5:9b` pour la conversation et `qwen3-embedding:0.6b` pour les vecteurs. LM Studio utilise `http://127.0.0.1:1234/v1/` par défaut et exige un modèle explicite. Studio garde le jeton LM Studio en mémoire pour la session. Core le transmet uniquement à l’adresse HTTP de boucle locale de cette requête. Le transport ignore les proxys et refuse les redirections. `localhost` est normalisé en `127.0.0.1`.

La sonde renvoie `{provider,version,models:[{model,options,localVerified,context}]}`. Elle distingue notamment `provider_refused`, `provider_authentication`, `unexpected_provider` et `timeout`. Core utilise les types de l’inventaire natif LM Studio. En présence du seul inventaire compatible OpenAI, les entrées sont informatives et l’origine ainsi que les capacités restent inconnues. Le streaming SSE et les sorties structurées LM Studio passent par `/v1/chat/completions`, puis par la validation NDJSON et JSON Schema de Core. LM Studio règle le contexte au chargement du modèle. Core applique ses propres limites et peut refuser un contexte plus large que celui déclaré. LM Studio ne fournit pas de commande équivalente à `think:false` dans cet adaptateur. Le flux de raisonnement séparé reste masqué.

L’identité vectorielle combine fournisseur, adresse canonique, nom, digest et version des règles de préparation. La réutilisation tient compte du découpage. La recherche compare également la dimension. Pour LM Studio, l’empreinte s’appuie sur les métadonnées et un vecteur témoin arrondi, car l’API ne fournit pas de somme de contrôle des poids. En cas d’incompatibilité, Core renvoie `409 reindex_required`. Pour réindexer, renvoyez le texte source avec `reindex:true`, `expectedVersion` et une nouvelle `version`. Chaque document est remplacé atomiquement. La recherche vectorielle demeure bloquée tant que d’autres documents de l’espace portent des vecteurs incompatibles. Les recherches ancrées et lexicales restent disponibles.

[Inventaire natif LM Studio](https://lmstudio.ai/docs/developer/rest/list) · [Embeddings LM Studio](https://lmstudio.ai/docs/developer/openai-compat/embeddings) · [Sorties structurées LM Studio](https://lmstudio.ai/docs/developer/openai-compat/structured-output) · [LM Link et routage des modèles](https://lmstudio.ai/docs/developer/core/lmlink)

# V104 — Contrat de service (auto-entrepreneur), ancienneté du fichier RH, date de début modifiable

## 1. Nouveau type de contrat

« **Contrat de service (auto-entrepreneur)** » (code `ContratService`) s'ajoute à CDI, CDD, Stage et
ANAPEC : carte dans la fiche et dans l'écran Contrats, filtre et badge dans la liste, libellé dans le
détail. Pas de période d'essai, date de fin facultative, statut « Actif » d'emblée. Il est ajouté en fin
de liste (stocké sous le n° 4) : aucun contrat existant ne change de type.

## 2. Le fichier RH de référence met à jour les contrats

À l'import des fichiers (salariés et entrepreneurs, écran « Fichier RH de référence »), en plus des
fiches :

| Fichier | Type de contrat | Date de début du contrat |
|---|---|---|
| Salariés | « Type Contrat » : CDI ; CDD ; CI-Anapec / Anapec-CI → ANAPEC ; CDD-CDI et CI-Anapec/CDI → CDI | date d'embauche (à défaut d'ancienneté) |
| Entrepreneurs (sous-traitants) | **Contrat de service (auto-entrepreneur)** | date d'entrée (à défaut d'ancienneté) |

- Le contrat concerné est le plus récent de la personne ; s'il n'y en a pas, il est créé (date de fin =
  date de sortie du fichier, statut Expiré si la sortie est passée).
- Tous les types du fichier des salariés fourni sont reconnus (CDI 203, CDD 66, CI-Anapec 26, CDD-CDI 21,
  Anapec-CI 2, CI-Anapec/CDI 2) ; la ligne sans type garde son contrat tel quel.
- Les 27 personnes du fichier des entrepreneurs sont reconnues comme sous-traitants (registre national
  renseigné) et passent en contrat de service.
- L'aperçu de l'analyse montre ces changements (« Contrat — type », « Contrat — date de début »,
  « Contrat créé ») ; ils sont journalisés avec l'import et **annulables** comme le reste (un contrat
  modifié à la main depuis l'import est conservé ; un contrat créé par l'import est retiré).

## 3. Date d'ancienneté : celle du fichier pour les congés

La date du compte qui sert aux congés (6 mois d'ancienneté minimum, bonus de 1,5 jour tous les 5 ans) et
à l'annuaire est désormais la **date d'ancienneté** du fichier (avant : la date d'embauche). Elle est
écrasée à chaque import par la valeur du fichier.

Côté congés, quand cette date change, le **droit annuel de l'année en cours est recalculé** (bonus) ; les
jours déjà pris restent comptés. Sur le fichier des salariés fourni, 21 personnes changent de tranche de
bonus (ancienneté réelle plus ancienne que l'embauche) ; aucune ne change d'éligibilité (6 mois).

## 4. Date de début modifiable à la main

Dans la fiche employé (et l'écran Contrats), la date de début du contrat n'est plus grisée en
modification : elle se corrige à la main (la fin de période d'essai suit). Un nouvel import du fichier RH
la remet à la date du fichier.

## Ce qui ne change pas

Contrats existants (hors les personnes présentes dans les fichiers importés), import des liaisons HTEL,
planning, présences, paie. Aucune table modifiée (le type est un entier, la nouvelle valeur 4 s'ajoute).

## Tests

- `ContratServiceV104Tests.cs` : 22 tests — types des fichiers RH, libellés, cible salarié / sous-traitant,
  création, mise à jour, ré-import sans effet, annulation, date corrigée à la main remise par le fichier.
- `FichesReferenceV63Tests.cs` : la date du compte suit l'ancienneté du fichier.
- `AncienneteSoldeV104Tests.cs` (congés) : droit annuel recalculé, jours pris conservés.
- `contrat-service.v104.spec.ts` : libellés, date de fin facultative, pas de période d'essai.

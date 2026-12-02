# v111 — Changer le statut d'un congé validé

Dans **Historique des congés › Modifier la demande de congé**, un congé **validé** ou **suspendu** affiche un choix de statut. Il ne s'enregistre qu'après « Enregistrer ».

| Choix | Ce qui se passe |
|---|---|
| **Suspendu** | Congé gelé : il est retiré du planning et ses jours sont rendus au solde (congé annuel). Il peut repasser en « Validé ». |
| **Validé** (depuis Suspendu) | Réactivation : les jours sont de nouveau décomptés et le congé revient au planning. Les contrôles d'une validation s'appliquent : mois interdits, quota de la cellule, chevauchement, solde suffisant. |
| **À confirmer plus tard** | La demande revient **en attente** dans « Validation des congés » : jours rendus et retrait du planning si elle était validée. Elle reprend à l'étape superviseur ; si elle avait été validée directement par les RH, elle revient à l'étape RH. Le responsable est prévenu par e-mail. |
| **Annulé** | Annulation définitive : jours rendus et retrait du planning si le congé était validé. Ses jours étaient déjà rendus s'il était suspendu. |

- **L'employé est prévenu** par une notification et un e-mail : « Congé suspendu », « Congé à confirmer », « Congé validé » ou « Congé annulé », avec la période, l'auteur et le commentaire.
- Chaque changement est inscrit dans l'**historique de la demande** (actions Suspension, Reactivation, RemiseEnAttente, AnnulationResponsable) et dans le **journal d'actions**.
- **Droit** : le même que pour modifier les dates, « Modifier les demandes de congé › Agir », dans le périmètre du compte (toute l'entreprise, ou son équipe). Il est ouvert par défaut à l'Admin et aux RH. Pour les superviseurs, il s'accorde dans « Accès par rôle ».
- **Un congé suspendu** n'occupe ni la période, ni le quota de la cellule. Il est contrôlé de nouveau s'il est réactivé.
- **Les dates** ne se modifient pas en même temps qu'un changement de statut, ni pour un congé suspendu.
- **Technique** :
  - nouveau statut `Suspendue` (6), sans changement de table ;
  - `PUT /api/conges/{id}/statut` ;
  - le planning suit par les messages existants (« refus » : absence retirée ; « validé » : absence posée).
- **Services reconstruits** : conge-backend, planning-backend (textes des notifications) et planning-frontend.

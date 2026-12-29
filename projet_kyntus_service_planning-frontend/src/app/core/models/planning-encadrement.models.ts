/** v100 — Planning managérial (encadrement), un par pôle (API /api/planning/encadrement). */

export type EncadrementStatut = 'Travail' | 'Repos' | 'Conge' | 'Ferie';

export interface PoleEncadrementDto {
  id: number;
  nom: string;
  /** v101 — Contrat du pôle (annuaire), null s'il est inconnu. */
  contrat?: string | null;
  /** v101 — « Contrat › Pôle ». */
  libelle?: string;
}

export interface PolesEncadrementDto {
  /** v116 — Plannings visibles : Encadrement (0), Formation (-1), Qualité (-2). */
  poles: PoleEncadrementDto[];
  peutModifier: boolean;
  peutConfigurer: boolean;
  /** v116 — Admin : désigne les responsables des plannings Formation et Qualité. */
  peutDesignerResponsables?: boolean;
}

/** v116 — Responsable (superviseur) d'un planning Formation / Qualité. */
export interface ResponsableEncadrementDto {
  userId: number;
  nom: string;
  role: string | null;
}

export interface ResponsablesEncadrementDto {
  responsables: ResponsableEncadrementDto[];
  /** Superviseurs qu'on peut désigner (Admin seulement). */
  candidats: ResponsableEncadrementDto[];
}

export interface HoraireEncadrementDto {
  id: number | null;
  libelle: string;
  /** « HH:mm » */
  debut: string;
  fin: string;
  minSemaine: number;
  minSamedi: number;
  ordre: number;
  /** v147 — Début de la pause (« HH:mm »), affiché sous l'arrivée ; facultatif. */
  pause?: string | null;
  /** v204 — Activité de l'horaire (« Support technicien »…) ; vide : commun à l'équipe. */
  activite?: string | null;
}

/** v147 — Samedi d'un membre : groupe G1 / G2, tous, à tour de rôle (un par samedi), jamais. */
export type ModeSamedi = 'Groupe' | 'Tous' | 'TourDeRole' | 'Jamais';

export interface MembreEncadrementDto {
  userId: number;
  nom: string;
  role: string | null;
  /** 1 ou 2 : groupe du samedi (un samedi sur deux). */
  groupeSamedi: number;
  /** v101 — Activité (cellule) de la personne dans le pôle : sa couleur dans le tableau. */
  activite?: string | null;
  /** v116 — Horaire fixe (superviseurs) : tenu chaque jour travaillé, sans rotation. */
  horaireFixeId?: number | null;
  /** v147 */
  modeSamedi?: ModeSamedi | null;
  /** v147 — Alterne son horaire fixe avec cette personne, une semaine sur deux. */
  alterneAvecUserId?: number | null;
  /** v204 — Activité tenue dans ce planning : la personne tourne sur les horaires de cette activité. */
  activitePlanning?: string | null;
}

export interface CandidatEncadrementDto {
  userId: number;
  nom: string;
  role: string | null;
  rattachement: string;
  duPole: boolean;
  activite?: string | null;
  /** v177 — Équipe dans laquelle la personne figure déjà (seul l'Admin l'en déplace). */
  autreEquipe?: string | null;
}

export interface ConfigEncadrementDto {
  poleId: number;
  horaires: HoraireEncadrementDto[];
  membres: MembreEncadrementDto[];
}

export interface CaseEncadrementDto {
  jour: string;
  horaireId: number | null;
  /** Vide si la semaine n'est pas générée. */
  statut: EncadrementStatut | '';
  manuel: boolean;
  /** v101 — Heures saisies à la main (« HH:mm »), sinon celles de l'horaire. */
  debut?: string | null;
  fin?: string | null;
}

export interface LigneEncadrementDto {
  userId: number;
  nom: string;
  role: string | null;
  groupeSamedi: number;
  cases: CaseEncadrementDto[];
  ouvertures: number;
  finsDeService: number;
  /** v101 */
  activite?: string | null;
  /** v101 — Horaire tenu cette semaine (rotation hebdomadaire) et celui de la dernière semaine travaillée. */
  horaireSemaineId?: number | null;
  horairePrecedentId?: number | null;
  /** v116 — Le lecteur peut corriger cette ligne. */
  modifiable?: boolean;
  /** v147 */
  modeSamedi?: ModeSamedi | null;
}

export interface AlerteEncadrementDto {
  jour: string;
  horaireId: number;
  minimum: number;
  effectif: number;
}

export interface SemaineEncadrementDto {
  poleId: number;
  lundi: string;
  statut: 'Brouillon' | 'Publie' | null;
  jours: string[];
  horaires: HoraireEncadrementDto[];
  lignes: LigneEncadrementDto[];
  alertes: AlerteEncadrementDto[];
  feries: { jour: string; nom: string }[];
  ouvertureId: number | null;
  finDeServiceId: number | null;
  /** v204 — Ouvertures et fins de service, une par activité. */
  ouvertureIds?: number[] | null;
  finDeServiceIds?: number[] | null;
  /** Faux : un brouillon existe mais n'est pas encore publié pour ce lecteur. */
  visible: boolean;
  /** v116 — Générer / publier et configurer ce planning. */
  peutGenerer?: boolean;
  peutConfigurer?: boolean;
  /** v181 — Renommer / supprimer l'équipe (Admin et responsables désignés). */
  peutGererEquipe?: boolean;
  /** v116 — Toutes les lignes sont affichées (sinon les effectifs par horaire ne sont pas montrés). */
  complet?: boolean;
  /** v151 : e-mails mis en file à la publication. */
  emailsEnvoyes?: number | null;
}

export interface CaseEncadrementRequest {
  poleId: number;
  lundi: string;
  userId: number;
  jour: string;
  horaireId: number | null;
  /** Statut, ou « Auto » pour rendre la case à la génération. */
  statut: EncadrementStatut | 'Auto';
  /** v101 — Heures saisies à la main (« HH:mm »), avec ou sans horaire. */
  debut?: string | null;
  fin?: string | null;
}

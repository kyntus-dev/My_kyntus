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
  poles: PoleEncadrementDto[];
  peutModifier: boolean;
  peutConfigurer: boolean;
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
}

export interface MembreEncadrementDto {
  userId: number;
  nom: string;
  role: string | null;
  /** 1 ou 2 : groupe du samedi (un samedi sur deux). */
  groupeSamedi: number;
  /** v101 — Activité (cellule) de la personne dans le pôle : sa couleur dans le tableau. */
  activite?: string | null;
}

export interface CandidatEncadrementDto {
  userId: number;
  nom: string;
  role: string | null;
  rattachement: string;
  duPole: boolean;
  activite?: string | null;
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
  /** Faux : un brouillon existe mais n'est pas encore publié pour ce lecteur. */
  visible: boolean;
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

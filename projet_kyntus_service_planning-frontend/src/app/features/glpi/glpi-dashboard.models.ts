/** Dashboard GLPI — formes renvoyées par /api/glpi (lecture seule, aucune donnée sur les demandeurs). */

export interface GlpiEtat {
  configure: boolean;
  luLe: string | null;
  actualisationSecondes: number;
  erreur: string | null;
  groupeSupport: string;
  urlWeb: string | null;
}

export interface GlpiKpis {
  nonResolus: number;
  enCours: number;
  enAttente: number;
  resolus: number;
  resolusNonClos: number;
  clos: number;
  dureeMoyenneJours: number | null;
  dureeMedianeJours: number | null;
  incidents: number;
  demandes: number;
  crees: number;
}

export type PasGlpi = 'heure' | 'jour' | 'semaine' | 'mois';

export interface GlpiCompte { cle: string; libelle: string; tickets: number }
export interface GlpiPas { debut: string; crees: number; resolus: number; clos: number }
export interface GlpiTechnicien { id: number; nom: string; resolus: number; clos: number; tous: number }
export interface GlpiCategorie { id: number; libelle: string; incidents: number; pourcentage: number }

export interface GlpiTableau {
  etat: GlpiEtat;
  periode: { debut: string; fin: string; pas: PasGlpi };
  kpis: GlpiKpis;
  parEtage: GlpiCompte[];
  parStatut: GlpiCompte[];
  evolution: GlpiPas[];
  supportIt: GlpiTechnicien[];
  categoriesIncidents: { total: number; categories: GlpiCategorie[] };
  options: {
    etages: { cle: string; libelle: string }[];
    statuts: { cle: string; libelle: string }[];
    categories: { id: number; libelle: string }[];
    techniciens: { id: number; nom: string }[];
  };
}

export interface GlpiTicket {
  id: number;
  titre: string;
  creation: string;
  resolution: string | null;
  cloture: string | null;
  statut: string;
  statutCle: string;
  type: string;
  categorie: string;
  etage: string;
  technicien: string | null;
}

export interface GlpiListe { total: number; tickets: GlpiTicket[]; etat: GlpiEtat }

export interface GlpiFiltres {
  debut: string;
  fin: string;
  etage: string | null;
  type: 1 | 2 | null;
  statut: string | null;
  categorie: number | null;
  technicien: number | null;
}

/** v93d — alertes mail sur les nouveaux tickets GLPI (réglages gardés par le service GLPI de My Kyntus). */
export interface GlpiAlerteJournal {
  le: string;
  ticketId: number;
  titre: string;
  motifs: string;
  envoye: boolean;
  statut: string;
}

export interface GlpiAlertes {
  active: boolean;
  destinataires: string[];
  motsCles: string[];
  profilRh: string;
  mailConfigure: boolean;
  expediteur: string | null;
  peutConfigurer: boolean;
  modifiePar: string | null;
  modifieLe: string | null;
  derniereVerification: string | null;
  erreur: string | null;
  journal: GlpiAlerteJournal[];
}

export interface GlpiReglagesAlertes {
  active: boolean;
  destinataires: string[];
  motsCles: string[];
}

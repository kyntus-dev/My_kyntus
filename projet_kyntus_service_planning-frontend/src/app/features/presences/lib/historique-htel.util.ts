/** v125 — Reprise de l'historique du calendrier de présence HTEL (tableaux des présences, manquements, paie). */

export interface ExemplePresenceHtel { agent: string; jour: string; avant: string; apres: string }
export interface AgentHtelNonRattache { htelId: number; nom: string; journees: number; raison: string }
export interface CodeHtelInconnu { code: string; libelle?: string | null; journees: number }

export interface ImportPresencesHtelRapport {
  annee: number;
  appliquee: boolean;
  le: string;
  agentsHtel: number;
  agentsRattaches: number;
  journeesHtel: number;
  joursCrees: number;
  joursMisAJour: number;
  joursRetires: number;
  joursDejaSaisisMyKyntus: number;
  joursHorsContrat: number;
  joursPaieValidee: number;
  manquementsAjoutes: number;
  manquementsRetires: number;
  evpAjoutes: number;
  evpRetires: number;
  nonRattaches: AgentHtelNonRattache[];
  codesInconnus: CodeHtelInconnu[];
  exemples: ExemplePresenceHtel[];
  erreurs: string[];
}

export interface AnnulationPresencesHtelRapport { annee: number; jours: number; manquements: number; evp: number; joursPaieValidee: number }

export interface LigneResume { libelle: string; valeur: string; ton: 'ok' | 'warn' | 'neutre' }

/** Lignes du bilan, dans l'ordre de lecture (ce qui est écrit, puis ce qui est laissé et pourquoi). */
export function resumeHistoriqueHtel(r: ImportPresencesHtelRapport): LigneResume[] {
  const v = (fait: string, prevu: string) => (r.appliquee ? fait : prevu);
  return [
    { libelle: 'Agents HTEL reliés à MyKyntus', valeur: `${r.agentsRattaches} / ${r.agentsHtel}`, ton: r.agentsRattaches < r.agentsHtel ? 'warn' : 'ok' },
    { libelle: 'Journées HTEL lues (passées)', valeur: String(r.journeesHtel), ton: 'neutre' },
    { libelle: v('Journées ajoutées au tableau', 'Journées à ajouter au tableau'), valeur: String(r.joursCrees), ton: 'ok' },
    { libelle: v('Journées reprises mises à jour', 'Journées reprises à mettre à jour'), valeur: String(r.joursMisAJour), ton: 'neutre' },
    { libelle: v('Journées reprises retirées (plus dans HTEL)', 'Journées reprises à retirer (plus dans HTEL)'), valeur: String(r.joursRetires), ton: r.joursRetires ? 'warn' : 'neutre' },
    { libelle: v('Manquements ajoutés', 'Manquements à ajouter'), valeur: String(r.manquementsAjoutes), ton: 'ok' },
    { libelle: v('Éléments de paie ajoutés', 'Éléments de paie à ajouter'), valeur: String(r.evpAjoutes), ton: 'ok' },
    { libelle: 'Déjà saisies dans MyKyntus (gardées)', valeur: String(r.joursDejaSaisisMyKyntus), ton: 'neutre' },
    { libelle: 'Hors contrat (motif non repris)', valeur: String(r.joursHorsContrat), ton: r.joursHorsContrat ? 'warn' : 'neutre' },
    { libelle: 'Période de paie validée (non touchée)', valeur: String(r.joursPaieValidee), ton: r.joursPaieValidee ? 'warn' : 'neutre' },
  ];
}

/** Années proposées : de l'année courante à 2024 (la plus récente d'abord). */
export function anneesHistorique(courante = new Date().getFullYear()): number[] {
  const out: number[] = [];
  for (let a = courante; a >= Math.min(2024, courante); a--) out.push(a);
  return out;
}

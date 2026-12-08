/**
 * v119 — Congés HTEL à venir : formes de l'API MyKyntus et fonctions pures d'affichage.
 * Tout vient du serveur (périodes déclarées « Congés payés » dans le calendrier de présence HTEL).
 */
import { formatJour, formatJours, type ImportHtelPersonne } from './import-htel.util';

export interface CongeHtelAVenir { nom: string; du: string; au: string; jours: number }

export interface SynchroHtelAVenirRapport {
  le: string;
  appliquee: boolean;
  automatique: boolean;
  fichesHtel: number;
  periodesAVenir: number;
  dejaPresents: number;
  ajoutes: CongeHtelAVenir[];
  retires: CongeHtelAVenir[];
  dejaDansMyKyntus: CongeHtelAVenir[];
  nonRattachees: ImportHtelPersonne[];
  erreurs: string[];
  /** v121 — congés pris en compte : ceux qui se terminent depuis cette date (1er janvier de l'an dernier). */
  depuisLe?: string | null;
  /** v121 — congés déjà synchronisés renvoyés au planning (réconciliation). */
  reconfirmes?: number;
  /** v124 — congés repris chez un autre agent que celui de la liaison HTEL, replacés chez le bon. */
  reattribues?: CongeHtelAVenir[] | null;
}

export interface SynchroHtelAVenirEtat {
  auto: boolean;
  cleInterne: boolean;
  derniereLe: string | null;
  derniereAutomatique: boolean | null;
  derniersAjoutes: number | null;
  derniersRetires: number | null;
  dernieresErreurs: number | null;
}

/** « Jean DUPONT — du 08/12/2026 au 12/12/2026 (5 j) ». */
export function ligneConge(c: CongeHtelAVenir): string {
  const jours = c.jours > 0 ? ` (${formatJours(c.jours)})` : '';
  return `${c.nom} — du ${formatJour(c.du)} au ${formatJour(c.au)}${jours}`;
}

/** Lignes du résumé, dans l'ordre d'affichage. */
export function resumeAVenir(r: SynchroHtelAVenirRapport): { libelle: string; valeur: string; ton?: 'ok' | 'warn' | 'neutre' }[] {
  const jours = r.ajoutes.reduce((s, c) => s + c.jours, 0);
  return [
    { libelle: r.appliquee ? 'Congés ajoutés' : 'Congés à ajouter', valeur: `${r.ajoutes.length} (${formatJours(jours)})`, ton: 'ok' },
    { libelle: r.appliquee ? 'Congés retirés (plus dans HTEL)' : 'Congés à retirer (plus dans HTEL)', valeur: String(r.retires.length), ton: r.retires.length ? 'warn' : 'neutre' },
    { libelle: 'Déjà synchronisés', valeur: String(r.dejaPresents), ton: 'neutre' },
    { libelle: 'Déjà demandés dans MyKyntus (MyKyntus fait foi)', valeur: String(r.dejaDansMyKyntus.length), ton: 'neutre' },
    { libelle: r.depuisLe ? `Périodes lues dans HTEL depuis le ${formatJour(r.depuisLe)} (agents rattachés)` : 'Périodes lues dans HTEL (agents rattachés)',
      valeur: `${r.periodesAVenir} sur ${r.fichesHtel} fiche(s)`, ton: 'neutre' },
    ...(r.appliquee && r.reconfirmes ? [{ libelle: 'Déjà synchronisés, renvoyés au planning', valeur: String(r.reconfirmes), ton: 'neutre' as const }] : []),
    ...(r.reattribues?.length ? [{ libelle: r.appliquee ? 'Replacés chez le bon agent' : 'À replacer chez le bon agent', valeur: String(r.reattribues.length), ton: 'warn' as const }] : []),
    { libelle: 'Fiches avec congés à venir non rattachées', valeur: String(r.nonRattachees.length), ton: r.nonRattachees.length ? 'warn' : 'neutre' },
  ];
}

/** « Dernière synchronisation : 04/12/2026 à 10:15 (automatique) — 3 ajouté(s), 1 retiré(s) ». */
export function texteDerniere(e: SynchroHtelAVenirEtat | null): string {
  if (!e?.derniereLe) return 'Aucune synchronisation enregistrée.';
  const d = new Date(e.derniereLe);
  const p = (n: number) => String(n).padStart(2, '0');
  const quand = Number.isNaN(d.getTime())
    ? e.derniereLe
    : `${p(d.getDate())}/${p(d.getMonth() + 1)}/${d.getFullYear()} à ${p(d.getHours())}:${p(d.getMinutes())}`;
  const mode = e.derniereAutomatique ? 'automatique' : 'manuelle';
  const erreurs = e.dernieresErreurs ? `, ${e.dernieresErreurs} point(s) à vérifier` : '';
  return `Dernière synchronisation : ${quand} (${mode}) — ${e.derniersAjoutes ?? 0} ajouté(s), ${e.derniersRetires ?? 0} retiré(s)${erreurs}.`;
}

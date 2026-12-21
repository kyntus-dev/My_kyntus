import type {
  PointageEquipeLigneDto,
  PointageJourDto,
  PointageJourStatut,
  PointageSuiviDto,
} from '../../../core/models/pointage.models';

/** Durée en minutes → « 00:21 » (heures:minutes), comme HTEL. */
export function formatDuree(minutes: number): string {
  const m = Math.max(0, Math.round(minutes || 0));
  return `${String(Math.floor(m / 60)).padStart(2, '0')}:${String(m % 60).padStart(2, '0')}`;
}

const ymd = (d: Date): string =>
  `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;

export type PeriodePreset = 'mois' | 'mois-precedent' | 'semaine' | 'paie' | 'paie-precedente';

/**
 * Bornes d'une période usuelle (la période en cours s'arrête à aujourd'hui).
 * Période de paie : du 24 au 23 du mois suivant — c'est la période de compensation des heures.
 */
export function periode(preset: PeriodePreset, now = new Date()): { du: string; au: string } {
  if (preset === 'paie' || preset === 'paie-precedente') {
    const debut = now.getDate() >= 24
      ? new Date(now.getFullYear(), now.getMonth(), 24)
      : new Date(now.getFullYear(), now.getMonth() - 1, 24);
    if (preset === 'paie') return { du: ymd(debut), au: ymd(now) };
    const precedent = new Date(debut.getFullYear(), debut.getMonth() - 1, 24);
    return { du: ymd(precedent), au: ymd(new Date(debut.getFullYear(), debut.getMonth(), 23)) };
  }
  if (preset === 'mois-precedent') {
    const debut = new Date(now.getFullYear(), now.getMonth() - 1, 1);
    const fin = new Date(now.getFullYear(), now.getMonth(), 0);
    return { du: ymd(debut), au: ymd(fin) };
  }
  if (preset === 'semaine') {
    const lundi = new Date(now.getFullYear(), now.getMonth(), now.getDate() - ((now.getDay() + 6) % 7));
    return { du: ymd(lundi), au: ymd(now) };
  }
  return { du: ymd(new Date(now.getFullYear(), now.getMonth(), 1)), au: ymd(now) };
}

export const STATUT_LABELS: Record<PointageJourStatut, string> = {
  AHeure: 'À l’heure',
  Retard: 'Retard',
  // v70 : libellé de l'écran (journée calculée sur les seuls pointages, hors solde).
  PointageManquant: 'Manque de pointage',
  EnCours: 'En cours',
  SansPointage: 'Sans pointage',
  SansPlanning: 'Sans planning',
  Conge: 'Congé',
  Ferie: 'Férié',
  Repos: '—',
  AVenir: 'À venir',
  // v65 : journée travaillée et pointée hors planning (samedi non planifié, jour de repos travaillé).
  HeuresSupplementaires: 'Heures supplémentaires',
  // v67 : récupération du planning IT, déduite des heures supplémentaires.
  Recup: 'Récup',
};

/** v185 — Libellé des motifs d'absence (tableau de présence, congés). */
export const ABSENCE_LABELS: Record<string, string> = {
  ABS: 'Absence autorisée',
  'ABS N': 'Absence non autorisée',
  AM: 'Arrêt maladie',
  AR: 'Ne travaille plus',
  AT: 'Accident du travail',
  CP: 'Congé payé',
  CSS: 'Congé sans solde',
  DF: 'Deuil familial',
  ENF: 'Enfant malade',
  MAT: 'Maternité',
  PAT: 'Paternité',
  REC: 'Récupération',
};

/** v185 — Libellé du statut d'un jour : le motif d'absence remplace « Congé » quand il est connu. */
export function libelleStatut(j: { statut: PointageJourStatut; absence?: string | null }): string {
  if (j.statut === 'Conge' && j.absence) return ABSENCE_LABELS[j.absence] ?? j.absence;
  return STATUT_LABELS[j.statut];
}

export function statutClass(statut: PointageJourStatut): string {
  switch (statut) {
    case 'Retard': return 'pt-s-retard';
    case 'PointageManquant': return 'pt-s-manquant';
    case 'SansPointage': return 'pt-s-absent';
    case 'AHeure': return 'pt-s-ok';
    // v65 : heures faites en plus du planning — mises en valeur comme une journée à l'heure.
    case 'HeuresSupplementaires': return 'pt-s-ok';
    case 'Conge':
    case 'Recup':
    case 'Ferie': return 'pt-s-conge';
    default: return 'pt-s-neutre';
  }
}

/** « lun 05/10 » */
export function jourLabel(iso: string): string {
  const [y, m, d] = iso.slice(0, 10).split('-').map(Number);
  const date = new Date(y, m - 1, d);
  const jours = ['dim', 'lun', 'mar', 'mer', 'jeu', 'ven', 'sam'];
  return `${jours[date.getDay()]} ${String(d).padStart(2, '0')}/${String(m).padStart(2, '0')}`;
}

const jj = (iso: string) => {
  const [, m, d] = iso.slice(0, 10).split('-');
  return `${d}/${m}`;
};

/** Messages de synthèse en tête de « Mon suivi » (même esprit que HTEL). */
export function messagesSuivi(s: PointageSuiviDto): { niveau: 'info' | 'alerte'; titre: string; texte: string }[] {
  const out: { niveau: 'info' | 'alerte'; titre: string; texte: string }[] = [];
  const t = s.totaux;
  if (t.joursPointageManquant.length) {
    out.push({
      niveau: 'info',
      titre: `Manque de pointage sur ${t.joursPointageManquant.length} journée(s)`,
      texte: `${t.joursPointageManquant.map(jj).join(', ')}. Seules les heures pointées sont affichées ; ces journées ne comptent pas `
        + 'dans le solde d’heures. Vigilance sur les pointages à venir.',
    });
  }
  if (t.joursEnRetard) {
    out.push({
      niveau: 'alerte',
      titre: `Retard sur ${t.joursEnRetard} journée(s) sur ${t.joursPointes}`,
      texte: `Cumul de ${formatDuree(t.retardTotalMinutes)} (retard d’entrée et dépassement de pause). `
        + `Une arrivée dans les ${s.toleranceMinutes} minutes qui suivent l’heure de planning n’est jamais comptée ; `
        + 'au-delà, c’est le retard entier qui est retenu.',
    });
  }
  if (t.joursProductionCalculee) {
    const ecart = (t.productionMinutes ?? 0) - (t.productionPrevueMinutes ?? 0);
    out.push({
      niveau: ecart < 0 ? 'alerte' : 'info',
      titre: `Production : ${formatDuree(t.productionMinutes ?? 0)} sur ${t.joursProductionCalculee} journée(s) calculée(s)`,
      texte: t.productionPrevueMinutes
        ? `Production prévue sur ces journées : ${formatDuree(t.productionPrevueMinutes)} (écart ${formatEcart(ecart)}). `
          + 'Production = départ − arrivée − pauses pointées.'
        : 'Production = départ − arrivée − pauses pointées. Aucune production prévue (ni régime horaire ni heures de shift).',
    });
  }
  if (t.joursPointes) {
    out.push({
      niveau: 'info',
      titre: `${t.joursAHeure} journée(s) à l’heure`,
      texte: `Sur ${t.joursPointes} journée(s) calculée(s), vous êtes arrivé(e) à l’heure ${t.joursAHeure} fois.`,
    });
  }
  return out;
}

/** Barres du mini-graphique : retard par jour de retard (minutes). */
export function barresRetard(jours: readonly PointageJourDto[]): { jour: string; minutes: number }[] {
  return jours.filter((j) => j.retardTotalMinutes > 0).map((j) => ({ jour: j.jour, minutes: j.retardTotalMinutes }));
}

/** Lignes du fichier Excel de la vue équipe / RH. */
export function lignesExport(lignes: readonly PointageEquipeLigneDto[]): (string | number)[][] {
  return [
    ['Collaborateur', 'Cellule', 'Relié à la pointeuse', 'Retard total (h:mm)', 'Retard (minutes)',
      'Jours en retard', 'Jours à l’heure', 'Jours calculés', 'Pointages manquants', 'Jours sans pointage',
      'Production (h:mm)', 'Production prévue (h:mm)', 'Écart production', 'Régime horaire'],
    ...lignes.map((l) => [
      l.collaborateur, l.cellule ?? '', l.relie ? 'Oui' : 'Non', formatDuree(l.retardTotalMinutes), l.retardTotalMinutes,
      l.joursEnRetard, l.joursAHeure, l.joursPointes, l.joursPointageManquant, l.joursSansPointage,
      formatDuree(l.productionMinutes ?? 0), formatDuree(l.productionPrevueMinutes ?? 0),
      formatEcart((l.productionMinutes ?? 0) - (l.productionPrevueMinutes ?? 0)), l.regime ?? '',
    ]),
  ];
}

/** Filtre de la vue équipe : recherche et cellule. */
export function filtrerEquipe(
  lignes: readonly PointageEquipeLigneDto[],
  recherche: string,
  cellule: string,
  seulementRetards: boolean,
): PointageEquipeLigneDto[] {
  const q = recherche.trim().toLowerCase();
  return lignes.filter((l) =>
    (!q || l.collaborateur.toLowerCase().includes(q))
    && (!cellule || (l.cellule ?? '') === cellule)
    && (!seulementRetards || l.retardTotalMinutes > 0 || l.joursPointageManquant > 0));
}

// ── v11 : production, planning prévu / réalisé, audit ─────────────────────────

/** Écart signé en minutes → « +00:20 » / « −00:20 » / « 00:00 ». */
export function formatEcart(minutes: number | null | undefined): string {
  if (minutes === null || minutes === undefined) return '—';
  if (minutes === 0) return '00:00';
  return `${minutes > 0 ? '+' : '−'}${formatDuree(Math.abs(minutes))}`;
}

/** Semaine (lundi → dimanche) décalée de `decalage` semaines par rapport à `now`. */
export function semaine(decalage = 0, now = new Date()): { du: string; au: string } {
  const lundi = new Date(now.getFullYear(), now.getMonth(), now.getDate() - ((now.getDay() + 6) % 7) + 7 * decalage);
  const dimanche = new Date(lundi.getFullYear(), lundi.getMonth(), lundi.getDate() + 6);
  return { du: ymd(lundi), au: ymd(dimanche) };
}

/** Jours de la période, au format yyyy-MM-dd. */
export function joursEntre(du: string, au: string): string[] {
  const [y1, m1, d1] = du.split('-').map(Number);
  const [y2, m2, d2] = au.split('-').map(Number);
  const out: string[] = [];
  for (let d = new Date(y1, m1 - 1, d1); d <= new Date(y2, m2 - 1, d2); d.setDate(d.getDate() + 1)) out.push(ymd(d));
  return out;
}

/**
 * Journée à signaler dans la vue prévu / réalisé (retard, pointage manquant, absence).
 * Une production inférieure à la prévision n'est plus une anomalie en soi : les heures se
 * compensent sur la période de paie (voir soldesCumules).
 */
export function estAnomalie(j: PointageJourDto): boolean {
  return j.statut === 'Retard'
    || j.statut === 'PointageManquant'
    || j.statut === 'SansPointage';
}

/**
 * Compensation des heures : solde cumulé (minutes) jour après jour.
 * v71 : le solde ne repart plus de zéro le 24 — il se garde jusqu'à ce qu'il soit récupéré.
 * `report` = solde acquis avant le premier jour affiché (depuis DEBUT_SOLDE_HEURES).
 * v70 : une journée « Récup » du planning IT consomme le solde (− ses minutes), à partir de son jour ;
 * une journée en manque de pointage n'y entre pas (pas d'écart).
 */
export function soldesCumules(
  jours: readonly { jour: string; ecartProductionMinutes?: number | null; recupMinutes?: number | null }[],
  aujourdhui: string = ymd(new Date()),
  report = 0,
): Map<string, number> {
  const tri = [...jours].sort((a, b) => (a.jour < b.jour ? -1 : a.jour > b.jour ? 1 : 0));
  const out = new Map<string, number>();
  let cumul = report;
  for (const j of tri) {
    const date = j.jour.slice(0, 10);
    cumul += j.ecartProductionMinutes ?? 0;
    // v70 : Récup prise (pas une Récup encore à venir).
    if (date <= aujourdhui) cumul -= j.recupMinutes ?? 0;
    out.set(date, cumul);
  }
  return out;
}

/** v71 — Solde à la fin des journées données (report compris). */
export function soldeFinal(
  jours: readonly { jour: string; ecartProductionMinutes?: number | null; recupMinutes?: number | null }[],
  aujourdhui: string = ymd(new Date()),
  report = 0,
): number {
  let dernier = '';
  let solde = report;
  for (const [date, v] of soldesCumules(jours, aujourdhui, report)) if (date >= dernier) { dernier = date; solde = v; }
  return solde;
}

/** v71 — Veille d'une date yyyy-MM-dd. */
export function veille(date: string): string {
  const [y, m, d] = date.slice(0, 10).split('-').map(Number);
  return ymd(new Date(y, m - 1, d - 1));
}

/** Deux pointages seulement sur une journée planifiée : les pauses n'ont pas été badgées. */
export function pausesNonPointees(j: PointageJourDto): boolean {
  return j.pointages.length === 2 && !!j.planning;
}

/** Totaux de production d'un collaborateur sur la période. */
export function totauxProduction(s: PointageSuiviDto): { realisee: number; prevue: number; ecart: number; jours: number } {
  const realisee = s.totaux.productionMinutes ?? 0;
  const prevue = s.totaux.productionPrevueMinutes ?? 0;
  return { realisee, prevue, ecart: realisee - prevue, jours: s.totaux.joursProductionCalculee ?? 0 };
}

/** Lignes d'export détaillé (une ligne par jour) pour l'audit HTEL / My-Kyntus. */
export function lignesExportJours(suivis: readonly PointageSuiviDto[]): (string | number)[][] {
  const head = ['Collaborateur', 'Cellule', 'Jour', 'État', 'Source du planning', 'Arrivée prévue', 'Arrivée', 'Départ',
    'Nb pointages', 'Pointages', 'Pause prise', 'Pause autorisée', 'Retard entrée', 'Retard pause', 'Retard total',
    'Production', 'Production prévue', 'Écart production'];
  const rows = suivis.flatMap((s) => s.jours
    .filter((j) => j.statut !== 'AVenir' && j.statut !== 'Repos')
    .map((j) => [
      s.collaborateur, s.cellule ?? '', j.jour, STATUT_LABELS[j.statut],
      j.source === 'Regime' ? 'Régime horaire' : j.source === 'Planning' ? 'Planning publié' : j.source === 'PlanningIT' ? 'Planning IT' : j.source === 'PlanningManagerial' ? 'Planning managérial' : '',
      j.planning ?? '', j.arrivee ?? '', j.depart ?? '', j.pointages.length, j.pointages.join(' '),
      formatDuree(j.pauseMinutes), formatDuree(j.pauseAutoriseeMinutes),
      formatDuree(j.retardEntreeMinutes), formatDuree(j.retardPauseMinutes), formatDuree(j.retardTotalMinutes),
      j.productionMinutes == null ? '' : formatDuree(j.productionMinutes),
      j.productionPrevueMinutes == null ? '' : formatDuree(j.productionPrevueMinutes),
      formatEcart(j.ecartProductionMinutes),
    ]));
  return [head, ...rows];
}

// ── Frise de la journée (Mon suivi) ───────────────────────────────────────────

export interface SegmentJour {
  type: 'travail' | 'pause';
  de: string;
  a: string;
  /** Position et largeur en % de la plage affichée. */
  left: number;
  width: number;
}

const minutesDe = (hhmm: string): number => {
  const [h, m] = hhmm.split(':').map(Number);
  return h * 60 + m;
};

/**
 * Frise d'une journée : travail entre arrivée et sortie en pause, pauses entre deux pointages
 * intermédiaires, travail jusqu'au départ. Nombre impair : le dernier segment s'arrête au dernier pointage.
 */
export function segmentsJour(pointages: readonly string[], debutHeure = 6, finHeure = 22): SegmentJour[] {
  const plage = (finHeure - debutHeure) * 60;
  const pos = (hhmm: string) => Math.min(100, Math.max(0, ((minutesDe(hhmm) - debutHeure * 60) / plage) * 100));
  const out: SegmentJour[] = [];
  for (let i = 0; i + 1 < pointages.length; i++) {
    const de = pointages[i].slice(0, 5);
    const a = pointages[i + 1].slice(0, 5);
    const left = pos(de);
    out.push({ type: i % 2 === 0 ? 'travail' : 'pause', de, a, left, width: Math.max(0.4, pos(a) - left) });
  }
  return out;
}

/**
 * v167 — Retard d'arrivée non compté : planning envoyé à l'agent après le jour (date connue), ou jamais envoyé.
 * « 2026-11-25T13:56:01 » → « planning envoyé le 25/11 à 13h56 ».
 */
export function messageEnvoiTardif(envoyeLe: string | null | undefined): string {
  const m = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2})/.exec(envoyeLe ?? '');
  return m ? `planning envoyé le ${m[3]}/${m[2]} à ${m[4]}h${m[5]}` : 'planning jamais envoyé';
}

/** Libellé d'un pointage selon sa place dans la journée. */
export function libellePointage(index: number, total: number): 'Arrivée' | 'Départ' | 'Sortie pause' | 'Retour pause' | 'Pointage' {
  if (index === 0) return 'Arrivée';
  if (index === total - 1 && total % 2 === 0) return 'Départ';
  if (total % 2 === 1 && index === total - 1) return 'Pointage';
  return index % 2 === 1 ? 'Sortie pause' : 'Retour pause';
}

export type FiltreJours = 'tous' | 'anomalies' | 'retards' | 'manquants';

export function filtrerJours(jours: readonly PointageJourDto[], filtre: FiltreJours): PointageJourDto[] {
  switch (filtre) {
    case 'anomalies': return jours.filter(estAnomalie);
    case 'retards': return jours.filter((j) => j.retardTotalMinutes > 0);
    case 'manquants': return jours.filter((j) => j.statut === 'PointageManquant');
    default: return [...jours];
  }
}

/**
 * v154 — Nom de régime horaire à afficher sous un nom ou dans un titre : le régime par défaut
 * (« Standard 8h40 / vendredi 7h40 ») n'est jamais affiché ; les autres régimes le restent.
 */
export function regimeAffiche(nom: string | null | undefined): string | null {
  const n = (nom ?? '').trim();
  if (!n || /^standard\b/i.test(n)) return null;
  return n;
}

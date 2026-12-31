import type { EvpDto, PresenceAgentDto } from '../../../core/models/presence.models';
import { heuresElement, totauxSaisis } from './evp-heures.util';
import { dateIntegration, estJourFormation, estJourProduction, plageFormation } from './formation.util';
import { LIBELLES_RANG, REFERENTIEL, manquement, type OccurrencePenalite, type PenaliteAgent } from './manquements.util';
import { joursDeLaPeriode } from './presence.util';
import { libelleTypeFormation } from '../../../core/hr/type-formation.util';

/**
 * Export paie : reproduit le fichier « recap_absences » (mêmes colonnes, même ordre, mêmes règles).
 *
 * Règles relevées dans le fichier et vérifiées ligne à ligne :
 * - colonnes de jours : du lundi au samedi de la période (pas de dimanche) ;
 * - absences déduites : ABS N, AM, AR, CSS, MAT et (v201) ABS → « Total des absences » ;
 *   CP, DF et REC sont affichés mais ne sont pas déduits ;
 * v30 (règles validées par la direction) :
 * - paie sur 26 jours : mois complet = 26 − absences déduites ;
 *   v64 : période incomplète (entrée, sortie, intégration après formation) = jours de production
 *   réellement ouvrés (lundi-samedi, bornés à 26) − absences déduites. Le résultat est toujours un
 *   nombre entier de jours (l'ancien prorata 26 × prod ÷ jours de la période donnait 11,58) ;
 * - jours de production : entre la date d'entrée et la date de sortie, hors formation ;
 * - agent en formation : présent dans l'export, mais hors paie (0) tant qu'il n'a pas intégré la
 *   production ; intégré en cours de période : au prorata de ses jours de production ;
 * - Formation = jours lundi-samedi de formation compris dans la période ;
 * - absences comptées sur les jours de production seulement (AR : jusqu'à la sortie incluse) ;
 * - Montant pénalité = référentiel unifié des manquements (manquements.util.ts), à la place de
 *   l'ancienne règle « −50 par heure de retard cumulé » ; « Cumul retards » reste affiché.
 */
export const JOURS_PAIE = 26;
/**
 * v214 — Seuls P, CP, férié et absence partielle comptent comme travaillés : tout autre motif est déduit, y compris DF, REC,
 * AT, ENF et PAT (avant : affichés sans être déduits).
 */
export const CODES_DEDUITS = ['ABS N', 'AM', 'AR', 'CSS', 'MAT', 'ABS', 'DF', 'REC', 'AT', 'ENF', 'PAT'] as const;
export const CODES_NON_DEDUITS = ['CP'] as const;

/**
 * v61 : éléments variables de paie rangés par catégorie (une colonne de montant chacune).
 * Le type saisi décide de la catégorie ; un type personnalisé non reconnu va dans « EVP Autres ».
 */
export const CATEGORIES_EVP = [
  { colonne: 'EVP Heures supp. saisies', motifs: [/heures?\s*supp/i] },
  { colonne: 'EVP Samedis', motifs: [/samedi/i] },
  { colonne: 'EVP Primes & challenges', motifs: [/prime/i, /challenge/i] },
  { colonne: 'EVP Indemnités & rappels', motifs: [/indemnit/i, /rappel/i] },
  // v69 : « Sanctions » (fenêtre Journée) est une retenue ; « Renforts » reste dans « EVP Autres ».
  { colonne: 'EVP Retenues & avances', motifs: [/retenue/i, /avance/i, /sanction/i] },
  { colonne: 'EVP Autres', motifs: [] as RegExp[] },
] as const;

/** Index de la catégorie d'un type d'EVP (dernière catégorie : « Autres »). */
export function categorieEvp(type: string): number {
  const i = CATEGORIES_EVP.findIndex((c) => c.motifs.some((m) => m.test(type)));
  return i < 0 ? CATEGORIES_EVP.length - 1 : i;
}

/**
 * v61 : heures supplémentaires détectées au pointage (calcul serveur, PresenceRegles) : sortie après
 * la fin prévue, par tranches de 30 min, avant 21h / après 21h ; dimanche et férié : tout le temps travaillé.
 */
// v214 : « HS saisies » = heures saisies par les responsables. Total = saisies + pointage des autres jours : un jour saisi,
// c'est la saisie qui compte (jamais les deux).
export const COLONNES_HS = ['HS avant 21h (h)', 'HS après 21h (h)', 'HS dim./férié (h)', 'HS saisies (h)', 'Total HS (h)', 'Détail HS'] as const;

/** v214 : autres éléments saisis, comptés un à un. */
export const COLONNES_SAISIES = ['Renforts (nb)', 'Renforts (h)', 'Samedis saisis (nb)', 'Samedis saisis (h)', 'Challenges (nb)'] as const;

/** v61 : présences de la ligne (mois civil + décalage). */
export const COLONNES_PRESENCE = ['Jrs présents (pointage/saisie)', 'Présents par défaut (24→fin)', 'Abs. déduites avant le 1er',
  // v200 : jours passés sans pointage, sans motif et sans planning.
  'Jours vides (non payés)',
  // v206 : samedis non travaillés (planning) au milieu d'une absence.
  'Samedis off en absence (non payés)'] as const;

export const COLONNES_FIN = [
  'Formation',
  // v48 : contractuel / non contractuel (vide hors formation).
  'Type de formation',
  'Date entrée',
  'Abs. partielle',
  ...CODES_DEDUITS.map((c) => `${c} (déduit)`),
  ...CODES_NON_DEDUITS,
  ...COLONNES_PRESENCE,
  'Jrs travaillés',
  'Total des absences',
  'Cumul retards',
  'Manque de Pointage',
  'Commentaire Présence',
  'Éléments Variables de Paie',
  ...CATEGORIES_EVP.map((c) => c.colonne),
  'Total EVP',
  ...COLONNES_SAISIES,
  ...COLONNES_HS,
  'Montant pénalité',
  'Origine pénalité',
  'Sortie (AR)',
  'Statut paie',
] as const;

export interface LignePaie {
  userId: number;
  type: string;
  /** v97 — rôle de l'agent, pour filtrer l'export (pilotes par défaut). */
  role: string;
  affectation: string;
  pilote: string;
  pole: string;
  poleId: string | null;
  cellule: string;
  /** Codes des jours lundi-samedi, dans l'ordre des colonnes. */
  jours: string[];
  /** v214 : calcul des jours travaillés, écrit en clair. */
  calculJours: string;
  /** v213 : même ordre — true : P automatique (24 → fin du mois), jour pas encore arrivé. */
  joursAuto: boolean[];
  /**
   * v69 — Mode paie (mois civil + décalage) : codes des jours du 24 à la fin du mois précédent
   * (lundi-samedi). Affichés pour vérifier les absences déduites de la période 24 → 23 ; ils ne
   * servent à aucun autre calcul (jours travaillés, présences, heures supp., EVP). Vide sinon.
   */
  joursAvant: string[];
  formation: number;
  dateEntree: string;
  absPartielle: number;
  deduits: Record<(typeof CODES_DEDUITS)[number], number>;
  nonDeduits: Record<(typeof CODES_NON_DEDUITS)[number], number>;
  jrsTravailles: number;
  totalAbsences: number;
  retardMinutes: number;
  cumulRetards: string;
  manques: number;
  commentaires: string;
  evp: string;
  /** v61 : montant par catégorie d'EVP, dans l'ordre de CATEGORIES_EVP. */
  evpCategories: number[];
  totalEvp: number;
  /** v61 : jours de présence réels (pointage ou saisie) sur les jours de production. */
  joursPresents: number;
  /** v61 : jours du 24 à la fin du mois, présents par défaut (absences reportées au mois suivant). */
  presentsParDefaut: number;
  /** v61 : absences déduites du 24 du mois précédent à la veille du 1er (hors colonnes). */
  absencesAvantMois: number;
  /** v200 : jours passés du mois sans pointage, motif ni planning, retirés des jours payés. */
  joursVides: number;
  /** v206 : samedis non planifiés au milieu d'une absence de la période de référence, retirés des jours payés. */
  samedisOff: number;
  /** v61 : heures supplémentaires de la période de référence, en heures. */
  hsAvant21: number;
  hsApres21: number;
  hsDimancheFerie: number;
  /** v214 : heures supp. saisies par les responsables sur la période. */
  hsSaisies: number;
  /** Saisies + pointage des jours sans saisie. */
  hsTotal: number;
  renforts: number;
  renfortsHeures: number;
  samedisSaisis: number;
  samedisSaisisHeures: number;
  challenges: number;
  hsDetail: string;
  penalite: number;
  originePenalite: string;
  sortie: string;
  /** v30 : Production, Prorata, En formation – hors paie, Intégré en production le… */
  statutPaie: string;
  /** Jours lundi-samedi de production (base du prorata sur 26 jours). */
  joursProduction: number;
  /** v37 : en formation (hors paie), formation puis production (prorata), ou production. */
  etatFormation: EtatFormation;
  /** v48 : « Contractuel » / « Non contractuel » (vide hors formation). */
  typeFormation: string;
  /** v37 : retards et manquements pénalisés, un par ligne dans la feuille « Détail pénalités ». */
  occurrences: OccurrencePenalite[];
  /** Points à vérifier avant l'envoi (non exportés). */
  alertes: string[];
}

export type EtatFormation = 'production' | 'en-formation' | 'integre';

/**
 * v37 : couleurs de l'export (aperçu et fichier Excel) pour distinguer les agents en formation.
 * Bleu : en formation, hors paie. Vert d'eau : formation terminée pendant la période (prorata).
 */
export const COULEURS_FORMATION: Record<Exclude<EtatFormation, 'production'>, { fond: string; texte: string; libelle: string }> = {
  'en-formation': { fond: 'FFDBEAFE', texte: 'FF1E3A8A', libelle: 'En formation – hors paie (0 jour payé)' },
  integre: { fond: 'FFDDF5EF', texte: 'FF115E59', libelle: 'Formation terminée pendant la période – payé au prorata' },
};
/** Case « FOR » (jour de formation) : texte bleu, sans fond (v39 : moins de bruit visuel). */
export const COULEUR_JOUR_FORMATION = { fond: 'FFDBEAFE', texte: 'FF1D4ED8' };

/**
 * v39 : mise en forme sobre du fichier (mêmes colonnes, même ordre, mêmes valeurs).
 * Un seul accent de couleur par information : les zéros ne s'affichent pas, les absences déduites
 * et les pénalités sont en rouge, la présence « P » est discrète, les agents en formation sont teintés.
 */
export const STYLE_EXPORT = {
  police: 'Calibri',
  taille: 10,
  enteteFond: 'FF1F2937',
  enteteTexte: 'FFFFFFFF',
  trait: 'FFE5E7EB',
  discret: 'FF9CA3AF',
  rouge: 'FFB91C1C',
  /** Entier sans zéro affiché ; négatif en rouge. */
  formatCompte: '0;[Red]-0;;@',
  /** Montant : séparateur de milliers, négatif en rouge, zéro masqué. */
  formatMontant: '#,##0.##;[Red]-#,##0.##;;@',
  /** v61 : heures supplémentaires en heures décimales (1,5 = 1h30), zéro masqué. */
  formatHeures: '0.00;[Red]-0.00;;@',
  /** v69 : colonnes des jours du 24 à la fin du mois précédent (absences seulement). */
  avantEntete: 'FF6B7280',
  avantFond: 'FFF3F4F6',
} as const;

export function etatFormation(formation: number, joursProduction: number): EtatFormation {
  if (formation <= 0) return 'production';
  return joursProduction === 0 ? 'en-formation' : 'integre';
}

const pad = (n: number) => String(n).padStart(2, '0');

/** Jours du lundi au samedi de la période (colonnes du fichier). */
export function joursOuvres(du: string, au: string): string[] {
  return joursDeLaPeriode(du, au).filter((j) => {
    const [y, m, d] = j.split('-').map(Number);
    return new Date(y, m - 1, d).getDay() !== 0;
  });
}

/** En-tête d'une colonne de jour : « jeu\n01/10 ». */
export function enteteJourPaie(jour: string): string {
  const [y, m, d] = jour.split('-').map(Number);
  const court = new Date(y, m - 1, d).toLocaleDateString('fr-FR', { weekday: 'short' }).replace('.', '');
  return `${court}\n${pad(d)}/${pad(m)}`;
}

export const ddmm = (iso: string): string => {
  const [, m, d] = iso.slice(0, 10).split('-');
  return `${d}/${m}`;
};
export const ddmmyyyy = (iso: string): string => iso.slice(0, 10).split('-').reverse().join('/');

/** Cumul de retards au format « hh:mm:ss » (les heures peuvent dépasser 24). */
export function hhmmss(minutes: number): string {
  const m = Math.max(0, Math.round(minutes || 0));
  return `${pad(Math.floor(m / 60))}:${pad(m % 60)}:00`;
}


/**
 * v61 : mois civil d'une période de paie 24 → 23 (le mois du 23) : 1er → dernier jour.
 * Colonnes et présences sur ce mois ; absences, EVP et heures supplémentaires sur la période 24 → 23.
 */
export function moisCivilDePeriode(au: string): { du: string; au: string } {
  const [y, m] = au.slice(0, 10).split('-').map(Number);
  const dernier = new Date(y, m, 0).getDate();
  return { du: `${y}-${pad(m)}-01`, au: `${y}-${pad(m)}-${pad(dernier)}` };
}

/**
 * v69 — Jours lundi-samedi de la période de référence situés avant le 1er du mois civil
 * (du 24 à la fin du mois précédent). Vide si la période commence le 1er.
 */
export function joursAvantMois(du: string, mois: { du: string; au: string } | null | undefined): string[] {
  if (!mois || du.slice(0, 10) >= mois.du) return [];
  return joursOuvres(du.slice(0, 10), addJour(mois.du, -1));
}

/** v69 — En-tête d'une colonne « absences du mois précédent » : « sam\n24/10\nabs. ». */
export function enteteJourAvant(jour: string): string {
  return `${enteteJourPaie(jour)}\nabs.`;
}

/** v61 : options du mode « Mois civil + décalage ». */
export interface OptionsMoisCivil {
  /** Mois civil des colonnes (1er → fin du mois). */
  mois: { du: string; au: string };
  /** Agent lu sur la grille du mois civil (jours affichés du 1er au 23) ; à défaut, celui de la période. */
  agentMois?: PresenceAgentDto | null;
  /** v184 — Date du jour (AAAA-MM-JJ, heure locale) : les jours à venir restent vides. Défaut : aujourd'hui. */
  aujourdhui?: string;
}

/** v184 — Date locale du jour au format AAAA-MM-JJ. */
export function aujourdhuiIso(d = new Date()): string {
  const p = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}`;
}

const estSamedi = (iso: string): boolean => {
  const [y, m, d] = iso.split('-').map(Number);
  return new Date(y, m - 1, d).getDay() === 6;
};

const heures = (minutes: number) => Math.round((minutes / 60) * 100) / 100;

/** « 1h », « 1h30 », « 6h30 ». */
export function hhmm(minutes: number): string {
  const h = Math.floor(minutes / 60);
  const m = minutes % 60;
  return m ? `${h}h${pad(m)}` : `${h}h`;
}

const montantTexte = (n: number) => String(Math.round(n * 100) / 100).replace('.', ',');

/** v61 : détail des EVP regroupé par type, sans les longs commentaires (consultables dans l'écran EVP). */
export function detailEvp(elements: readonly EvpDto[]): string {
  const parType = new Map<string, EvpDto[]>();
  for (const e of elements) parType.set(e.type, [...(parType.get(e.type) ?? []), e]);
  return [...parType.entries()].map(([type, liste]) => {
    // v214 : les heures sont écrites, avec leur total.
    const total = liste.reduce((s, e) => s + (heuresElement(e) ?? 0), 0);
    const montants = liste.map((e) => {
      const h = heuresElement(e);
      const valeur = [h ? `${montantTexte(h)} h` : '', e.montant ? montantTexte(e.montant) : ''].filter(Boolean).join(' · ');
      return `${valeur || 'à valoriser'} (${ddmm(e.date)})`;
    });
    return `${type}${total ? ` = ${montantTexte(total)} h` : ''} : ${montants.join(', ')}`;
  }).join(' | ');
}

/**
 * Jours payés, toujours entiers (v64). Mois complet : forfait de 26 jours. Période incomplète : chaque
 * jour de production ouvré (lundi-samedi) compte pour un jour, sans dépasser le forfait de 26.
 * Les absences déduites (jours entiers) sont retirées ; le résultat n'est jamais négatif.
 */
export function joursPayes(joursProduction: number, joursPeriode: number, absencesDeduites: number): number {
  const production = Math.max(0, Math.trunc(joursProduction));
  const periode = Math.max(0, Math.trunc(joursPeriode));
  if (production <= 0 || periode <= 0) return 0;
  const base = production >= periode ? JOURS_PAIE : Math.min(JOURS_PAIE, production);
  return Math.max(0, base - Math.max(0, Math.trunc(absencesDeduites)));
}

/** v200 — Une suite d'au moins 6 jours vides en début ou fin de mois vaut une entrée tardive ou un départ (prorata). */
const BLOC_VIDE_PRORATA = 6;

/**
 * v200 — Jours vides, non payés : jour de production PASSÉ sans pointage, sans motif et sans planning.
 * - Au bord du mois (pas encore venu, ou plus revenu) : tout le bloc est hors production, comme avant une
 *   date d'entrée (samedis et fériés compris) → `bord`.
 * - Ailleurs : chaque jour vide du lundi au vendredi est retiré ; le samedi seulement si toute sa semaine est
 *   vide → `interieurs`. Un samedi ou un dimanche travaillé rend un jour vide de la semaine (repos).
 * Un samedi non travaillé, un férié, un jour à venir ou sans donnée n'est jamais retiré à lui seul.
 */
export function joursVidesNonPayes(
  jours: readonly string[],
  lire: (jour: string) => { code: string | null; pointages?: readonly string[] | null } | undefined,
  enProduction: (jour: string) => boolean,
  aujourdhui: string,
): { bord: number; interieurs: number; fin: string[] } {
  const jourSemaine = (j: string) => {
    const [y, m, d] = j.split('-').map(Number);
    return new Date(y, m - 1, d).getDay();
  };
  const sansRien = (j: string) => {
    const d = lire(j);
    return j < aujourdhui && !!d && !d.code && !(d.pointages?.length);
  };
  const travaille = (j: string) => {
    const d = lire(j);
    return !!d && (d.code === 'P' || (d.pointages?.length ?? 0) > 0);
  };
  const lundiDe = (j: string) => addJour(j, -((jourSemaine(j) + 6) % 7));

  const prod = jours.filter(enProduction);
  const inactif = (j: string) => sansRien(j) || (j < aujourdhui && lire(j)?.code === 'F');
  const bloc = (liste: readonly string[]) => {
    const fin = liste.findIndex((j) => !inactif(j));
    const b = fin < 0 ? liste : liste.slice(0, fin);
    return b.length >= BLOC_VIDE_PRORATA && b.some((j) => sansRien(j) && jourSemaine(j) !== 6) ? b : [];
  };
  const blocFin = [...bloc([...prod].reverse())].reverse();
  const horsProduction = new Set([...bloc(prod), ...blocFin]);
  // Repos : un jour vide rendu par samedi ou dimanche travaillé de la même semaine (jamais avant
  // la première venue ni après la dernière).
  const repos = new Set<string>();
  for (const lundi of new Set(jours.map(lundiDe))) {
    let credit = [5, 6].filter((n) => travaille(addJour(lundi, n))).length;
    for (let n = 0; n < 5 && credit > 0; n++) {
      const j = addJour(lundi, n);
      if (sansRien(j) && enProduction(j) && !horsProduction.has(j)) { repos.add(j); credit--; }
    }
  }
  const vide = (j: string) => sansRien(j) && !repos.has(j);
  const semaineVide = (samedi: string) => {
    const semaine = [1, 2, 3, 4, 5].map((n) => addJour(samedi, -n)).filter((j) => enProduction(j) && lire(j) && !horsProduction.has(j));
    return semaine.some(vide) && semaine.every((j) => vide(j) || lire(j)?.code === 'F');
  };

  const interieurs = prod.filter((j) => !horsProduction.has(j) && vide(j)
    && (jourSemaine(j) !== 6 || semaineVide(j))).length;
  return { bord: horsProduction.size, interieurs, fin: blocFin };
}

/**
 * v201 — Départ d'après le motif AR (« Ne travaille plus ») : premier jour AR après la dernière présence.
 * Un AR suivi d'une nouvelle présence (jour passé ou jour même) n'est pas un départ. null : aucun départ.
 */
export function premierJourAr(aujourdhui: string, ...agents: (PresenceAgentDto | null | undefined)[]): string | null {
  const jours = agents.flatMap((a) => a?.jours ?? []);
  const max = jours
    .filter((j) => j.jour.slice(0, 10) <= aujourdhui && j.code !== 'AR' && (j.code === 'P' || j.code === 'FOR' || (j.pointages?.length ?? 0) > 0))
    .reduce((m, j) => (j.jour.slice(0, 10) > m ? j.jour.slice(0, 10) : m), '');
  return jours
    .filter((j) => j.code === 'AR' && j.jour.slice(0, 10) > max)
    .reduce<string | null>((m, j) => (m === null || j.jour.slice(0, 10) < m ? j.jour.slice(0, 10) : m), null);
}

/**
 * v206 — Samedis que le planning ne fait pas travailler, au milieu d'une absence : les 26 jours de paie comptent les
 * samedis, ceux-ci ne sont donc pas payés. Aucun motif n'est ajouté ni demandé. Deux cas :
 * - absent le jour ouvré d'avant (vendredi) et celui d'après (lundi), fériés sautés ;
 * - toute la semaine absente (au moins 3 jours connus, aucun autre motif).
 * Un samedi planifié, travaillé, déjà renseigné (déduit par son motif) ou à venir n'est jamais retiré ici.
 */
export function samedisEnAbsence(aujourdhui: string, ...agents: (PresenceAgentDto | null | undefined)[]): string[] {
  const jours = new Map(agents.flatMap((a) => a?.jours ?? []).map((j) => [j.jour.slice(0, 10), j]));
  const motif = (j: string): string | null => {
    const d = jours.get(j);
    if (!d?.code || d.absencePartielle) return null;
    return (CODES_DEDUITS as readonly string[]).includes(d.code) ? d.code : null;
  };
  /** Premier jour ouvré non férié, en avançant ou en reculant (une semaine au plus). */
  const voisin = (samedi: string, pas: 1 | -1): string => {
    let j = addJour(samedi, pas === 1 ? 2 : -1);
    for (let n = 0; n < 4 && jours.get(j)?.code === 'F'; n++) j = addJour(j, pas);
    return j;
  };
  const res: string[] = [];
  for (const [samedi, d] of jours) {
    const [y, m, n] = samedi.split('-').map(Number);
    if (new Date(y, m - 1, n).getDay() !== 6 || samedi > aujourdhui || d.code || d.planning || d.pointages?.length) continue;
    if (!motif(voisin(samedi, -1))) continue;
    const semaine = [1, 2, 3, 4, 5].map((k) => addJour(samedi, -k)).filter((j) => jours.has(j) && jours.get(j)!.code !== 'F');
    const semaineAbsente = semaine.length >= 3 && semaine.every((j) => !!motif(j));
    if (semaineAbsente || motif(voisin(samedi, 1))) res.push(samedi);
  }
  return res.sort();
}

/** v213 — Rôle Pilote (« Employee » : ancien nom du même rôle dans l'annuaire). */
export function estPilotePaie(role: string | null | undefined): boolean {
  return ['pilote', 'employee'].includes((role ?? '').trim().toLowerCase());
}

/**
 * v213 — Arrivée constatée : sans date d'entrée (ou entrée pendant la période), au moins 6 jours vides de suite au
 * début → la personne compte à partir de son premier jour renseigné. null : rien à corriger ; « 9999-12-31 » : jamais venue.
 */
export function arriveeConstatee(
  agent: PresenceAgentDto, du: string, jours: readonly string[], lire: (j: string) => PresenceAgentDto['jours'][number] | undefined, aujourdhui: string,
): string | null {
  const entree = agent.dateEntree?.slice(0, 10) ?? null;
  if (agent.pointeuseReliee === false || (entree && entree < du)) return null;
  const suite = [...new Set(jours)].sort().filter((j) => estJourProduction(agent, j));
  const sansRien = (j: string) => { const d = lire(j); return j < aujourdhui && !!d && !d.code && !d.pointages?.length; };
  const premier = suite.findIndex((j) => !sansRien(j) && !(j < aujourdhui && lire(j)?.code === 'F'));
  const bloc = premier < 0 ? suite : suite.slice(0, premier);
  if (bloc.length < BLOC_VIDE_PRORATA || !bloc.some(sansRien)) return null;
  // Rien qu'un jour à venir après le bloc : personne n'est encore venu.
  return premier < 0 || suite[premier] >= aujourdhui ? '9999-12-31' : suite[premier];
}

export function typePaie(type: string): string {
  return type.toLowerCase().startsWith('sous') ? 'Sous-Traitant' : 'Salarié';
}

/**
 * Ligne de l'export paie. du / au = période de référence des absences, EVP et retards (24 → 23 en paie).
 * v61 : avec `civil`, colonnes et jours de production sur le mois civil (1er → fin du mois) ; du 24 à
 * la fin du mois, présent par défaut (les absences de ces jours seront déduites le mois suivant) ;
 * absences déduites sur la période 24 → 23, y compris les jours du mois précédent (hors colonnes).
 */
export function lignePaie(
  agentLu: PresenceAgentDto, evp: readonly EvpDto[], du: string, au: string, penalites?: PenaliteAgent,
  civil?: OptionsMoisCivil,
): LignePaie {
  // v201 — Après un départ (AR), plus aucun jour n'est payé, même sans date de sortie sur la fiche.
  const depart = premierJourAr(civil?.aujourdhui ?? aujourdhuiIso(), agentLu, civil?.agentMois);
  const veille = depart ? addJour(depart, -1) : null;
  const sortieFiche = agentLu.dateSortie?.slice(0, 10) ?? null;
  const departSansSortie = !!veille && (!sortieFiche || sortieFiche > veille);
  const agent: PresenceAgentDto = departSansSortie ? { ...agentLu, dateSortie: veille } : agentLu;
  const reference = joursOuvres(du, au);
  const colonnes = civil ? joursOuvres(civil.mois.du, civil.mois.au) : reference;
  const parJour = new Map(agent.jours.map((j) => [j.jour.slice(0, 10), j]));
  const parJourMois = civil?.agentMois ? new Map(civil.agentMois.jours.map((j) => [j.jour.slice(0, 10), j])) : parJour;
  const plage = plageFormation(agent);
  const aujourdhui = civil?.aujourdhui ?? aujourdhuiIso();
  const lireJour = (j: string) => parJourMois.get(j) ?? parJour.get(j);
  const entree = agent.dateEntree?.slice(0, 10) ?? null;
  // v213 : jour payé = jour de production, à partir de la date d'entrée (ou de l'arrivée constatée).
  const arrivee = arriveeConstatee(agent, du, [...reference, ...colonnes], lireJour, aujourdhui);
  const enProduction = (j: string) => estJourProduction(agent, j, plage) && (!arrivee || j >= arrivee);
  // v213 — Avant la date d'entrée, la personne était en formation : un jour présent s'affiche FOR (bleu), jamais P.
  const formeAvantEntree = (j: string, code: string) => !!entree && j < entree && code === 'P';
  const avantEntree = (j: string, code: string) => (formeAvantEntree(j, code) ? 'FOR' : code);
  /** Mois civil : jours après la période de référence (24 → fin du mois), présents par défaut. */
  const parDefaut = (j: string) => !!civil && j > au;
  // v184 : ces jours restent COMPTÉS présents par défaut, mais la case montre la réalité — le code réel une fois
  // le jour passé (P seulement s'il était présent), rien tant que le jour n'est pas arrivé.
  const reelDe = (j: string) => parJourMois.get(j)?.code ?? parJour.get(j)?.code ?? '';
  const auto = (j: string) => parDefaut(j) && enProduction(j) && j >= aujourdhui && !(j === aujourdhui && reelDe(j)) && !estSamedi(j) && reelDe(j) !== 'F';
  const joursAuto = colonnes.map(auto);
  const codes = colonnes.map((j) => {
    const reel = reelDe(j);
    if (!parDefaut(j)) return avantEntree(j, reel);
    // v213 — Présence automatique du 24 à la fin du mois : P affiché d'avance (lundi → vendredi) ; une fois le jour
    // passé, la case montre la réalité.
    if (enProduction(j)) return reel === 'F' ? 'F' : j <= aujourdhui && reel ? reel : auto(j) ? 'P' : '';
    return estJourFormation(agent, j, plage) ? 'FOR' : formeAvantEntree(j, reel) ? 'FOR' : '';
  });
  const production = colonnes.map((j) => enProduction(j));
  const joursProduction = production.filter(Boolean).length;
  // v200 : jours vides du mois (pointage d'abord : la date d'entrée seule ne suffit pas). Sans pointeuse reliée,
  // un jour vide ne prouve rien : il reste payé et la ligne est signalée.
  // v206 : samedis off (planning) au milieu d'une absence, sur la période de référence ; jamais comptés deux fois.
  // v213 : pour un pilote, le samedi off (un sur deux) est payé, même au milieu d'une absence ; seul un samedi qu'il
  // devait travailler, resté vide pendant l'absence, est retiré.
  const samedisOff = new Set(samedisEnAbsence(aujourdhui, agent, civil?.agentMois)
    .filter((j) => j >= du && j <= au && enProduction(j) && (!estPilotePaie(agent.role) || lireJour(j)?.motifManquant === true)));
  const lireVide = (j: string) => (samedisOff.has(j) ? { code: 'SAMEDI OFF' } : lireJour(j));
  const vides = joursVidesNonPayes(reference, lireVide, enProduction, aujourdhui);
  const nbVides = vides.bord + vides.interieurs;
  const sansPointeuse = agent.pointeuseReliee === false;
  const bordNonPaye = sansPointeuse ? 0 : vides.bord;
  const interieursNonPayes = sansPointeuse ? 0 : vides.interieurs;
  const joursVides = bordNonPaye + interieursNonPayes;
  // v69 : jours du 24 à la fin du mois précédent, affichés pour les absences seulement (mêmes règles
  // que leur décompte : jour de production → code réel ; jour de formation → FOR ; sinon vide).
  const joursAvant = civil
    ? joursAvantMois(du, civil.mois).map((j) => {
      const code = parJour.get(j)?.code ?? '';
      if (enProduction(j)) return code;
      return estJourFormation(agent, j, plage) ? 'FOR' : avantEntree(j, code);
    })
    : [];
  // Absences comptées sur les jours de production de la période de référence (la sortie borne les AR).
  const codesReference = civil ? reference.map((j) => parJour.get(j)?.code ?? '') : codes;
  const productionReference = civil ? reference.map((j) => enProduction(j)) : production;
  // v195 : une absence partielle pointée (arrivée tardive ou départ anticipé justifié) n'est pas une absence d'une
  // journée : jamais comptée ni déduite, quel que soit le motif saisi ; elle compte comme présence.
  const partiel = (j: string) => {
    const d = parJour.get(j) ?? parJourMois.get(j);
    // v214 : une absence partielle compte comme travaillée, pointée ou non.
    return !!d?.absencePartielle;
  };
  const compte = (code: string, jusquA?: string) => reference.filter((j, i) =>
    productionReference[i] && codesReference[i] === code && !partiel(j) && (!jusquA || j < jusquA)).length;

  // v213 : aucune présence, aucun congé payé sur toute la période ni ensuite → 0 jour, quelle que soit la longueur du mois.
  const payants = new Set<string>(['P', ...CODES_NON_DEDUITS]);
  const estPaye = (j: string) => enProduction(j) && (payants.has(lireJour(j)?.code ?? '') || partiel(j) || !lireJour(j) || j >= aujourdhui
    || (sansPointeuse && !lireJour(j)?.code));
  const unJourPaye = reference.some(estPaye) || colonnes.some((j) => j < aujourdhui && estPaye(j));

  // Bornes d'affichage (entrée, sortie) : de la période de référence à la fin du mois civil.
  const debut = du;
  const fin = civil && civil.mois.au > au ? civil.mois.au : au;
  const sortie = agent.dateSortie?.slice(0, 10) ?? null;
  const sortieDansPeriode = !!sortie && sortie >= debut && sortie <= fin;

  const formation = colonnes.filter((j, i) => (plage ? estJourFormation(agent, j, plage) || formeAvantEntree(j, reelDe(j)) : codes[i] === 'FOR')).length;

  const deduits = {
    'ABS N': compte('ABS N'),
    AM: compte('AM'),
    AR: compte('AR'),
    CSS: compte('CSS'),
    MAT: compte('MAT'),
    ABS: compte('ABS'),
    DF: compte('DF'),
    REC: compte('REC'),
    AT: compte('AT'),
    ENF: compte('ENF'),
    PAT: compte('PAT'),
  };
  const nonDeduits = { CP: compte('CP') };
  const totalAbsences = Object.values(deduits).reduce((s, v) => s + v, 0);
  // v213 — 26 jours (ou jours du 1er à la fin du mois depuis l'entrée / jusqu'à la sortie) − absences, jours vides et
  // samedis en absence du 24 au 23 : chaque jour est payé une fois et déduit une fois.
  const jrsPayes = !unJourPaye ? 0 : civil
    ? joursPayes(joursProduction, colonnes.length, totalAbsences + joursVides + samedisOff.size)
    : joursPayes(joursProduction - bordNonPaye, colonnes.length, totalAbsences + interieursNonPayes + samedisOff.size);

  const afficherEntree = !!entree && (formation > 0 || (entree >= debut && entree <= fin));
  const absencesAvantMois = civil ? CODES_DEDUITS.reduce((n, c) => n + compte(c, civil.mois.du), 0) : 0;
  const joursPresents = colonnes.filter((j, i) => production[i] && !parDefaut(j)
    && (codes[i] === 'P' || (partiel(j) && codes[i] !== 'FOR' && codes[i] !== 'F'))).length;
  const presentsParDefaut = colonnes.filter((j, i) => production[i] && parDefaut(j) && reelDe(j) !== 'F').length;

  const elements = evp
    .filter((e) => e.userId === agent.userId)
    .slice()
    .sort((a, b) => (a.date === b.date ? a.id - b.id : a.date < b.date ? -1 : 1));
  // v214 : toutes les saisies de la période sont additionnées, quel que soit le motif du jour (P, CP, vide…).
  const saisis = totauxSaisis(elements);

  // v214 : le calcul en clair (survol de « Jrs trav. »). Les jours du 24 à la fin du mois précédent ne sont jamais ajoutés.
  const base = joursProduction >= colonnes.length ? JOURS_PAIE : Math.min(JOURS_PAIE, joursProduction);
  const moins = (n: number, texte: string) => (n > 0 ? ` − ${n} ${texte}` : '');
  const calculJours = !civil ? '' : `Du ${ddmm(civil.mois.du)} au ${ddmm(civil.mois.au)} : ${base} jour(s)`
    + moins(totalAbsences - absencesAvantMois, `absence(s) du ${ddmm(civil.mois.du)} au ${ddmm(au)}`)
    + moins(absencesAvantMois, `absence(s) du ${ddmm(du)} au ${ddmm(addJour(civil.mois.du, -1))}`)
    + moins(joursVides, 'jour(s) vide(s)') + moins(samedisOff.size, 'samedi(s) au milieu d’une absence') + ` = ${jrsPayes}.`
    + ` Du ${ddmm(du)} au ${ddmm(addJour(civil.mois.du, -1))}, seules les absences sont retirées : les jours présents ne sont pas ajoutés.`
    + (presentsParDefaut > 0 ? ` Du ${ddmm(addJour(au, 1))} au ${ddmm(civil.mois.au)} : présence automatique, absences retirées le mois suivant.` : '');

  // v61 : heures supplémentaires de la période de référence, jours de production seulement.
  // v214 : un jour où des heures ont été saisies, la saisie remplace la détection du pointage.
  const joursHs = agent.jours.filter((j) => {
    const d = j.jour.slice(0, 10);
    return d >= du && d <= au && enProduction(d);
  });
  const hs = joursHs.filter((j) => !saisis.parJour.has(j.jour.slice(0, 10))).reduce((t, j) => ({
    avant: t.avant + (j.hsAvant21Minutes ?? 0),
    apres: t.apres + (j.hsApres21Minutes ?? 0),
    dimFerie: t.dimFerie + (j.hsDimancheFerieMinutes ?? 0),
  }), { avant: 0, apres: 0, dimFerie: 0 });
  const hsDetail = joursHs
    .map((j) => {
      const parts = [
        j.hsAvant21Minutes ? hhmm(j.hsAvant21Minutes) : '',
        j.hsApres21Minutes ? `${hhmm(j.hsApres21Minutes)} après 21h` : '',
        j.hsDimancheFerieMinutes ? `${hhmm(j.hsDimancheFerieMinutes)} dim./férié` : '',
      ].filter(Boolean);
      return parts.length ? { jour: j.jour.slice(0, 10), texte: `${ddmm(j.jour)} ${parts.join(' + ')}${j.finPrevue ? ` (fin prévue ${j.finPrevue})` : ''}` } : null;
    })
    .filter((x) => x !== null)
    .map((x) => (saisis.parJour.has(x.jour) ? { ...x, texte: `${x.texte} au pointage, non ajouté` } : x))
    .concat([...saisis.parJour].map(([jour, h]) => ({ jour, texte: `${ddmm(jour)} ${montantTexte(h)}h saisies` })))
    .sort((a, b) => (a.jour < b.jour ? -1 : a.jour > b.jour ? 1 : 0))
    .map((x) => x.texte)
    .join(' | ');

  const commentaires = agent.jours
    .filter((j) => j.commentaire)
    .map((j) => `${ddmm(j.jour)} : ${j.modifiePar ? `(${j.modifiePar}) ` : ''}${j.commentaire}`)
    .join(' | ');

  const totalEvp = Math.round(elements.reduce((s, e) => s + e.montant, 0) * 100) / 100;
  const evpCategories = CATEGORIES_EVP.map((_, i) => Math.round(elements
    .filter((e) => categorieEvp(e.type) === i)
    .reduce((t, e) => t + e.montant, 0) * 100) / 100);

  const retard = agent.totaux.retardRetenuMinutes;
  const alertes: string[] = [...(penalites?.alertes ?? [])];
  const nonQualifiees = deduits['ABS N'];
  if (nonQualifiees > 0) alertes.push(`${nonQualifiees} ABS N à confirmer`);
  if (agent.totaux.manquesPointage > 0) alertes.push(`${agent.totaux.manquesPointage} pointage(s) manquant(s)`);
  if (departSansSortie) alertes.push(`Ne travaille plus depuis le ${ddmm(depart!)} : date de sortie à vérifier sur la fiche`);
  else if (sortieDansPeriode) alertes.push('Sortie pendant la période');
  if (elements.some((e) => e.type.includes('à valoriser'))) alertes.push('EVP à valoriser');
  const jours6 = (l: readonly string[]) => `${l.slice(0, 6).map(ddmm).join(', ')}${l.length > 6 ? ` (+${l.length - 6})` : ''}`;
  if (saisis.aPreciser.length > 0) alertes.push(`Heures supp. à préciser : ${jours6(saisis.aPreciser)}`);
  // v214 : à vérifier par la paie, rien n'est retiré.
  const enAbsence = [...saisis.parJour.keys()].filter((j) => {
    const c = lireJour(j)?.code;
    return !!c && !['P', 'F', 'FOR'].includes(c) && !partiel(j);
  }).sort();
  if (enAbsence.length > 0) alertes.push(`Heures supp. saisies un jour de congé ou d’absence : ${jours6(enAbsence)}`);

  if (nbVides > 0) alertes.push(sansPointeuse
    ? `${nbVides} jour(s) vide(s) payé(s) : pointeuse non reliée, à vérifier`
    : `${nbVides} jour(s) vide(s) non payé(s) à vérifier`);
  // v213 : jours où la personne devait travailler, restés vides : motif demandé aux responsables, jamais rempli.
  const finPeriode = civil && civil.mois.au > au ? civil.mois.au : au;
  const sansMotif = [...new Map([...agent.jours, ...(civil?.agentMois?.jours ?? [])].map((d) => [d.jour.slice(0, 10), d])).values()]
    .filter((d) => d.motifManquant).map((d) => d.jour.slice(0, 10))
    .filter((d) => d >= du && d <= finPeriode && enProduction(d)).sort();
  if (sansMotif.length > 0) alertes.push(`Motif à saisir : ${sansMotif.slice(0, 6).map(ddmm).join(', ')}${sansMotif.length > 6 ? ` (+${sansMotif.length - 6})` : ''}`);
  if (civil && !sansPointeuse && joursProduction > 0 && vides.fin.length > 0 && colonnes.some((d) => parDefaut(d) && enProduction(d)))
    alertes.push(`Plus aucune présence depuis le ${ddmm(vides.fin[0])} : payé d’office du ${ddmm(addJour(au, 1))} au ${ddmm(civil.mois.au)}, à vérifier`);

  const integration = dateIntegration(agent);
  let statutPaie = 'Production';
  if (joursProduction === 0 && formation > 0) statutPaie = 'En formation – hors paie';
  else if (joursProduction === 0) statutPaie = 'Hors période (entrée / sortie)';
  else if (formation > 0 && integration && integration >= debut && integration <= fin)
    statutPaie = `Intégré en production le ${ddmmyyyy(integration)} (prorata)`;
  else if (joursProduction < colonnes.length) statutPaie = 'Prorata (entrée, sortie ou formation)';
  else if (joursVides > 0) statutPaie = 'Jours vides non payés';

  return {
    userId: agent.userId,
    type: typePaie(agent.type),
    role: agent.role ?? '',
    affectation: (agent.cellule ?? agent.service ?? '').toUpperCase(),
    pilote: agent.pilote ?? agent.nom,
    pole: agent.pole ?? '',
    poleId: agent.poleId,
    cellule: agent.cellule ?? '',
    jours: codes,
    joursAuto,
    calculJours,
    joursAvant,
    formation,
    dateEntree: afficherEntree ? ddmmyyyy(entree!) : '',
    absPartielle: agent.jours.filter((j) => {
      const d = j.jour.slice(0, 10);
      return j.absencePartielle && d >= du && d <= au && enProduction(d);
    }).length,
    deduits,
    nonDeduits,
    jrsTravailles: jrsPayes,
    totalAbsences,
    retardMinutes: retard,
    cumulRetards: hhmmss(retard),
    manques: agent.totaux.manquesPointage,
    commentaires,
    evp: detailEvp(elements),
    evpCategories,
    totalEvp,
    joursPresents,
    presentsParDefaut,
    absencesAvantMois,
    joursVides,
    samedisOff: samedisOff.size,
    hsAvant21: heures(hs.avant),
    hsApres21: heures(hs.apres),
    hsDimancheFerie: heures(hs.dimFerie),
    hsSaisies: saisis.heuresSupp,
    hsTotal: Math.round((heures(hs.avant + hs.apres + hs.dimFerie) + saisis.heuresSupp) * 100) / 100,
    renforts: saisis.renforts,
    renfortsHeures: saisis.renfortsHeures,
    samedisSaisis: saisis.samedis,
    samedisSaisisHeures: saisis.samedisHeures,
    challenges: saisis.challenges,
    hsDetail,
    penalite: penalites?.montant ? -penalites.montant : 0,
    originePenalite: penalites?.origine ?? '',
    sortie: departSansSortie ? `Ne travaille plus (AR) depuis le ${ddmmyyyy(depart!)} — date de sortie à vérifier`
      : sortieDansPeriode ? `Sorti le ${ddmmyyyy(sortie!)} (pendant la période) — à vérifier` : '',
    statutPaie,
    joursProduction,
    etatFormation: etatFormation(formation, joursProduction),
    typeFormation: agent.enFormation || formation > 0 ? libelleTypeFormation(agent.typeFormation) : '',
    occurrences: penalites?.occurrences ?? [],
    alertes,
  };
}

/**
 * En-têtes du fichier. v69 : `avant` = jours du 24 à la fin du mois précédent (mode paie), placés
 * avant les jours du mois et marqués « abs. » (absences seulement).
 */
export function entetesPaie(du: string, au: string, avant: readonly string[] = []): string[] {
  return ['Type', 'Affectation', 'Pilote', ...avant.map(enteteJourAvant), ...joursOuvres(du, au).map(enteteJourPaie), ...COLONNES_FIN];
}

/** Valeurs d'une ligne du fichier, dans l'ordre des en-têtes. */
export function valeursPaie(l: LignePaie): (string | number)[] {
  return [
    l.type,
    l.affectation,
    l.pilote,
    ...(l.joursAvant ?? []),
    ...l.jours,
    l.formation,
    l.typeFormation,
    l.dateEntree,
    l.absPartielle,
    ...CODES_DEDUITS.map((c) => l.deduits[c]),
    ...CODES_NON_DEDUITS.map((c) => l.nonDeduits[c]),
    l.joursPresents,
    l.presentsParDefaut,
    l.absencesAvantMois,
    l.joursVides,
    l.samedisOff,
    l.jrsTravailles,
    l.totalAbsences,
    l.cumulRetards,
    l.manques,
    l.commentaires,
    l.evp,
    ...l.evpCategories,
    l.totalEvp,
    l.renforts,
    l.renfortsHeures,
    l.samedisSaisis,
    l.samedisSaisisHeures,
    l.challenges,
    l.hsAvant21,
    l.hsApres21,
    l.hsDimancheFerie,
    l.hsSaisies,
    l.hsTotal,
    l.hsDetail,
    l.penalite,
    l.originePenalite,
    l.sortie,
    l.statutPaie,
  ];
}

/**
 * Nom de la feuille (« Récap 24-10 au 23-11 ») et du fichier.
 * v61 : mois civil + décalage → « Récap 11-2026 abs 24-10→23-11 » (31 caractères au plus).
 */
export function nomsExport(du: string, au: string, mois?: { du: string; au: string }): { feuille: string; fichier: string } {
  const court = (iso: string) => iso.slice(0, 10).split('-').slice(1).reverse().join('-');
  if (mois) {
    const [y, m] = mois.du.split('-');
    return {
      feuille: `Récap ${m}-${y} abs ${court(du)}→${court(au)}`,
      fichier: `recap_paie_${y}-${m}_absences_${du}_${au}.xlsx`,
    };
  }
  return { feuille: `Récap ${court(du)} au ${court(au)}`, fichier: `recap_absences_${du}_${au}.xlsx` };
}

/** v37 : lignes de la feuille « Détail pénalités » (une par retard ou manquement pénalisé). */
export function lignesDetailPenalites(lignes: readonly LignePaie[]): (string | number)[][] {
  return lignes.flatMap((l) => l.occurrences.map((o) => [
    l.pilote,
    l.affectation,
    ddmmyyyy(o.date),
    o.code,
    manquement(o.code)?.libelle ?? '',
    o.source === 'pointage' ? `Pointage (retard de ${o.minutes ?? 0} min)` : 'Saisie Manquements',
    LIBELLES_RANG[o.rang - 1],
    o.unitaire === null ? 'Disciplinaire (sans montant)' : -o.unitaire,
  ]));
}

/** v37 : totaux de contrôle (feuille « Règles et contrôle »). */
export function totauxControle(lignes: readonly LignePaie[]): [string, number][] {
  const somme = (f: (l: LignePaie) => number) => Math.round(lignes.reduce((s, l) => s + f(l), 0) * 100) / 100;
  return [
    ['Lignes exportées', lignes.length],
    ['dont agents en formation – hors paie (bleu)', lignes.filter((l) => l.etatFormation === 'en-formation').length],
    ['dont formation terminée pendant la période – prorata (vert d’eau)', lignes.filter((l) => l.etatFormation === 'integre').length],
    ['Total jours travaillés', somme((l) => l.jrsTravailles)],
    ['Total jours vides non payés', somme((l) => l.joursVides)],
    ['Total samedis off en absence non payés', somme((l) => l.samedisOff)],
    ['Total absences déduites', somme((l) => l.totalAbsences)],
    ['Total pénalités (DH)', somme((l) => l.penalite)],
    ['Retards et manquements pénalisés (feuille Détail pénalités)', lignes.reduce((n, l) => n + l.occurrences.length, 0)],
    ['Total EVP (DH)', somme((l) => l.totalEvp)],
    ...CATEGORIES_EVP.map((c, i): [string, number] => [`dont ${c.colonne} (DH)`, somme((l) => l.evpCategories[i] ?? 0)]),
    ['Heures supplémentaires avant 21h (h)', somme((l) => l.hsAvant21)],
    ['Heures supplémentaires après 21h (h)', somme((l) => l.hsApres21)],
    ['Heures supplémentaires dimanche / férié (h)', somme((l) => l.hsDimancheFerie)],
    ['Heures supplémentaires saisies (h)', somme((l) => l.hsSaisies)],
    ['Total heures supplémentaires (h)', somme((l) => l.hsTotal)],
    ['Renforts saisis (nb)', somme((l) => l.renforts)],
    ['Renforts saisis (h)', somme((l) => l.renfortsHeures)],
    ['Samedis saisis (nb)', somme((l) => l.samedisSaisis)],
    ['Samedis saisis (h)', somme((l) => l.samedisSaisisHeures)],
    ['Challenges saisis (nb)', somme((l) => l.challenges)],
  ];
}

/** v37 : règles appliquées, écrites dans le fichier pour pouvoir le vérifier sans l'application. */
export function reglesExport(du: string, au: string, mois?: { du: string; au: string }): string[] {
  const periode = mois
    ? [
      `Mois civil + décalage. Colonnes de jours : du ${ddmmyyyy(mois.du)} au ${ddmmyyyy(mois.au)}, du lundi au samedi.`,
      `Absences, EVP, retards et heures supplémentaires : période de référence du ${ddmmyyyy(du)} au ${ddmmyyyy(au)} (y compris les jours avant le 1er, colonne « Abs. déduites avant le 1er »).`,
      `Du ${ddmmyyyy(addJour(au, 1))} au ${ddmmyyyy(mois.au)} : présence automatique pour tous. P en italique : jour pas encore arrivé. Une fois le jour passé, la case montre le code réel ; une absence ou un jour vide de cette période est déduit le mois suivant. Chaque jour est payé une fois et déduit une fois.`,
      ...(joursAvantMois(du, mois).length
        ? [`Colonnes « abs. » (fond gris) : jours du ${ddmmyyyy(du)} au ${ddmmyyyy(addJour(mois.du, -1))}, affichés uniquement pour vérifier les absences déduites de cette période ; ils ne comptent ni dans les jours travaillés, ni dans les présences, ni dans les autres calculs.`]
        : []),
      'Présences : du 1er à la fin du mois, à partir de la date d’entrée et jusqu’à la date de sortie, hors formation. Avant la date d’entrée, un jour présent est affiché FOR (formation) et n’est pas payé.',
    ]
    : [`Période : du ${ddmmyyyy(du)} au ${ddmmyyyy(au)}. Colonnes de jours : du lundi au samedi.`];
  return [
    ...periode,
    `Jrs travaillés : mois complet = ${JOURS_PAIE} − absences déduites − jours vides − samedis off en absence ; mois incomplet (entrée, sortie, formation) = jours du lundi au samedi depuis l’entrée ou jusqu’à la sortie (${JOURS_PAIE} au plus) − les mêmes retraits. Nombre entier, jamais négatif.`,
    'Jours vides (non payés) : jours passés de la période du 24 au 23, sans pointage, sans motif et sans planning publié, du lundi au vendredi (le samedi si toute sa semaine est vide). Un samedi ou dimanche travaillé rend un jour de repos. Sans date d’entrée, une personne arrivée pendant la période compte à partir de son premier jour. Agent sans pointeuse reliée : jours vides payés, ligne signalée.',
    'Motif à saisir : jour où la personne devait travailler, resté vide (dont le samedi d’un pilote). Signalé aux responsables ; rien n’est rempli à leur place.',
    'Jours de production : entre la date d’entrée et la date de sortie, hors jours de formation.',
    `Absences déduites : ${CODES_DEDUITS.join(', ')}. Seuls P, CP, les fériés et les absences partielles comptent comme travaillés. Comptées sur les jours de production seulement.`,
    'Samedi off : payé. Pilote : payé même au milieu d’une absence, sauf s’il porte un motif déduit ou s’il devait travailler ce samedi. Autres rôles : non payé quand la personne est absente le vendredi et le lundi, ou toute la semaine (colonne « Samedis off en absence »).',
    'Départ (AR, « Ne travaille plus ») : aucun jour payé à partir du premier jour AR, jusqu’à la fin du mois, même sans date de sortie. Ces jours sont hors production : ils ne sont pas comptés en plus dans les absences.',
    'Agent en formation : présent dans le fichier, 0 jour payé tant qu’il n’a pas intégré la production. Intégré pendant la période : payé au prorata de ses jours de production.',
    'Montant pénalité : référentiel unifié (feuille « Référentiel »), détail ligne par ligne dans « Détail pénalités ».',
    'Retards R01 à R03 : calculés depuis le pointage, chaque jour de production en retard d’arrivée non autorisé (31 à 60 min : R01 ; plus de 1 h à 2 h : R02 ; plus de 2 h : R03).',
    'Autres codes : saisis par les responsables dans Présences › Manquements.',
    'Rang : 1er mois ; 2e mois consécutif si le même code existe la période précédente ; 3e mois consécutif et + s’il existe aussi la période d’avant.',
    'G02 et G03 : disciplinaires, signalés sans montant. Retards autorisés et jours de formation : jamais pénalisés.',
    'Retard autorisé ou absence partielle (arrivée tardive ou départ anticipé justifié) : ni dans « Cumul retards », ni pénalisé. Une absence partielle n’est jamais comptée comme absence d’une journée (colonne « Abs. partielle ») : elle compte comme présence.',
    'Jrs présents (pointage/saisie) : jours de production codés « P », d’après le pointage ou la saisie validée des responsables (RP, superviseur, référent, RH).',
    `Éléments variables de paie : montants rangés par catégorie (${CATEGORIES_EVP.map((c) => c.colonne.replace('EVP ', '')).join(', ')}) ; « Éléments Variables de Paie » donne le détail par type et par date.`,
    'Heures supplémentaires saisies : toutes les saisies des responsables sur la période sont additionnées, quel que soit le motif du jour. Un jour saisi, la saisie remplace la détection du pointage (jamais les deux). Total HS = saisies + pointage des autres jours. Anciennes saisies sans case « Nombre d’heures » : nombre lu dans la justification ; illisible, la ligne est signalée « Heures supp. à préciser ».',
    'Heures supplémentaires (automatiques) : sortie pointée après la fin prévue (début du planning + production prévue + pause autorisée), par tranches complètes de 30 minutes, séparées avant 21h et après 21h ; dimanche et jour férié : tout le temps travaillé. Journées complètes seulement (pointages pairs), jamais un jour d’absence.',
  ];
}

function addJour(iso: string, n: number): string {
  const [y, m, d] = iso.slice(0, 10).split('-').map(Number);
  const x = new Date(y, m - 1, d + n);
  return `${x.getFullYear()}-${pad(x.getMonth() + 1)}-${pad(x.getDate())}`;
}

/** Génère le classeur (exceljs chargé à la demande) et le télécharge. */
export async function telechargerExportPaie(
  lignes: readonly LignePaie[], du: string, au: string, mois?: { du: string; au: string },
): Promise<void> {
  const buffer = await classeurExportPaie(lignes, du, au, mois);
  const blob = new Blob([buffer], { type: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet' });
  const a = document.createElement('a');
  a.href = URL.createObjectURL(blob);
  a.download = nomsExport(du, au, mois).fichier;
  a.click();
  setTimeout(() => URL.revokeObjectURL(a.href), 1000);
}

/** v37 : contenu du fichier Excel (4 feuilles : récap, détail pénalités, référentiel, règles et contrôle). */
export async function classeurExportPaie(
  lignes: readonly LignePaie[], du: string, au: string, mois?: { du: string; au: string },
): Promise<ArrayBuffer> {
  const mod = await import('exceljs');
  const ExcelJS = ((mod as unknown) as { default?: typeof import('exceljs') }).default ?? mod;
  const { feuille } = nomsExport(du, au, mois);
  const wb = new ExcelJS.Workbook();
  // Excel refuse « \ / ? * [ ] : » dans un nom de feuille.
  const ws = wb.addWorksheet(feuille.replace(/[\\/?*[\]:]/g, '-').slice(0, 31));
  // v69 : jours du 24 à la fin du mois précédent (absences seulement), avant les jours du mois.
  const avant = joursAvantMois(du, mois);
  const entetes = mois ? entetesPaie(mois.du, mois.au, avant) : entetesPaie(du, au);
  const nbJours = entetes.length - 3 - COLONNES_FIN.length;
  const remplir = (argb: string) => ({ type: 'pattern' as const, pattern: 'solid' as const, fgColor: { argb } });

  const st = STYLE_EXPORT;
  const trait = { style: 'thin' as const, color: { argb: st.trait } };
  const styleEntete = (row: import('exceljs').Row, hauteur = 34) => {
    row.height = hauteur;
    row.eachCell((cell) => {
      cell.font = { name: st.police, size: st.taille, bold: true, color: { argb: st.enteteTexte } };
      cell.fill = remplir(st.enteteFond);
      cell.alignment = { wrapText: true, vertical: 'middle', horizontal: 'center' };
    });
  };

  const tete = ws.addRow(entetes);
  styleEntete(tete, avant.length ? 46 : 34);
  // v69 : colonnes « abs. » en gris : on les distingue des jours payés du mois.
  for (let i = 0; i < avant.length; i++) tete.getCell(4 + i).fill = remplir(STYLE_EXPORT.avantEntete);
  const colStatut = entetes.length; // « Statut paie » : dernière colonne
  const premiereFin = 4 + nbJours; // 1re colonne après les jours
  const colonneFin = (nom: string) => premiereFin + COLONNES_FIN.indexOf(nom as (typeof COLONNES_FIN)[number]);
  const colonnesMontant = new Set([colonneFin('Total EVP'), colonneFin('Montant pénalité'), ...CATEGORIES_EVP.map((c) => colonneFin(c.colonne))]);
  const colonnesTexte = new Set(['Type de formation', 'Date entrée', 'Cumul retards', 'Commentaire Présence', 'Éléments Variables de Paie', 'Détail HS', 'Origine pénalité', 'Sortie (AR)', 'Statut paie'].map(colonneFin));
  const colonnesHeures = new Set([...COLONNES_HS.filter((c) => c !== 'Détail HS'), 'Renforts (h)', 'Samedis saisis (h)'].map(colonneFin));
  const colonnesDeduites = new Set([...CODES_DEDUITS.map((c) => colonneFin(`${c} (déduit)`)), colonneFin('Total des absences')]);
  const colJrs = colonneFin('Jrs travaillés');
  const codesDeduits = new Set<string>(CODES_DEDUITS);

  for (const l of lignes) {
    const valeurs = valeursPaie(l);
    // Cumul retards nul : case vide, comme les autres zéros.
    const iRetards = colonneFin('Cumul retards') - 1;
    if (valeurs[iRetards] === '00:00:00') valeurs[iRetards] = '';
    const row = ws.addRow(valeurs);
    const teinte = l.etatFormation === 'production' ? null : COULEURS_FORMATION[l.etatFormation];
    row.eachCell({ includeEmpty: true }, (cell, col) => {
      cell.font = { name: st.police, size: st.taille, color: teinte ? { argb: teinte.texte } : undefined, bold: col === 3 || col === colJrs };
      cell.border = { bottom: trait };
      cell.alignment = { vertical: 'middle', horizontal: col <= 3 || colonnesTexte.has(col) ? 'left' : 'center' };
      if (teinte) cell.fill = remplir(teinte.fond);
      else if (col > 3 && col < 4 + avant.length) cell.fill = remplir(STYLE_EXPORT.avantFond);
      if (col > 3 && col < premiereFin) {
        // Jours : P discret, absences déduites en rouge, FOR en bleu.
        const code = String(cell.value ?? '');
        if (code === 'P') cell.font = { ...cell.font, color: { argb: st.discret }, italic: l.joursAuto[col - 4 - avant.length] === true };
        else if (code === 'FOR') cell.font = { ...cell.font, bold: true, color: { argb: COULEUR_JOUR_FORMATION.texte } };
        else if (codesDeduits.has(code)) cell.font = { ...cell.font, bold: true, color: { argb: st.rouge } };
      } else if (colonnesHeures.has(col)) {
        cell.numFmt = st.formatHeures;
      } else if (colonnesMontant.has(col)) {
        cell.numFmt = st.formatMontant;
        cell.alignment = { vertical: 'middle', horizontal: 'right', indent: 1 };
      } else if (col >= premiereFin && col !== colJrs && !colonnesTexte.has(col)) {
        cell.numFmt = st.formatCompte;
        if (colonnesDeduites.has(col) && Number(cell.value) > 0) cell.font = { ...cell.font, bold: true, color: { argb: st.rouge } };
      }
    });
    // Statut : « Production » en gris (cas courant), les autres statuts ressortent.
    row.getCell(colStatut).font = teinte
      ? { name: st.police, size: st.taille, bold: true, color: { argb: teinte.texte } }
      : { name: st.police, size: st.taille, color: { argb: l.statutPaie === 'Production' ? st.discret : 'FF92400E' }, bold: l.statutPaie !== 'Production' };
  }

  ws.columns.forEach((c, i) => {
    const nom = entetes[i];
    if (i === 0) c.width = 12;
    else if (i === 1) c.width = 20;
    else if (i === 2) c.width = 26;
    else if (i < 3 + nbJours) c.width = 6.5;
    else c.width = nom.startsWith('Commentaire') || nom.startsWith('Éléments') || nom.startsWith('Origine') || nom === 'Détail HS' ? 42
      : nom.startsWith('Sortie') || nom.startsWith('Statut') ? 34 : 11;
  });
  ws.views = [{ state: 'frozen', xSplit: 3, ySplit: 1, showGridLines: false }];
  // Impression : paysage A4, toute la largeur sur une page, en-tête répété.
  ws.pageSetup = { orientation: 'landscape', paperSize: 9, fitToPage: true, fitToWidth: 1, fitToHeight: 0, printTitlesRow: '1:1' };
  ws.autoFilter = { from: { row: 1, column: 1 }, to: { row: 1, column: entetes.length } };

  /** Feuilles annexes : même en-tête sombre, traits fins, pas de quadrillage. */
  const sobre = (feuilleAnnexe: import('exceljs').Worksheet) => {
    feuilleAnnexe.eachRow((row, n) => {
      if (n === 1) return;
      row.eachCell((cell) => {
        cell.font = { name: st.police, size: st.taille, ...(cell.font ?? {}) };
        cell.border = { bottom: trait };
        cell.alignment = { vertical: 'top', wrapText: true, ...(cell.alignment ?? {}) };
      });
    });
    feuilleAnnexe.views = [{ state: 'frozen', ySplit: 1, showGridLines: false }];
  };

  // v37 : détail de chaque pénalité (la somme par agent = « Montant pénalité » de la 1re feuille).
  const det = wb.addWorksheet('Détail pénalités');
  styleEntete(det.addRow(['Pilote', 'Affectation', 'Date', 'Code', 'Manquement', 'Origine', 'Rang', 'Montant (DH)']), 24);
  for (const r of lignesDetailPenalites(lignes)) det.addRow(r);
  [26, 20, 12, 7, 56, 28, 22, 14].forEach((w, i) => { det.getColumn(i + 1).width = w; });
  sobre(det);
  det.getColumn(8).numFmt = st.formatMontant;
  det.autoFilter = { from: { row: 1, column: 1 }, to: { row: 1, column: 8 } };

  // v37 : référentiel appliqué (identique au document de la direction).
  const ref = wb.addWorksheet('Référentiel');
  styleEntete(ref.addRow(['Code', 'Catégorie', 'Manquement unifié', '1er mois (DH)', '2e mois consécutif (DH)', '3e mois consécutif et + (DH)', 'Gravité']));
  for (const m of REFERENTIEL) ref.addRow([m.code, m.categorie, m.libelle, m.mois1 ?? '—', m.mois2 ?? '—', m.mois3 ?? '—', m.gravite]);
  [7, 30, 64, 12, 16, 18, 9].forEach((w, i) => { ref.getColumn(i + 1).width = w; });
  sobre(ref);

  // v37 : règles, légende des couleurs et totaux de contrôle.
  const reg = wb.addWorksheet('Règles et contrôle');
  reg.getColumn(1).width = 70;
  reg.getColumn(2).width = 18;
  const titre = (texte: string) => { reg.addRow([texte]).font = { name: st.police, bold: true, size: 12 }; };
  const legende = (texte: string, police: Partial<import('exceljs').Font>, fond?: string) => {
    const r = reg.addRow([texte]);
    r.getCell(1).font = { name: st.police, size: st.taille, ...police };
    if (fond) r.getCell(1).fill = remplir(fond);
  };
  titre('Légende');
  for (const c of Object.values(COULEURS_FORMATION)) legende(c.libelle, { bold: true, color: { argb: c.texte } }, c.fond);
  legende('FOR (texte bleu) : jour de formation, non payé', { bold: true, color: { argb: COULEUR_JOUR_FORMATION.texte } });
  legende('ABS N, AM, AR, CSS, MAT, ABS en rouge : absences déduites', { bold: true, color: { argb: st.rouge } });
  legende('P en gris : présent ; en italique : présence automatique d’un jour à venir', { color: { argb: st.discret } });
  if (avant.length) {
    legende(`Colonnes « abs. » sur fond gris : du ${ddmmyyyy(avant[0])} au ${ddmmyyyy(avant[avant.length - 1])}, pour vérifier les absences déduites seulement`,
      { color: { argb: 'FF374151' } }, STYLE_EXPORT.avantFond);
  }
  legende('Case vide dans une colonne de nombres : zéro (masqué pour la lisibilité)', { color: { argb: st.discret } });
  reg.addRow([]);
  reg.addRow(['Totaux de contrôle', 'Valeur']).font = { name: st.police, bold: true, size: 12 };
  for (const t of totauxControle(lignes)) {
    const r = reg.addRow(t);
    r.eachCell((cell) => { cell.font = { name: st.police, size: st.taille }; cell.border = { bottom: trait }; });
  }
  reg.addRow([]);
  titre('Règles de calcul appliquées');
  for (const r of reglesExport(du, au, mois)) {
    const row = reg.addRow([r]);
    row.getCell(1).font = { name: st.police, size: st.taille };
    row.getCell(1).alignment = { wrapText: true, vertical: 'top' };
  }
  reg.views = [{ showGridLines: false }];

  return (await wb.xlsx.writeBuffer()) as ArrayBuffer;
}

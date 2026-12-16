/**
 * v167 — Lecture d'un planning fait hors de l'application (fichier Excel de l'équipe) : une ligne d'en-tête avec les
 * dates, puis, pour chaque agent, une ligne « arrivée » (10h00, 08:00, F, OFF, CP…) et, juste dessous, une ligne
 * « début de pause » (15:00). Plusieurs semaines (blocs avec leur propre ligne de dates) et plusieurs feuilles sont
 * lues. Sans ligne de dates, les six colonnes qui suivent le nom sont lues comme lundi → samedi de la semaine choisie.
 */

/** Valeur d'une cellule telle que la donne ExcelJS (texte riche, formule, lien…), ou null (cellule fusionnée). */
export type CelluleBrute = unknown;

export interface ImportCase {
  /** aaaa-mm-jj */
  jour: string;
  valeur: string | null;
  pause: string | null;
}

export interface ImportLigne {
  nom: string;
  jours: ImportCase[];
}

export interface LectureImport {
  lignes: ImportLigne[];
  /** Lundis des semaines trouvées (aaaa-mm-jj), triés. */
  semaines: string[];
  avertissements: string[];
}

const MOIS: Record<string, number> = {
  jan: 1, janv: 1, janvier: 1, january: 1,
  fev: 2, fevr: 2, fevrier: 2, feb: 2, february: 2,
  mar: 3, mars: 3, march: 3,
  avr: 4, avril: 4, apr: 4, april: 4,
  mai: 5, may: 5,
  jun: 6, juin: 6, june: 6,
  jul: 7, juil: 7, juillet: 7, july: 7,
  aou: 8, aout: 8, aug: 8, august: 8,
  sep: 9, sept: 9, septembre: 9, september: 9,
  oct: 10, octobre: 10, october: 10,
  nov: 11, novembre: 11, november: 11,
  dec: 12, decembre: 12, december: 12,
};

const ENTETES_NOM = new Set(['NOM', 'NOMS', 'NAME', 'AGENT', 'AGENTS', 'COLLABORATEUR', 'COLLABORATEURS', 'NOM PRENOM', 'PRENOM NOM', 'NOM ET PRENOM', 'TECHNICIEN']);
const JOURS_SEMAINE = /^(LUN|MAR|MER|JEU|VEN|SAM|DIM)[A-Z]*\.?$/;

/** Majuscules sans accents ni espaces superflus. */
export function simplifier(s: string): string {
  return s.normalize('NFD').replace(/[̀-ͯ]/g, '').toUpperCase().replace(/\s+/g, ' ').trim();
}

/** Clé d'un nom, insensible à l'ordre prénom / nom, aux accents et à la ponctuation (comme le serveur). */
export function cleNom(nom: string): string {
  return simplifier(nom).replace(/[^A-Z0-9]+/g, ' ').trim().split(' ').filter(Boolean).sort().join(' ');
}

function deux(n: number): string {
  return String(n).padStart(2, '0');
}

export function isoJour(d: Date): string {
  return `${d.getFullYear()}-${deux(d.getMonth() + 1)}-${deux(d.getDate())}`;
}

function dateLocale(iso: string): Date {
  const [a, m, j] = iso.split('-').map(Number);
  return new Date(a, m - 1, j);
}

export function lundiDe(iso: string): string {
  const d = dateLocale(iso);
  d.setDate(d.getDate() - ((d.getDay() + 6) % 7));
  return isoJour(d);
}

export function ajouterJours(iso: string, n: number): string {
  const d = dateLocale(iso);
  d.setDate(d.getDate() + n);
  return isoJour(d);
}

/** Texte d'une cellule ExcelJS : texte riche, résultat de formule, lien, heure (fraction ou Date 1899) → « HH:mm ». */
export function texteCellule(v: CelluleBrute): string {
  if (v === null || v === undefined) return '';
  if (typeof v === 'string') return v.trim();
  if (typeof v === 'number') {
    if (v >= 0 && v < 1) {
      const minutes = Math.round(v * 24 * 60);
      return `${deux(Math.floor(minutes / 60) % 24)}:${deux(minutes % 60)}`;
    }
    return String(v);
  }
  if (v instanceof Date) {
    if (v.getUTCFullYear() < 1901) return `${deux(v.getUTCHours())}:${deux(v.getUTCMinutes())}`;
    return isoJour(new Date(v.getUTCFullYear(), v.getUTCMonth(), v.getUTCDate()));
  }
  if (typeof v === 'object') {
    const o = v as { richText?: { text?: string }[]; result?: unknown; text?: unknown; error?: unknown };
    if (Array.isArray(o.richText)) return o.richText.map((r) => r.text ?? '').join('').trim();
    if ('result' in o) return texteCellule(o.result);
    if (typeof o.text === 'string') return o.text.trim();
  }
  return '';
}

/**
 * Date d'une cellule d'en-tête : vraie date Excel, numéro de série, « 09/11 », « 09/11/2026 », « 9-Nov », « lun. 9 nov. »…
 * L'année manquante est celle qui rapproche le plus la date de <paramref name="reference"/>.
 */
export function dateEntete(v: CelluleBrute, reference: string): string | null {
  if (v instanceof Date) return v.getUTCFullYear() >= 1901 ? texteCellule(v) : null;
  if (typeof v === 'number') {
    if (v < 40000 || v > 60000 || !Number.isInteger(v)) return null;
    const d = new Date(Date.UTC(1899, 11, 30) + v * 86400000);
    return isoJour(new Date(d.getUTCFullYear(), d.getUTCMonth(), d.getUTCDate()));
  }
  const brut = texteCellule(v);
  // « 08.00 », « 10:00 », « 10h00 » sont des heures, jamais des dates.
  if (!brut || estHeure(brut)) return null;
  const t = simplifier(brut).toLowerCase();
  if (/^\d{4}-\d{2}-\d{2}/.test(t)) return t.slice(0, 10);
  let m = /(?:^|[^\d])(\d{1,2})[/.-](\d{1,2})(?:[/.-](\d{2,4}))?(?:$|[^\d])/.exec(t);
  let jour: number | null = null;
  let mois: number | null = null;
  let annee: number | null = null;
  if (m) {
    jour = Number(m[1]);
    mois = Number(m[2]);
    annee = m[3] ? Number(m[3].length === 2 ? `20${m[3]}` : m[3]) : null;
  } else {
    m = /(?:^|[^\d])(\d{1,2})[\s-]*([a-z]{3,9})\.?(?:[\s-]*(\d{4}))?/.exec(t);
    if (!m || !(m[2] in MOIS)) return null;
    jour = Number(m[1]);
    mois = MOIS[m[2]];
    annee = m[3] ? Number(m[3]) : null;
  }
  if (!jour || !mois || jour > 31 || mois > 12) return null;
  const ref = dateLocale(reference);
  const annees = annee ? [annee] : [ref.getFullYear() - 1, ref.getFullYear(), ref.getFullYear() + 1];
  let meilleure: Date | null = null;
  for (const a of annees) {
    const d = new Date(a, mois - 1, jour);
    if (d.getMonth() !== mois - 1) continue;
    if (!meilleure || Math.abs(d.getTime() - ref.getTime()) < Math.abs(meilleure.getTime() - ref.getTime())) meilleure = d;
  }
  return meilleure ? isoJour(meilleure) : null;
}

function estNom(texte: string): boolean {
  const s = simplifier(texte);
  if (s.length < 3 || !/[A-Z]{2}/.test(s)) return false;
  if (ENTETES_NOM.has(s) || JOURS_SEMAINE.test(s)) return false;
  if (/^(PLANNING|SEMAINE|S\d+|TOTAL|EQUIPE|LEGENDE|HORAIRE|HORAIRES|PAUSE|ARRIVEE)\b/.test(s)) return false;
  // Une valeur de case (OFF, CP, 10H00, FERIE) n'est pas un nom.
  if (/^(OFF|REPOS|CP|AM|ABS|RTT|FERIE|F|R)$/.test(s) || /^\d/.test(s)) return false;
  return s.split(' ').length >= 2 || s.length >= 4;
}

function estHeure(texte: string): boolean {
  return /^\d{1,2}\s*[hH:.]\s*(\d{2})?(:\d{2})?$/.test(texte.trim());
}

/**
 * Lit les feuilles (matrices de cellules, ligne par ligne ; cellules fusionnées secondaires à null).
 * <paramref name="semaineParDefaut"/> : lundi (aaaa-mm-jj) utilisé pour une feuille sans ligne de dates, et
 * comme repère pour deviner l'année d'une date écrite sans année.
 */
export function lireFeuilles(feuilles: CelluleBrute[][][], semaineParDefaut: string): LectureImport {
  const parCle = new Map<string, { nom: string; jours: Map<string, ImportCase> }>();
  const semaines = new Set<string>();
  const avertissements: string[] = [];

  feuilles.forEach((lignes, numeroFeuille) => {
    let colonnes: Map<number, string> | null = null;
    let sansDates = false;
    for (let r = 0; r < lignes.length; r++) {
      const ligne = lignes[r] ?? [];
      // Ligne de dates : au moins trois dates (une semaine du lundi au samedi en a six).
      const dates = new Map<number, string>();
      ligne.forEach((c, i) => {
        const d = dateEntete(c, semaineParDefaut);
        if (d) dates.set(i, d);
      });
      if (dates.size >= 3) {
        colonnes = dates;
        continue;
      }

      const premiere = colonnes ? Math.min(...colonnes.keys()) : Infinity;
      const iNom = ligne.findIndex((c, i) => i < premiere && estNom(texteCellule(c)));
      if (iNom < 0) continue;
      const nom = texteCellule(ligne[iNom]);

      // Sans ligne de dates dans la feuille : les six colonnes après le nom = lundi → samedi de la semaine choisie.
      let cols = colonnes;
      if (!cols) {
        cols = new Map(Array.from({ length: 6 }, (_, k) => [iNom + 1 + k, ajouterJours(semaineParDefaut, k)] as [number, string]));
        if (!sansDates) {
          sansDates = true;
          avertissements.push(`Feuille ${numeroFeuille + 1} : aucune ligne de dates ; colonnes lues comme lundi → samedi de la semaine du ${semaineParDefaut.split('-').reverse().join('/')}.`);
        }
      }

      const arrivees = [...cols].map(([i, jour]) => ({ jour, valeur: texteCellule(ligne[i]) }));
      if (!arrivees.some((a) => a.valeur)) continue;

      // Ligne de pause : juste dessous, sans autre nom (ou le même, cellule de nom non fusionnée).
      const suivante = lignes[r + 1] ?? [];
      const nomSuivant = suivante.findIndex((c, i) => i < Math.min(...cols!.keys()) && estNom(texteCellule(c)));
      const pauseLigne = nomSuivant < 0 || cleNom(texteCellule(suivante[nomSuivant])) === cleNom(nom);
      const datesSuivantes = suivante.filter((c) => dateEntete(c, semaineParDefaut)).length;
      const pauses = new Map<string, string>();
      if (pauseLigne && datesSuivantes < 3) {
        for (const [i, jour] of cols) {
          const p = texteCellule(suivante[i]);
          if (p && estHeure(p)) pauses.set(jour, p);
        }
        if (pauses.size > 0 || nomSuivant >= 0) r++;
      }

      const cle = cleNom(nom);
      const entree = parCle.get(cle) ?? { nom, jours: new Map<string, ImportCase>() };
      parCle.set(cle, entree);
      for (const a of arrivees) {
        const pause = pauses.get(a.jour) ?? null;
        if (!a.valeur && !pause) continue;
        entree.jours.set(a.jour, { jour: a.jour, valeur: a.valeur || null, pause });
        semaines.add(lundiDe(a.jour));
      }
    }
  });

  const lignes = [...parCle.values()]
    .filter((e) => e.jours.size > 0)
    .map((e) => ({ nom: e.nom, jours: [...e.jours.values()].sort((a, b) => a.jour.localeCompare(b.jour)) }));
  return { lignes, semaines: [...semaines].sort(), avertissements };
}

/** Garde les journées entre deux dates (incluses) ; une ligne sans journée disparaît. */
export function filtrerPeriode(lignes: ImportLigne[], du: string, au: string): ImportLigne[] {
  return lignes
    .map((l) => ({ nom: l.nom, jours: l.jours.filter((j) => (!du || j.jour >= du) && (!au || j.jour <= au)) }))
    .filter((l) => l.jours.length > 0);
}

export function nombreCases(lignes: ImportLigne[]): number {
  return lignes.reduce((n, l) => n + l.jours.length, 0);
}

import { parseHeure } from './heure-sortie.util';

/**
 * v171 — Frise d'une journée (maquettes « Ma journée » et « Mon suivi de pointage »).
 *
 * Même lecture des pointages que le calcul de l'heure de sortie (`calculerDepuisPointages`) :
 * pointages triés, le premier est l'arrivée, puis travail et pause se succèdent
 * (travail p0→p1, pause p1→p2, travail p2→p3…). Un nombre impair de pointages veut dire « au
 * travail », un nombre pair « en pause ». Ce n'est qu'un dessin : aucun calcul de temps n'en dépend.
 */
export interface SegmentFrise {
  type: 'travail' | 'pause';
  /** Position et largeur en % de la frise. */
  debut: number;
  largeur: number;
  /** Segment encore ouvert (jusqu'à maintenant). */
  enCours: boolean;
}

export interface Frise {
  segments: SegmentFrise[];
  /** Position de « maintenant » en %, ou null (jour passé, ou hors de la frise). */
  maintenant: number | null;
  /** Graduations affichées sous la frise. */
  graduations: { label: string; position: number }[];
}

export const FRISE_DEBUT_H = 6;
export const FRISE_FIN_H = 22;

/**
 * @param pointages heures « HH:mm » ou « HH:mm:ss » du jour
 * @param maintenantSecondes secondes depuis minuit pour le jour en cours ; null pour un jour passé
 *        (un dernier segment ouvert n'est alors pas prolongé : il manque un pointage)
 */
export function friseDuJour(
  pointages: readonly string[],
  maintenantSecondes: number | null,
  debutH = FRISE_DEBUT_H,
  finH = FRISE_FIN_H,
): Frise {
  const debut = debutH * 3600;
  const fin = finH * 3600;
  const etendue = fin - debut;
  const pct = (s: number) => ((Math.min(Math.max(s, debut), fin) - debut) / etendue) * 100;

  const p = pointages.map(parseHeure).filter((x): x is number => x !== null).sort((a, b) => a - b);
  const segments: SegmentFrise[] = [];
  for (let i = 0; i < p.length; i++) {
    const type: SegmentFrise['type'] = i % 2 === 0 ? 'travail' : 'pause';
    const ouvert = i === p.length - 1;
    if (ouvert && maintenantSecondes === null) break;
    const a = p[i];
    const b = ouvert ? Math.max(a, maintenantSecondes as number) : p[i + 1];
    const largeur = pct(b) - pct(a);
    if (largeur <= 0) continue;
    segments.push({ type, debut: pct(a), largeur, enCours: ouvert });
  }

  const maintenant =
    maintenantSecondes !== null && maintenantSecondes >= debut && maintenantSecondes <= fin ? pct(maintenantSecondes) : null;

  const graduations: Frise['graduations'] = [];
  for (let h = debutH; h <= finH; h += 4) graduations.push({ label: `${String(h).padStart(2, '0')}:00`, position: pct(h * 3600) });

  return { segments, maintenant, graduations };
}

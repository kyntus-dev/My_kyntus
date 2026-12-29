import type { EvpDto } from '../../../core/models/presence.models';

/**
 * v214 — Nombre d'heures d'un élément variable de paie (heures supp., renforts, samedis).
 *
 * Les nouvelles saisies ont une case « Nombre d'heures ». Avant, les responsables l'écrivaient dans la justification
 * (« 2h supp validées ») : ce nombre est lu quand il est écrit sans ambiguïté. Sinon la saisie est signalée « heures à
 * préciser » : jamais de nombre deviné, et aucune saisie n'est modifiée.
 */
export const estHeuresSupp = (type: string): boolean => /heures?\s*supp|\bh\.?\s?s\b/i.test(type);
export const estRenfort = (type: string): boolean => /renfort/i.test(type);
export const estSamediEvp = (type: string): boolean => /samedi/i.test(type);
export const estChallenge = (type: string): boolean => /challenge/i.test(type);

/** Types où l'on saisit un nombre d'heures. */
export const avecHeures = (type: string): boolean => estHeuresSupp(type) || estRenfort(type) || estSamediEvp(type);

const arrondi = (n: number) => Math.round(n * 100) / 100;
const valable = (n: number): number | null => (Number.isFinite(n) && n > 0 && n <= 16 ? arrondi(n) : null);

/** Heures écrites dans un commentaire ; null si absentes ou ambiguës. */
export function heuresDuTexte(texte: string | null | undefined): number | null {
  let t = ` ${(texte ?? '').normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase()} `
    .replace(/(\d),(\d)/g, '$1.$2')
    // Dates : « 12/12 », « 12/12/2026 », « 2026-12-05 », « 5 decembre ».
    .replace(/\b\d{4}-\d{1,2}-\d{1,2}\b/g, ' ')
    .replace(/\b\d{1,2}[/.-]\d{1,2}[/.-]\d{2,4}\b/g, ' ')
    .replace(/\b\d{1,2}\/\d{1,2}\b/g, ' ')
    .replace(/\b\d{1,2}(?:er)?\s+(?:janvier|fevrier|mars|avril|mai|juin|juillet|aout|septembre|octobre|novembre|decembre)\b/g, ' ');

  // Plages horaires : « 18h-20h », « de 18:00 a 20:30 ».
  const heure = String.raw`(\d{1,2})\s*(?:h|:)\s*(\d{2})?`;
  const plages: number[] = [];
  t = t.replace(new RegExp(String.raw`\b${heure}\s*(?:-|–|—|>|=>|->|→|a|au|jusqu'?a|jusqua)\s*${heure}(?!\d)`, 'g'), (_m, h1, m1, h2, m2) => {
    let duree = (Number(h2) * 60 + Number(m2 ?? 0)) - (Number(h1) * 60 + Number(m1 ?? 0));
    if (duree < 0) duree += 24 * 60;
    plages.push(duree / 60);
    return ' ';
  });
  // Heure isolée (« jusqu'a 20h », « a 18h30 ») : une heure d'horloge, pas une durée.
  t = t.replace(/\b(?:jusqu'?a|jusqua|a|des|depuis|vers|avant|apres)\s+\d{1,2}\s*(?:h|:)\s*(?:\d{2})?(?!\w)/g, ' ');

  // Durées : « 2h », « 2 h 30 », « 1.5 heures », « 2hs », « 45 min ».
  const durees: { v: number; debut: number; fin: number }[] = [];
  const re = /(\d+(?:\.\d+)?)\s*(?:heures?|hrs?|hs|h)\.?(?:\s*(\d{2})(?!\d)(?:\s*(?:min|mn|m)\b)?)?(?![a-z])|(\d+)\s*(?:minutes?|mins?|mn)\b/g;
  for (let m = re.exec(t); m; m = re.exec(t)) {
    durees.push({ v: m[3] ? Number(m[3]) / 60 : Number(m[1]) + Number(m[2] ?? 0) / 60, debut: m.index, fin: m.index + m[0].length });
  }
  if (durees.length === 1) return valable(durees[0].v);
  if (durees.length > 1) {
    // « 1h + 1h30 » : somme ; la même durée répétée : une seule fois ; sinon ambigu.
    const liees = durees.slice(1).every((d, i) => /^\s*\+\s*$/.test(t.slice(durees[i].fin, d.debut)));
    if (liees) return valable(durees.reduce((s, d) => s + d.v, 0));
    return durees.every((d) => d.v === durees[0].v) ? valable(durees[0].v) : null;
  }
  if (plages.length) return valable(plages.reduce((s, d) => s + d, 0));

  // Nombre seul, avec au plus des mots d'heures supplémentaires : « 2 », « +2 », « HS : 2 ».
  const nombres = t.match(/\d+(?:\.\d+)?/g) ?? [];
  if (nombres.length !== 1) return null;
  const reste = t.replace(nombres[0], ' ').replace(/\b(?:hs|h|heures?|supplementaires?|supp?|sup|nb|nbr|nombre|total|de|d)\b/g, ' ').replace(/[^a-z0-9]+/g, '');
  return reste ? null : valable(Number(nombres[0]));
}

/** Heures d'une saisie : la case « Nombre d'heures », sinon la justification. null : non précisées. */
export function heuresElement(e: Pick<EvpDto, 'type' | 'commentaire' | 'heures'>): number | null {
  if (!avecHeures(e.type)) return null;
  return e.heures != null && e.heures > 0 ? arrondi(e.heures) : heuresDuTexte(e.commentaire);
}

export interface TotauxSaisis {
  /** Heures supplémentaires saisies. */
  heuresSupp: number;
  samedis: number;
  samedisHeures: number;
  renforts: number;
  renfortsHeures: number;
  challenges: number;
  /** Jours d'heures supp. saisies sans nombre d'heures lisible ni montant : à préciser. */
  aPreciser: string[];
  /** Heures supp. par jour (toutes les saisies du jour additionnées). */
  parJour: Map<string, number>;
}

/** Somme de toutes les saisies d'un agent, une à une : aucune n'est écartée, quel que soit le motif du jour. */
export function totauxSaisis(elements: readonly EvpDto[]): TotauxSaisis {
  const r: TotauxSaisis = { heuresSupp: 0, samedis: 0, samedisHeures: 0, renforts: 0, renfortsHeures: 0, challenges: 0, aPreciser: [], parJour: new Map() };
  for (const e of elements) {
    const h = heuresElement(e);
    const jour = e.date.slice(0, 10);
    if (estHeuresSupp(e.type)) {
      if (h === null) { if (!e.montant) r.aPreciser.push(jour); continue; }
      r.heuresSupp += h;
      r.parJour.set(jour, arrondi((r.parJour.get(jour) ?? 0) + h));
    } else if (estRenfort(e.type)) { r.renforts++; r.renfortsHeures += h ?? 0; }
    else if (estSamediEvp(e.type)) { r.samedis++; r.samedisHeures += h ?? 0; }
    else if (estChallenge(e.type)) r.challenges++;
  }
  r.heuresSupp = arrondi(r.heuresSupp);
  r.renfortsHeures = arrondi(r.renfortsHeures);
  r.samedisHeures = arrondi(r.samedisHeures);
  return r;
}

/**
 * v125 — Renfort du samedi : un créneau par volontaire retenu, validés en une fois.
 *
 * La demande indique souvent la répartition voulue dans son motif (« Répartition : 8h : 2 9h : 2 10h : 2
 * 11h : 1 »). Chaque agent coché reçoit d'office le créneau dont l'heure manque le plus ; on peut le changer.
 */

export interface CreneauRenfort {
  id: number;
  label: string;
  /** « 08:00 » */
  start: string;
  workHours: number;
}

export interface BesoinHeure {
  /** Heure de début demandée (8 pour « 8h »). */
  heure: number;
  nombre: number;
}

/** « Répartition : 8h : 2 9h : 2 10h : 2 11h : 1 » → [{8,2},{9,2},{10,2},{11,1}]. */
export function lireRepartition(motif: string | null | undefined): BesoinHeure[] {
  const res: BesoinHeure[] = [];
  if (!motif) return res;
  const re = /(\d{1,2})\s*h(?:\s*(\d{2}))?\s*[:=]\s*(\d{1,2})/gi;
  let m: RegExpExecArray | null;
  while ((m = re.exec(motif)) !== null) {
    const heure = Number(m[1]);
    const nombre = Number(m[3]);
    if (heure >= 0 && heure <= 23 && nombre > 0) {
      const deja = res.find((b) => b.heure === heure);
      if (deja) deja.nombre += nombre;
      else res.push({ heure, nombre });
    }
  }
  return res.sort((a, b) => a.heure - b.heure);
}

export function heureDebut(creneau: Pick<CreneauRenfort, 'start'>): number {
  const h = Number(String(creneau.start ?? '').slice(0, 2));
  return Number.isFinite(h) ? h : -1;
}

/**
 * Créneau proposé au prochain agent coché : celui dont l'heure demandée a le plus de places libres
 * (à égalité, le plus tôt). Sans répartition lisible : le créneau le moins utilisé, puis le plus tôt.
 */
export function creneauParDefaut(
  creneaux: CreneauRenfort[],
  besoins: BesoinHeure[],
  dejaChoisis: number[],
): number | null {
  if (!creneaux.length) return null;
  const utilises = (id: number) => dejaChoisis.filter((x) => x === id).length;
  const parHeure = (h: number) =>
    dejaChoisis.filter((id) => heureDebut(creneaux.find((c) => c.id === id) ?? { start: '' }) === h).length;

  let meilleur: { id: number; manque: number; heure: number } | null = null;
  for (const b of besoins) {
    const manque = b.nombre - parHeure(b.heure);
    if (manque <= 0) continue;
    const c = creneaux.find((x) => heureDebut(x) === b.heure);
    if (!c) continue;
    if (!meilleur || manque > meilleur.manque || (manque === meilleur.manque && b.heure < meilleur.heure)) {
      meilleur = { id: c.id, manque, heure: b.heure };
    }
  }
  if (meilleur) return meilleur.id;

  return [...creneaux].sort((a, b) => utilises(a.id) - utilises(b.id) || heureDebut(a) - heureDebut(b))[0].id;
}

/** Suivi de la répartition : « 8h : 1/2 · 9h : 2/2 … » (créneaux hors répartition ajoutés à la fin). */
export function suiviRepartition(
  creneaux: CreneauRenfort[],
  besoins: BesoinHeure[],
  choisis: number[],
): { heure: number; pris: number; demande: number | null }[] {
  const heuresChoisies = choisis.map((id) => heureDebut(creneaux.find((c) => c.id === id) ?? { start: '' }));
  const lignes = besoins.map((b) => ({
    heure: b.heure,
    pris: heuresChoisies.filter((h) => h === b.heure).length,
    demande: b.nombre as number | null,
  }));
  for (const h of [...new Set(heuresChoisies)].filter((h) => h >= 0 && !besoins.some((b) => b.heure === h))) {
    lignes.push({ heure: h, pris: heuresChoisies.filter((x) => x === h).length, demande: null });
  }
  return lignes.sort((a, b) => a.heure - b.heure);
}

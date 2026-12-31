import type { HoraireFixeAgent, HoraireFixeCreneau } from '../../services/planning.service';

/** Valeur du sélecteur quand les heures sont saisies à la main. */
export const AUTRE_HORAIRE = 'autre';

/** Ligne de saisie : un agent, son horaire de la semaine, et celui du samedi ('' = rotation habituelle). */
export interface LigneHoraireFixe {
  userId: number;
  semaine: string;
  debut: string;
  fin: string;
  samedi: string;
  samediDebut: string;
  samediFin: string;
}

export const cleCreneau = (debut: string, fin: string): string => `${debut}|${fin}`;

/** Horaires proposés le samedi : ceux du samedi s'il y en a, sinon ceux de la semaine. */
export function creneauxDuJour(creneaux: readonly HoraireFixeCreneau[], samedi: boolean): HoraireFixeCreneau[] {
  const duJour = creneaux.filter((c) => c.samedi === samedi);
  return samedi && duJour.length === 0 ? creneaux.filter((c) => !c.samedi) : duJour;
}

function choix(debut: string, fin: string, creneaux: readonly HoraireFixeCreneau[]): string {
  return creneaux.some((c) => c.debut === debut && c.fin === fin) ? cleCreneau(debut, fin) : AUTRE_HORAIRE;
}

export function versLigne(h: HoraireFixeAgent, creneaux: readonly HoraireFixeCreneau[]): LigneHoraireFixe {
  const aSamedi = !!h.samediDebut && !!h.samediFin;
  return {
    userId: h.userId,
    semaine: choix(h.heureDebut, h.heureFin, creneauxDuJour(creneaux, false)),
    debut: h.heureDebut,
    fin: h.heureFin,
    samedi: aSamedi ? choix(h.samediDebut!, h.samediFin!, creneauxDuJour(creneaux, true)) : '',
    samediDebut: h.samediDebut ?? '',
    samediFin: h.samediFin ?? '',
  };
}

/** Nouvelle ligne : reprend les heures de la précédente, pour donner vite le même horaire à plusieurs agents. */
export function nouvelleLigne(
  precedente: LigneHoraireFixe | undefined,
  creneaux: readonly HoraireFixeCreneau[],
): LigneHoraireFixe {
  if (precedente) return { ...precedente, userId: 0 };
  const premier = creneauxDuJour(creneaux, false)[0];
  return {
    userId: 0,
    semaine: premier ? cleCreneau(premier.debut, premier.fin) : AUTRE_HORAIRE,
    debut: premier?.debut ?? '',
    fin: premier?.fin ?? '',
    samedi: '',
    samediDebut: '',
    samediFin: '',
  };
}

/** Le sélecteur a changé : reprend les heures du créneau choisi (« Autre horaire » garde celles affichées). */
export function heuresDuChoix(valeur: string, debut: string, fin: string): { debut: string; fin: string } {
  if (valeur === '') return { debut: '', fin: '' };
  if (valeur === AUTRE_HORAIRE) return { debut, fin };
  const [d, f] = valeur.split('|');
  return { debut: d, fin: f };
}

export function versEnvoi(lignes: readonly LigneHoraireFixe[]): HoraireFixeAgent[] {
  return lignes.map((l) => ({
    userId: Number(l.userId),
    heureDebut: l.debut,
    heureFin: l.fin,
    samediDebut: l.samedi ? l.samediDebut : null,
    samediFin: l.samedi ? l.samediFin : null,
  }));
}

/** Premier problème de saisie, en clair ; null si tout est bon. */
export function problemeSaisie(lignes: readonly LigneHoraireFixe[], nom: (userId: number) => string): string | null {
  const vus = new Set<number>();
  for (const l of lignes) {
    const id = Number(l.userId);
    if (!id) return 'Choisissez un agent sur chaque ligne, ou retirez la ligne vide.';
    if (vus.has(id)) return `${nom(id)} est choisi deux fois.`;
    vus.add(id);
    if (!l.debut || !l.fin) return `${nom(id)} : choisissez un horaire.`;
    if (l.fin <= l.debut) return `${nom(id)} : l'heure de fin doit être après l'heure de début.`;
    if (l.samedi && (!l.samediDebut || !l.samediFin)) return `${nom(id)} : choisissez l'horaire du samedi.`;
    if (l.samedi && l.samediFin <= l.samediDebut)
      return `${nom(id)} : le samedi, l'heure de fin doit être après l'heure de début.`;
  }
  return null;
}

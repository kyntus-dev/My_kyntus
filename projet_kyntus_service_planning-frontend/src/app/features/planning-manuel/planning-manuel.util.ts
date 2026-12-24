/**
 * v131 — Planning Facturation saisi à la main : grille du mois comme le modèle Excel
 * (une ligne par agent, une colonne par jour, « 9h30 » / « OFF » / « Férié »). Fonctions pures.
 */

export interface PlanningManuelEquipe { id: number; nom: string; peutModifier: boolean; agents: number }
export interface PlanningManuelJour {
  jour: string; valeur: string; absence: string | null; ferieNom: string | null; verrouillee: boolean; autre: string | null;
}
export interface PlanningManuelLigne {
  userId: number; nom: string; role: string | null; estMoi: boolean; jours: PlanningManuelJour[];
  /** v141 : unité de l'agent (« Facturation Bytel »…) pour regrouper les lignes comme le modèle Excel. */
  unite?: string | null;
}
export interface PlanningManuelMois {
  equipeId: number; equipe: string; du: string; au: string; peutModifier: boolean; journee: string; lignes: PlanningManuelLigne[];
}
export interface PlanningManuelCase { userId: number; jour: string; valeur: string }
export interface PlanningManuelSaisieResultat { appliquees: number; inchangees: number; erreurs: string[] }
/** v196 — Semaine envoyée par e-mail (« Envoyer par e-mail »). */
export interface PlanningManuelSemaineEnvoyee { planningId: number; weekCode: string; lundi: string; agents: number }

/** v196 — « S52 (8 agents), S53 (7 agents) » : compte rendu de l'envoi par e-mail. */
export function resumeEnvoi(semaines: PlanningManuelSemaineEnvoyee[]): string {
  return semaines
    .map((s) => `${s.weekCode.replace(/^\d{4}-W/, 'S')} (${s.agents} agent${s.agents > 1 ? 's' : ''})`)
    .join(', ');
}

export interface ColonneJour { jour: string; numero: number; initiale: string; semaine: string; debutSemaine: boolean; dimanche: boolean }

const INITIALES = ['D', 'L', 'M', 'M', 'J', 'V', 'S'];

export function dateIso(d: Date): string {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

function depuisIso(iso: string): Date {
  const [a, m, j] = iso.split('-').map(Number);
  return new Date(a, m - 1, j);
}

/** Numéro de semaine ISO (S-49 dans le modèle). */
export function semaineIso(d: Date): number {
  const t = new Date(Date.UTC(d.getFullYear(), d.getMonth(), d.getDate()));
  const jour = t.getUTCDay() || 7;
  t.setUTCDate(t.getUTCDate() + 4 - jour);
  const debut = new Date(Date.UTC(t.getUTCFullYear(), 0, 1));
  return Math.ceil(((t.getTime() - debut.getTime()) / 86_400_000 + 1) / 7);
}

/** Colonnes du mois : jour, initiale, semaine « S-49 » (marquée au lundi et au 1er du mois). */
export function colonnesMois(annee: number, mois: number): ColonneJour[] {
  const res: ColonneJour[] = [];
  for (let d = new Date(annee, mois - 1, 1); d.getMonth() === mois - 1; d = new Date(d.getFullYear(), d.getMonth(), d.getDate() + 1)) {
    res.push({
      jour: dateIso(d),
      numero: d.getDate(),
      initiale: INITIALES[d.getDay()],
      semaine: `S-${semaineIso(d)}`,
      debutSemaine: d.getDay() === 1 || d.getDate() === 1,
      dimanche: d.getDay() === 0,
    });
  }
  return res;
}

export function normaliserTexte(v: unknown): string {
  return String(v ?? '')
    .normalize('NFD')
    .replace(/[̀-ͯ]/g, '')
    .toUpperCase()
    .replace(/[^A-Z0-9]+/g, ' ')
    .trim();
}

/** Écriture d'une case comme dans le modèle : « 9h30 », « OFF », « Férié » ; null si illisible. */
export function normaliserCase(v: unknown): string | null {
  const s = normaliserTexte(v).replace(/ /g, '');
  if (!s || s === 'OFF' || s === 'REPOS' || s === 'R') return 'OFF';
  if (s === 'FERIE' || s === 'F' || s === 'JOURFERIE') return 'Férié';
  const m = /^(\d{1,2})(?:H|:)?(\d{2})?$/.exec(String(v ?? '').trim().toUpperCase().replace(/\s+/g, '').replace(':', 'H'));
  if (!m) return null;
  const h = Number(m[1]);
  const min = m[2] ? Number(m[2]) : 0;
  if (h < 5 || h > 14 || min > 59) return null;
  return `${h}h${String(min).padStart(2, '0')}`;
}

function cleNom(nom: string): string {
  return normaliserTexte(nom).split(' ').filter(Boolean).sort().join(' ');
}

/** Agent de l'équipe pour un nom du fichier : mêmes mots dans n'importe quel ordre, accents et casse ignorés. */
export function trouverAgent(nom: string, lignes: readonly Pick<PlanningManuelLigne, 'userId' | 'nom'>[]): number | null {
  const cle = cleNom(nom);
  if (!cle) return null;
  const exacts = lignes.filter((l) => cleNom(l.nom) === cle);
  if (exacts.length === 1) return exacts[0].userId;
  const lettres = cle.replace(/ /g, '').split('').sort().join('');
  const parLettres = lignes.filter((l) => cleNom(l.nom).replace(/ /g, '').split('').sort().join('') === lettres);
  return parLettres.length === 1 ? parLettres[0].userId : null;
}

/** Date d'une cellule d'en-tête Excel : objet Date, numéro de série Excel ou « jj/mm/aaaa ». */
export function lireDate(v: unknown): string | null {
  if (v instanceof Date && !isNaN(v.getTime())) return dateIso(new Date(v.getFullYear(), v.getMonth(), v.getDate()));
  if (typeof v === 'number' && v > 20000 && v < 80000) {
    const d = new Date(Date.UTC(1899, 11, 30) + Math.round(v) * 86_400_000);
    return dateIso(new Date(d.getUTCFullYear(), d.getUTCMonth(), d.getUTCDate()));
  }
  const m = /^(\d{1,2})[/.-](\d{1,2})[/.-](\d{2,4})$/.exec(String(v ?? '').trim());
  if (!m) return null;
  const a = Number(m[3]) < 100 ? 2000 + Number(m[3]) : Number(m[3]);
  return dateIso(new Date(a, Number(m[2]) - 1, Number(m[1])));
}

export interface ImportPlanning {
  cases: PlanningManuelCase[];
  inconnus: string[];
  illisibles: string[];
  horsMois: number;
}

/**
 * Lit le modèle Excel (tableau de tableaux) : la ligne d'en-tête est celle qui contient le plus de dates ;
 * colonne A = nom de l'agent. Seuls les jours de [du, au] sont gardés.
 */
export function lireImport(aoa: unknown[][], lignes: readonly Pick<PlanningManuelLigne, 'userId' | 'nom'>[], du: string, au: string): ImportPlanning {
  let entete = -1;
  let meilleur = 0;
  aoa.slice(0, 10).forEach((r, i) => {
    const n = (r ?? []).filter((c) => lireDate(c) !== null).length;
    if (n > meilleur) { meilleur = n; entete = i; }
  });
  if (entete < 0 || meilleur < 5) throw new Error('Ligne des dates introuvable : le fichier doit suivre le modèle (dates en en-tête, noms en colonne A).');
  const dates = (aoa[entete] ?? []).map(lireDate);
  const res: ImportPlanning = { cases: [], inconnus: [], illisibles: [], horsMois: 0 };
  for (const r of aoa.slice(entete + 1)) {
    const nom = String(r?.[0] ?? '').trim();
    if (!nom) continue;
    const userId = trouverAgent(nom, lignes);
    if (userId === null) { res.inconnus.push(nom); continue; }
    dates.forEach((jour, i) => {
      if (!jour || i === 0) return;
      if (jour < du || jour > au) { res.horsMois++; return; }
      const valeur = normaliserCase(r?.[i]);
      if (valeur === null) { res.illisibles.push(`${nom} ${jour.slice(8, 10)}/${jour.slice(5, 7)} : « ${String(r?.[i] ?? '')} »`); return; }
      res.cases.push({ userId, jour, valeur });
    });
  }
  return res;
}

/** Feuille au format du modèle : ligne des semaines, ligne des dates, une ligne par agent. */
export function versModele(mois: PlanningManuelMois): unknown[][] {
  const premier = mois.lignes[0]?.jours ?? [];
  const jours = premier.map((j) => j.jour);
  const semaines = ['', ...jours.map((j, i) => {
    const d = depuisIso(j);
    return d.getDay() === 1 || i === 0 ? `S-${semaineIso(d)}` : '';
  })];
  const dates = ['', ...jours.map(depuisIso)];
  return [semaines, dates, ...mois.lignes.map((l) => [l.nom, ...l.jours.map((j) => j.valeur)])];
}

/** Cases modifiées par rapport au planning chargé (une seule entrée par case). */
export function casesModifiees(mois: PlanningManuelMois, saisies: ReadonlyMap<string, string>): PlanningManuelCase[] {
  const res: PlanningManuelCase[] = [];
  for (const l of mois.lignes) {
    for (const j of l.jours) {
      const v = saisies.get(`${l.userId}|${j.jour}`);
      if (v !== undefined && v !== j.valeur) res.push({ userId: l.userId, jour: j.jour, valeur: v });
    }
  }
  return res;
}

/** v141 — Bloc de lignes de la grille, comme les bandes de couleur du modèle Excel. */
export type TeinteGroupe = 'bytel' | 'orange' | 'encadrement' | 'autre';
export interface GroupeLignes { cle: string; libelle: string; teinte: TeinteGroupe; lignes: PlanningManuelLigne[] }

const ENCADREMENT = /r[ée]f[ée]rent|coach|superviseur|manager|chef de projet|^rp$/i;

/**
 * Lignes regroupées comme le modèle : d'abord les agents par unité (Bytel en bleu marine, puis l'autre
 * unité en orange, comme Orange dans le modèle), puis l'encadrement (référents, superviseurs) en gris.
 * Ordre alphabétique dans chaque bloc. Le libellé est le nom réel de l'unité.
 */
export function grouperLignes(lignes: readonly PlanningManuelLigne[]): GroupeLignes[] {
  const tri = (a: PlanningManuelLigne, b: PlanningManuelLigne) => a.nom.localeCompare(b.nom, 'fr', { sensitivity: 'base' });
  const parUnite = new Map<string, PlanningManuelLigne[]>();
  const encadrement: PlanningManuelLigne[] = [];
  for (const l of lignes) {
    if (ENCADREMENT.test((l.role ?? '').trim())) { encadrement.push(l); continue; }
    const u = (l.unite ?? '').trim() || 'Agents';
    parUnite.set(u, [...(parUnite.get(u) ?? []), l]);
  }
  const rang = (u: string) => (/bytel/i.test(u) ? 0 : /orange/i.test(u) ? 1 : 2);
  const unites = [...parUnite.keys()].sort((a, b) => rang(a) - rang(b) || a.localeCompare(b, 'fr', { sensitivity: 'base' }));
  const libres: TeinteGroupe[] = (['bytel', 'orange'] as TeinteGroupe[])
    .filter((t) => !unites.some((u) => (t === 'bytel' ? /bytel/i : /orange/i).test(u)));
  const groupes: GroupeLignes[] = unites.map((u) => ({
    cle: u,
    libelle: u,
    teinte: /bytel/i.test(u) ? 'bytel' : /orange/i.test(u) ? 'orange' : (libres.shift() ?? 'autre'),
    lignes: [...parUnite.get(u)!].sort(tri),
  }));
  if (encadrement.length > 0)
    groupes.push({ cle: '~encadrement', libelle: 'Encadrement', teinte: 'encadrement', lignes: [...encadrement].sort(tri) });
  return groupes;
}

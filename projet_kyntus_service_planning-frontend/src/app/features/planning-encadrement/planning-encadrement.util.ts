import type {
  AlerteEncadrementDto,
  CaseEncadrementDto,
  CaseEncadrementRequest,
  HoraireEncadrementDto,
  MembreEncadrementDto,
  ModeSamedi,
  SemaineEncadrementDto,
} from '../../core/models/planning-encadrement.models';

/** Valeur d'une case dans la liste de choix : « h:12 » (horaire), « Repos », « Conge », « Ferie », ou « Auto ». */
export type ValeurCase = string;

export const AUTO = 'Auto';

/** v204 — Horaires par équipe (12 avant les activités). */
export const MAX_HORAIRES = 40;

/** Libellé court d'un horaire : « Ouverture 07:00–15:00 » ; v204 : précédé de son activité s'il en a une. */
export function libelleHoraire(h: Pick<HoraireEncadrementDto, 'libelle' | 'debut' | 'fin' | 'activite'>): string {
  const activite = (h.activite ?? '').trim();
  return `${activite ? `${activite} · ` : ''}${h.libelle} ${h.debut}–${h.fin}`.trim();
}

// ───────────── v204 : activités du planning ─────────────

/** Clé d'une activité (comme le serveur : sans majuscules ni espaces autour). */
export const cleActivite = (a: string | null | undefined): string => (a ?? '').trim().toLowerCase();

export interface GroupeHoraires {
  activite: string;
  horaires: HoraireEncadrementDto[];
}

/** Horaires rangés par activité, dans leur ordre ; ceux sans activité d'abord (activite = ''). */
export function horairesParActivite(horaires: readonly HoraireEncadrementDto[]): GroupeHoraires[] {
  const groupes = new Map<string, GroupeHoraires>();
  for (const h of horaires) {
    const cle = cleActivite(h.activite);
    if (!groupes.has(cle)) groupes.set(cle, { activite: (h.activite ?? '').trim(), horaires: [] });
    groupes.get(cle)!.horaires.push(h);
  }
  return [...groupes.values()].sort((a, b) => Number(!!a.activite) - Number(!!b.activite));
}

/** Activités proposées aux membres : celles des horaires. */
export function activitesDesHoraires(horaires: readonly HoraireEncadrementDto[]): string[] {
  return horairesParActivite(horaires).map((g) => g.activite).filter((a) => a.length > 0);
}

/** L'horaire est l'ouverture (ou la fin de service) de son activité. */
export function estOuverture(s: SemaineEncadrementDto, horaireId: number | null): boolean {
  return horaireId != null && (s.ouvertureIds ?? (s.ouvertureId != null ? [s.ouvertureId] : [])).includes(horaireId);
}
export function estFinDeService(s: SemaineEncadrementDto, horaireId: number | null): boolean {
  return horaireId != null && (s.finDeServiceIds ?? (s.finDeServiceId != null ? [s.finDeServiceId] : [])).includes(horaireId);
}

const mots = (t: string | null | undefined): string =>
  (t ?? '').normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase().replace(/[^a-z0-9]+/g, ' ').trim();

/**
 * Activité à proposer à un membre : « Superviseurs » pour un superviseur, sinon celle dont le nom (ou une partie :
 * « Tickets qualité ») se retrouve dans sa cellule. Null si rien ne correspond clairement ; rien n'est enregistré.
 */
export function activiteProposee(m: Pick<MembreEncadrementDto, 'role' | 'activite'>, activites: readonly string[]): string | null {
  const role = mots(m.role);
  if (role === 'superviseur' || role === 'manager') return activites.find((a) => mots(a).startsWith('superviseur')) ?? null;
  if (role !== 'referent technique' && role !== 'coach') return null;
  const cellule = mots(m.activite);
  if (!cellule) return null;
  const trouvees = activites.filter((a) =>
    a.split(/[()&+/]/).map(mots).some((p) => p.length >= 5 && (cellule.includes(p) || p.includes(cellule))));
  return trouvees.length === 1 ? trouvees[0] : null;
}

/** Membres sans activité ni horaire fixe alors que les horaires en ont une : la génération choisit pour eux (v211). */
export function membresSansActivite(membres: readonly MembreEncadrementDto[], horaires: readonly HoraireEncadrementDto[]): MembreEncadrementDto[] {
  const cles = new Set(horaires.map((h) => cleActivite(h.activite)));
  if (!activitesDesHoraires(horaires).length || cles.has('')) return [];
  const ids = new Set(horaires.map((h) => h.id));
  return membres.filter((m) => !cles.has(cleActivite(m.activitePlanning)) && !(m.horaireFixeId != null && ids.has(m.horaireFixeId)));
}

/**
 * Modèle « Kyntus Bytel » : activités, arrivées et nombre de personnes du tableau de l'équipe. Fin = arrivée + 9 h
 * (pause comprise), samedi sans minimum. Tout se modifie ensuite ; rien n'est enregistré avant « Enregistrer ».
 */
export function modeleBytel(): HoraireEncadrementDto[] {
  const lignes: [activite: string, heure: number, nombre: number, libelle?: string, pause?: string][] = [
    ['Support technicien', 8, 2], ['Support technicien', 9, 1], ['Support technicien', 10, 1], ['Support technicien', 11, 1],
    ['Malfaçons', 8, 1], ['Malfaçons', 11, 1],
    ['Gestion des RDV & Réclamations (Tickets qualité)', 8, 1], ['Gestion des RDV & Réclamations (Tickets qualité)', 11, 1],
    ['Superviseurs', 9, 1, 'Fixe', '13:00'],
  ];
  const hh = (n: number) => `${String(n).padStart(2, '0')}:00`;
  return lignes.map(([activite, heure, nombre, libelle, pause], ordre) => ({
    id: null, activite, libelle: libelle ?? `${heure}h`, debut: hh(heure), fin: hh(heure + 9), pause: pause ?? null,
    minSemaine: nombre, minSamedi: 0, ordre,
  }));
}

/** Texte d'une case du tableau. v101 : les heures saisies à la main passent avant celles de l'horaire. */
export function texteCase(c: CaseEncadrementDto, horaires: ReadonlyMap<number, HoraireEncadrementDto>): string {
  switch (c.statut) {
    case 'Travail': {
      if (c.debut && c.fin) return `${c.debut}–${c.fin}`;
      const h = c.horaireId != null ? horaires.get(c.horaireId) : undefined;
      // v147 : arrivée et début de pause, comme dans le fichier Excel des équipes.
      if (h?.pause) return `${h.debut} · pause ${h.pause}`;
      return h ? `${h.debut}–${h.fin}` : 'Présent';
    }
    case 'Repos': return 'Repos';
    case 'Conge': return 'Congé';
    case 'Ferie': return 'Férié';
    default: return '—';
  }
}

export function valeurCase(c: CaseEncadrementDto): ValeurCase {
  return c.statut === 'Travail' && c.horaireId != null ? `h:${c.horaireId}` : c.statut || AUTO;
}

/** v101 — Requête « heures saisies à la main » : sur l'horaire de la case (ajusté) ou sans horaire (libre). */
export function requeteHeures(
  poleId: number, lundi: string, userId: number, jour: string, horaireId: number | null, debut: string, fin: string,
): CaseEncadrementRequest {
  return { poleId, lundi, userId, jour, horaireId, statut: 'Travail', debut, fin };
}

/** v101 — Contrôle des heures saisies dans une case. Null si tout va bien. */
export function erreurHeures(debut: string, fin: string): string | null {
  if (!HEURE.test(debut ?? '') || !HEURE.test(fin ?? '')) return 'Heures au format HH:mm (début et fin).';
  if (fin <= debut) return 'L’heure de fin doit suivre l’heure de début.';
  return null;
}

/** Requête d'enregistrement d'une case à partir du choix fait dans la liste. */
export function requeteCase(poleId: number, lundi: string, userId: number, jour: string, valeur: ValeurCase): CaseEncadrementRequest {
  if (valeur.startsWith('h:')) {
    return { poleId, lundi, userId, jour, horaireId: Number(valeur.slice(2)), statut: 'Travail' };
  }
  const statut = (['Repos', 'Conge', 'Ferie', AUTO].includes(valeur) ? valeur : AUTO) as CaseEncadrementRequest['statut'];
  return { poleId, lundi, userId, jour, horaireId: null, statut };
}

/** Effectif par jour et par horaire (clé « jour|horaireId »). */
export function effectifs(s: SemaineEncadrementDto): Map<string, number> {
  const out = new Map<string, number>();
  for (const l of s.lignes) {
    for (const c of l.cases) {
      if (c.statut !== 'Travail' || c.horaireId == null) continue;
      const k = `${c.jour}|${c.horaireId}`;
      out.set(k, (out.get(k) ?? 0) + 1);
    }
  }
  return out;
}

export function alerteDe(s: SemaineEncadrementDto, jour: string, horaireId: number | null): AlerteEncadrementDto | undefined {
  return s.alertes.find((a) => a.jour === jour && a.horaireId === horaireId);
}

/** Nombre de personnes dans chaque groupe du samedi. */
export function repartitionGroupes(membres: readonly Pick<MembreEncadrementDto, 'groupeSamedi'>[]): { g1: number; g2: number } {
  return {
    g1: membres.filter((m) => m.groupeSamedi === 1).length,
    g2: membres.filter((m) => m.groupeSamedi === 2).length,
  };
}

/** Groupe proposé à une nouvelle personne : le moins rempli, G1 à égalité. */
export function groupePourNouveau(membres: readonly Pick<MembreEncadrementDto, 'groupeSamedi'>[]): number {
  const { g1, g2 } = repartitionGroupes(membres);
  return g2 < g1 ? 2 : 1;
}

const HEURE = /^([01]\d|2[0-3]):[0-5]\d$/;

/** Contrôle des horaires avant envoi (le serveur refait les mêmes contrôles). Null si tout va bien. */
export function erreurHoraires(horaires: readonly HoraireEncadrementDto[]): string | null {
  if (horaires.length > MAX_HORAIRES) return `${MAX_HORAIRES} horaires au plus par équipe.`;
  for (const h of horaires) {
    const nom = (h.libelle ?? '').trim();
    if (!nom || nom.length > 60) return 'Chaque horaire a un libellé (60 caractères au plus).';
    if ((h.activite ?? '').trim().length > 80) return `« ${nom} » : activité de 80 caractères au plus.`;
    if (!HEURE.test(h.debut) || !HEURE.test(h.fin)) return `« ${nom} » : heures au format HH:mm.`;
    if (h.fin <= h.debut) return `« ${nom} » : la fin doit suivre le début.`;
    // v147 : début de pause facultatif, entre l'arrivée et la fin.
    if (h.pause) {
      if (!HEURE.test(h.pause)) return `« ${nom} » : début de pause au format HH:mm.`;
      if (h.pause <= h.debut || h.pause >= h.fin) return `« ${nom} » : la pause doit être entre l’arrivée et la fin.`;
    }
    for (const m of [h.minSemaine, h.minSamedi]) {
      if (!Number.isInteger(m) || m < 0 || m > 50) return `« ${nom} » : minimum entre 0 et 50.`;
    }
  }
  return null;
}

/** v147 — Modes du samedi proposés dans l'onglet Membres. */
export const MODES_SAMEDI: readonly { valeur: ModeSamedi; libelle: string }[] = [
  { valeur: 'Groupe', libelle: 'Un samedi sur deux (groupe)' },
  { valeur: 'Tous', libelle: 'Tous les samedis' },
  { valeur: 'TourDeRole', libelle: 'À tour de rôle (un par samedi)' },
  { valeur: 'Jamais', libelle: 'Jamais (repos)' },
];

/** v147 — Samedi d'une personne, en clair : « samedi G1 », « tous les samedis », « samedi à tour de rôle », « pas de samedi ». */
export function libelleSamedi(mode: ModeSamedi | null | undefined, groupe: number): string {
  switch (mode) {
    case 'Tous': return 'tous les samedis';
    case 'TourDeRole': return 'samedi à tour de rôle';
    case 'Jamais': return 'pas de samedi';
    default: return `samedi G${groupe}`;
  }
}

/** Rôle affiché sous le nom (« Référent technique », « Formateur »…). */
export function libelleRole(role: string | null | undefined): string {
  if (!role) return '';
  return role === 'Equipe_Formation' ? 'Équipe formation' : role;
}

// ───────────── v101 : activités en couleur ─────────────

/**
 * Couleurs franches et bien distinctes (texte sombre lisible dessus, thème clair comme sombre),
 * attribuées dans l'ordre alphabétique des activités. v103 : plus soutenues que les pastels de la v101.
 */
export const PALETTE_ACTIVITES: readonly string[] = [
  '#8ab8ff', '#7fd69a', '#ffbe73', '#f59aa6', '#bba3e6', '#6ed6cb',
  '#ffdc5e', '#f7a582', '#b5d27c', '#d7b98e', '#7fcbe8', '#e9a3ec',
];

/** Couleur de chaque activité : une par activité, dans l'ordre alphabétique (stable pour une même liste). */
export function couleursActivites(activites: Iterable<string | null | undefined>): Map<string, string> {
  const noms = [...new Set([...activites].map((a) => (a ?? '').trim()).filter((a) => a.length > 0))]
    .sort((a, b) => a.localeCompare(b, 'fr', { sensitivity: 'base' }));
  return new Map(noms.map((n, i) => [n, PALETTE_ACTIVITES[i % PALETTE_ACTIVITES.length]]));
}

// ───────────── v101 : export Excel ─────────────

export interface CelluleExport {
  texte: string;
  /** Couleur de fond « #rrggbb », ou null. */
  fond: string | null;
  gras?: boolean;
}

export interface TableauManagerial {
  titre: string;
  sousTitre: string;
  entetes: string[];
  lignes: CelluleExport[][];
  pied: CelluleExport[][];
  legende: CelluleExport[];
}

const FONDS_STATUT: Record<string, string> = { Repos: '#d1d5db', Conge: '#f8cbad', Ferie: '#dbeafe' };
const FOND_OUVERTURE = '#fff2cc';
const FOND_FIN = '#ddd6fe';
const FOND_ALERTE = '#f8d7da';

const dateCourte = (iso: string) => {
  const [y, m, d] = iso.slice(0, 10).split('-').map(Number);
  const date = new Date(y, m - 1, d);
  const jour = date.toLocaleDateString('fr-FR', { weekday: 'short' }).replace('.', '');
  return `${jour.charAt(0).toUpperCase()}${jour.slice(1)} ${String(d).padStart(2, '0')}/${String(m).padStart(2, '0')}`;
};

/** Contenu du fichier Excel d'une semaine (fonction pure : testée sans exceljs). */
export function tableauManagerial(s: SemaineEncadrementDto, poleLibelle: string, semaineLibelle: string): TableauManagerial {
  const horaires = new Map(s.horaires.map((h) => [h.id ?? 0, h]));
  const couleurs = couleursActivites(s.lignes.map((l) => l.activite));
  const feries = new Map(s.feries.map((f) => [f.jour, f.nom]));
  const eff = effectifs(s);
  const statut = s.statut === 'Publie' ? 'publiée' : s.statut === 'Brouillon' ? 'brouillon' : 'non générée';

  const lignes = s.lignes.map((l) => {
    const act = (l.activite ?? '').trim();
    return [
      { texte: l.nom, fond: couleurs.get(act) ?? null, gras: true },
      { texte: libelleRole(l.role), fond: null },
      { texte: act, fond: couleurs.get(act) ?? null },
      { texte: libelleSamedi(l.modeSamedi, l.groupeSamedi), fond: null },
      // v102 : case travaillée à la couleur de l'activité ; (O) ouverture, (F) fin de service.
      ...l.cases.map((c): CelluleExport => {
        const ouv = c.statut === 'Travail' && estOuverture(s, c.horaireId);
        const fin = c.statut === 'Travail' && estFinDeService(s, c.horaireId);
        return {
          texte: `${texteCase(c, horaires)}${ouv ? ' (O)' : fin ? ' (F)' : ''}${c.manuel ? ' *' : ''}`,
          fond: c.statut === 'Travail'
            ? (couleurs.get(act) ?? (ouv ? FOND_OUVERTURE : fin ? FOND_FIN : null))
            : FONDS_STATUT[c.statut] ?? null,
        };
      }),
    ];
  });

  const pied = s.horaires.map((h) => [
    { texte: `${libelleHoraire(h)} — minimum ${h.minSemaine} (samedi ${h.minSamedi})`, fond: null, gras: true },
    { texte: '', fond: null }, { texte: '', fond: null }, { texte: '', fond: null },
    ...s.jours.map((j): CelluleExport => {
      if (feries.has(j)) return { texte: '—', fond: null };
      const min = new Date(`${j}T12:00:00`).getDay() === 6 ? h.minSamedi : h.minSemaine;
      const n = eff.get(`${j}|${h.id}`) ?? 0;
      return { texte: `${n} / ${min}`, fond: alerteDe(s, j, h.id) ? FOND_ALERTE : null };
    }),
  ]);

  return {
    titre: poleLibelle ? `Planning managérial — ${poleLibelle} — ${semaineLibelle}` : `Planning managérial — ${semaineLibelle}`,
    sousTitre: `Semaine du ${dateCourte(s.jours[0])} au ${dateCourte(s.jours[5])} · ${statut}`,
    entetes: ['Personne', 'Rôle', 'Activité', 'Samedi', ...s.jours.map((j) => (feries.has(j) ? `${dateCourte(j)} (${feries.get(j)})` : dateCourte(j)))],
    lignes,
    pied,
    legende: [
      ...[...couleurs].map(([nom, fond]) => ({ texte: nom, fond })),
      ...(s.ouvertureId != null || s.ouvertureIds?.length ? [{ texte: '(O) ouverture', fond: null }] : []),
      ...(s.finDeServiceId != null || s.finDeServiceIds?.length ? [{ texte: '(F) fin de service', fond: null }] : []),
      { texte: 'Repos', fond: FONDS_STATUT['Repos'] },
      { texte: 'Congé validé', fond: FONDS_STATUT['Conge'] },
      { texte: 'Férié', fond: FONDS_STATUT['Ferie'] },
      { texte: '* corrigé à la main', fond: null },
    ],
  };
}

/** Nom du fichier : « planning-managerial_<pôle>_S49-2026.xlsx ». */
export function nomFichierManagerial(poleLibelle: string, semaineLibelle: string, annee: number): string {
  const pole = poleLibelle.normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/[^A-Za-z0-9]+/g, '-').replace(/^-|-$/g, '');
  return pole ? `planning-managerial_${pole}_${semaineLibelle}-${annee}.xlsx` : `planning-managerial_${semaineLibelle}-${annee}.xlsx`;
}

/** Génère le classeur (exceljs chargé à la demande) et le télécharge. */
export async function telechargerPlanningManagerial(t: TableauManagerial, fichier: string): Promise<void> {
  const mod = await import('exceljs');
  const ExcelJS = ((mod as unknown) as { default?: typeof import('exceljs') }).default ?? mod;
  const wb = new ExcelJS.Workbook();
  const ws = wb.addWorksheet('Planning managérial');
  const argb = (hex: string | null) => (hex ? `FF${hex.replace('#', '').toUpperCase()}` : null);
  const bord = { style: 'thin' as const, color: { argb: 'FFB0B7C3' } };
  const peindre = (row: import('exceljs').Row, cellules: CelluleExport[]) => {
    cellules.forEach((c, i) => {
      const cell = row.getCell(i + 1);
      cell.border = { top: bord, left: bord, bottom: bord, right: bord };
      cell.alignment = { vertical: 'middle', horizontal: i === 0 ? 'left' : 'center', wrapText: true };
      if (c.gras) cell.font = { bold: true };
      const f = argb(c.fond);
      if (f) cell.fill = { type: 'pattern', pattern: 'solid', fgColor: { argb: f } };
    });
  };

  ws.addRow([t.titre]).font = { bold: true, size: 14 };
  ws.addRow([t.sousTitre]).font = { italic: true, color: { argb: 'FF475569' } };
  ws.addRow([]);
  const tete = ws.addRow(t.entetes);
  tete.height = 30;
  tete.eachCell((cell) => {
    cell.font = { bold: true, color: { argb: 'FF0E1623' } };
    cell.fill = { type: 'pattern', pattern: 'solid', fgColor: { argb: 'FFA9C8EC' } };
    cell.alignment = { vertical: 'middle', horizontal: 'center', wrapText: true };
    cell.border = { top: bord, left: bord, bottom: bord, right: bord };
  });
  for (const l of t.lignes) {
    const row = ws.addRow(l.map((c) => c.texte));
    row.height = 22;
    peindre(row, l);
  }
  if (t.pied.length) {
    ws.addRow([]);
    ws.addRow(['Effectif / minimum par horaire']).font = { bold: true };
    for (const l of t.pied) peindre(ws.addRow(l.map((c) => c.texte)), l);
  }
  ws.addRow([]);
  ws.addRow(['Légende']).font = { bold: true };
  for (const c of t.legende) peindre(ws.addRow([c.texte]), [c]);

  ws.getColumn(1).width = 30;
  ws.getColumn(2).width = 20;
  ws.getColumn(3).width = 22;
  ws.getColumn(4).width = 9;
  for (let i = 5; i < 5 + 6; i++) ws.getColumn(i).width = 16;
  ws.views = [{ state: 'frozen', xSplit: 1, ySplit: 4 }];
  ws.pageSetup = { orientation: 'landscape', fitToPage: true, fitToWidth: 1, fitToHeight: 0 };

  const buffer = (await wb.xlsx.writeBuffer()) as ArrayBuffer;
  const blob = new Blob([buffer], { type: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet' });
  const a = document.createElement('a');
  a.href = URL.createObjectURL(blob);
  a.download = fichier;
  a.click();
  setTimeout(() => URL.revokeObjectURL(a.href), 1000);
}

/**
 * v151 — Message après « Publier » : la semaine part par e-mail à chaque membre (adresse professionnelle).
 */
export function messagePublication(emails: number | null | undefined, membres: number): string {
  if (emails == null) return 'Semaine publiée.';
  if (emails === 0)
    return 'Semaine publiée. Aucun e-mail envoyé : adresses professionnelles manquantes ou envoi des e-mails non configuré.';
  const reste = membres - emails;
  return `Semaine publiée et envoyée par e-mail à ${emails} personne${emails > 1 ? 's' : ''}`
    + (reste > 0 ? ` (${reste} sans adresse professionnelle valide).` : '.');
}

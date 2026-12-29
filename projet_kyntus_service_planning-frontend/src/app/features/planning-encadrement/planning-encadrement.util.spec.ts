import { describe, expect, it } from 'vitest';
import type { HoraireEncadrementDto, SemaineEncadrementDto } from '../../core/models/planning-encadrement.models';
import {
  activiteProposee,
  activitesDesHoraires,
  estFinDeService,
  estOuverture,
  horairesParActivite,
  membresSansActivite,
  modeleBytel,
  messagePublication,
  PALETTE_ACTIVITES,
  alerteDe,
  couleursActivites,
  erreurHeures,
  nomFichierManagerial,
  requeteHeures,
  tableauManagerial,
  effectifs,
  erreurHoraires,
  groupePourNouveau,
  libelleHoraire,
  libelleRole,
  libelleSamedi,
  repartitionGroupes,
  requeteCase,
  texteCase,
  valeurCase,
} from './planning-encadrement.util';

const h = (id: number, debut: string, fin: string, libelle = 'H'): HoraireEncadrementDto =>
  ({ id, libelle, debut, fin, minSemaine: 1, minSamedi: 1, ordre: id });

const semaine = (): SemaineEncadrementDto => ({
  poleId: 1,
  lundi: '2026-12-07',
  statut: 'Brouillon',
  jours: ['2026-12-07', '2026-12-08'],
  horaires: [h(1, '07:00', '15:00'), h(2, '13:00', '21:00')],
  lignes: [
    { userId: 1, nom: 'A', role: 'RP', groupeSamedi: 1, ouvertures: 1, finsDeService: 0,
      cases: [{ jour: '2026-12-07', horaireId: 1, statut: 'Travail', manuel: false }, { jour: '2026-12-08', horaireId: null, statut: 'Conge', manuel: false }] },
    { userId: 2, nom: 'B', role: 'Formateur', groupeSamedi: 2, ouvertures: 1, finsDeService: 1,
      cases: [{ jour: '2026-12-07', horaireId: 1, statut: 'Travail', manuel: true }, { jour: '2026-12-08', horaireId: 2, statut: 'Travail', manuel: false }] },
  ],
  alertes: [{ jour: '2026-12-07', horaireId: 2, minimum: 1, effectif: 0 }],
  feries: [],
  ouvertureId: 1,
  finDeServiceId: 2,
  visible: true,
});

describe('planning de l’encadrement (v100)', () => {
  it('affiche les cases', () => {
    const map = new Map([[1, h(1, '07:00', '15:00')]]);
    expect(texteCase({ jour: 'x', horaireId: 1, statut: 'Travail', manuel: false }, map)).toBe('07:00–15:00');
    expect(texteCase({ jour: 'x', horaireId: null, statut: 'Travail', manuel: false }, map)).toBe('Présent');
    expect(texteCase({ jour: 'x', horaireId: null, statut: 'Conge', manuel: false }, map)).toBe('Congé');
    expect(texteCase({ jour: 'x', horaireId: null, statut: 'Ferie', manuel: false }, map)).toBe('Férié');
    expect(texteCase({ jour: 'x', horaireId: null, statut: '', manuel: false }, map)).toBe('—');
    expect(libelleHoraire(h(1, '07:00', '15:00', 'Ouverture'))).toBe('Ouverture 07:00–15:00');
  });

  it('traduit un choix de la liste en requête', () => {
    expect(requeteCase(1, '2026-12-07', 5, '2026-12-08', 'h:12')).toEqual(
      { poleId: 1, lundi: '2026-12-07', userId: 5, jour: '2026-12-08', horaireId: 12, statut: 'Travail' });
    expect(requeteCase(1, '2026-12-07', 5, '2026-12-08', 'Repos').statut).toBe('Repos');
    expect(requeteCase(1, '2026-12-07', 5, '2026-12-08', 'Auto')).toMatchObject({ statut: 'Auto', horaireId: null });
    expect(requeteCase(1, '2026-12-07', 5, '2026-12-08', 'n’importe quoi').statut).toBe('Auto');
    expect(valeurCase({ jour: 'x', horaireId: 3, statut: 'Travail', manuel: false })).toBe('h:3');
    expect(valeurCase({ jour: 'x', horaireId: null, statut: 'Repos', manuel: false })).toBe('Repos');
    expect(valeurCase({ jour: 'x', horaireId: null, statut: '', manuel: false })).toBe('Auto');
  });

  it('compte les effectifs et retrouve les alertes', () => {
    const s = semaine();
    const e = effectifs(s);
    expect(e.get('2026-12-07|1')).toBe(2);
    expect(e.get('2026-12-08|2')).toBe(1);
    expect(e.get('2026-12-08|1')).toBeUndefined();
    expect(alerteDe(s, '2026-12-07', 2)?.minimum).toBe(1);
    expect(alerteDe(s, '2026-12-07', 1)).toBeUndefined();
  });

  it('équilibre les groupes du samedi', () => {
    expect(groupePourNouveau([])).toBe(1);
    expect(groupePourNouveau([{ groupeSamedi: 1 }])).toBe(2);
    expect(groupePourNouveau([{ groupeSamedi: 1 }, { groupeSamedi: 2 }])).toBe(1);
    expect(repartitionGroupes([{ groupeSamedi: 1 }, { groupeSamedi: 2 }, { groupeSamedi: 2 }])).toEqual({ g1: 1, g2: 2 });
  });

  it('contrôle les horaires avant envoi', () => {
    expect(erreurHoraires([h(1, '07:00', '15:00', 'Ouverture')])).toBeNull();
    expect(erreurHoraires([h(1, '15:00', '07:00', 'X')])).toContain('la fin doit suivre');
    expect(erreurHoraires([h(1, '7h', '15:00', 'X')])).toContain('HH:mm');
    expect(erreurHoraires([h(1, '07:00', '15:00', ' ')])).toContain('libellé');
    expect(erreurHoraires([{ ...h(1, '07:00', '15:00', 'X'), minSemaine: -1 }])).toContain('minimum');
    expect(erreurHoraires(Array.from({ length: 41 }, (_, i) => h(i, '07:00', '15:00', 'X')))).toContain('40 horaires');
  });

  it('nomme les rôles', () => {
    expect(libelleRole('Equipe_Formation')).toBe('Équipe formation');
    expect(libelleRole('Qualiticien')).toBe('Qualiticien');
    expect(libelleRole(null)).toBe('');
  });

  it('v101 — heures saisies à la main', () => {
    const map = new Map([[1, h(1, '07:00', '15:00')]]);
    expect(texteCase({ jour: 'x', horaireId: 1, statut: 'Travail', manuel: true, debut: '07:30', fin: '15:30' }, map)).toBe('07:30–15:30');
    expect(texteCase({ jour: 'x', horaireId: null, statut: 'Travail', manuel: true, debut: '10:00', fin: '14:00' }, map)).toBe('10:00–14:00');
    expect(requeteHeures(1, '2026-12-07', 5, '2026-12-08', null, '10:00', '14:00')).toEqual(
      { poleId: 1, lundi: '2026-12-07', userId: 5, jour: '2026-12-08', horaireId: null, statut: 'Travail', debut: '10:00', fin: '14:00' });
    expect(erreurHeures('10:00', '14:00')).toBeNull();
    expect(erreurHeures('14:00', '10:00')).toContain('fin');
    expect(erreurHeures('10h', '14:00')).toContain('HH:mm');
  });

  it('v101 — une couleur par activité, distincte et stable', () => {
    const c = couleursActivites(['INEO', 'Appels post', null, 'INEO', ' ', 'Formation']);
    expect([...c.keys()]).toEqual(['Appels post', 'Formation', 'INEO']);
    expect(new Set(c.values()).size).toBe(3);
    expect(c.get('Appels post')).toBe(PALETTE_ACTIVITES[0]);
    expect(couleursActivites(['INEO', 'Formation', 'Appels post'])).toEqual(c);
  });

  it('v101 — contenu du fichier Excel', () => {
    const s = { ...semaine(), jours: ['2026-12-07', '2026-12-08', '2026-12-09', '2026-12-10', '2026-12-11', '2026-12-12'] };
    s.lignes = s.lignes.map((l, i) => ({ ...l, activite: i ? 'INEO' : 'Formation', horaireSemaineId: 1, horairePrecedentId: i ? 1 : 2,
      cases: [...l.cases, ...['2026-12-09', '2026-12-10', '2026-12-11', '2026-12-12'].map((jour) => ({ jour, horaireId: null, statut: 'Repos' as const, manuel: false }))] }));
    const t = tableauManagerial(s, 'Orange › INEO', 'S50');
    expect(t.titre).toBe('Planning managérial — Orange › INEO — S50');
    expect(t.entetes.length).toBe(4 + 6);
    expect(t.lignes[0][0]).toMatchObject({ texte: 'A', gras: true });
    expect(t.lignes[0][0].fond).toBe(t.lignes[0][2].fond);
    expect(t.lignes[0][0].fond).not.toBe(t.lignes[1][0].fond);
    // v102 : case travaillée à la couleur de l'activité, (O) = ouverture.
    expect(t.lignes[0][4]).toMatchObject({ texte: '07:00–15:00 (O)', fond: t.lignes[0][2].fond });
    expect(t.lignes[0][5]).toMatchObject({ texte: 'Congé', fond: '#f8cbad' });
    expect(t.lignes[1][4].texte).toBe('07:00–15:00 (O) *');
    expect(t.lignes[1][4].fond).toBe(t.lignes[1][2].fond);
    expect(tableauManagerial(s, '', 'S50').titre).toBe('Planning managérial — S50');
    expect(t.lignes[1].length).toBe(10);
    expect(t.pied[1][4]).toMatchObject({ texte: '0 / 1', fond: '#f8d7da' });
    expect(t.legende.map((l) => l.texte)).toContain('INEO');
  });

  it('v101 — nom du fichier', () => {
    expect(nomFichierManagerial('Orange › Pôle Équipe', 'S50', 2026)).toBe('planning-managerial_Orange-Pole-Equipe_S50-2026.xlsx');
    expect(nomFichierManagerial('', 'S50', 2026)).toBe('planning-managerial_S50-2026.xlsx');
  });
});

describe('v147 — pause, samedi', () => {
  const h = { id: 1, libelle: 'Matin', debut: '09:00', fin: '19:00', minSemaine: 1, minSamedi: 0, ordre: 0, pause: '13:00' };

  it('affiche l’arrivée et le début de pause', () => {
    expect(texteCase({ jour: '2026-12-07', horaireId: 1, statut: 'Travail', manuel: false }, new Map([[1, h]]))).toBe('09:00 · pause 13:00');
  });

  it('contrôle la pause entre l’arrivée et la fin', () => {
    expect(erreurHoraires([h])).toBeNull();
    expect(erreurHoraires([{ ...h, pause: '20:00' }])).toContain('pause');
    expect(erreurHoraires([{ ...h, pause: null }])).toBeNull();
  });

  it('libellé du samedi', () => {
    expect(libelleSamedi('Groupe', 2)).toBe('samedi G2');
    expect(libelleSamedi(null, 1)).toBe('samedi G1');
    expect(libelleSamedi('Tous', 1)).toBe('tous les samedis');
    expect(libelleSamedi('TourDeRole', 1)).toBe('samedi à tour de rôle');
    expect(libelleSamedi('Jamais', 1)).toBe('pas de samedi');
  });
});

describe('v151 — message après publication (e-mails)', () => {
  it('nombre de personnes prévenues par e-mail', () => {
    expect(messagePublication(3, 3)).toBe('Semaine publiée et envoyée par e-mail à 3 personnes.');
    expect(messagePublication(1, 2)).toBe('Semaine publiée et envoyée par e-mail à 1 personne (1 sans adresse professionnelle valide).');
  });
  it('aucun e-mail : la raison est dite', () => {
    expect(messagePublication(0, 4)).toContain('Aucun e-mail envoyé');
    expect(messagePublication(null, 4)).toBe('Semaine publiée.');
  });
});

describe('v204 — planning managérial par activité', () => {
  const modele = () => modeleBytel().map((x, i) => ({ ...x, id: i + 1 }));
  const RDV = 'Gestion des RDV & Réclamations (Tickets qualité)';

  it('modèle Kyntus Bytel : activités, arrivées et nombres du tableau, valide tel quel', () => {
    const m = modeleBytel();
    expect(erreurHoraires(m)).toBeNull();
    expect(horairesParActivite(m).map((g) => [g.activite, g.horaires.map((x) => `${x.debut}×${x.minSemaine}`).join(' ')])).toEqual([
      ['Support technicien', '08:00×2 09:00×1 10:00×1 11:00×1'],
      ['Malfaçons', '08:00×1 11:00×1'],
      [RDV, '08:00×1 11:00×1'],
      ['Superviseurs', '09:00×1'],
    ]);
    expect(m.at(-1)).toMatchObject({ debut: '09:00', pause: '13:00', fin: '18:00' });
  });

  it('activités regroupées sans tenir compte des majuscules ; libellé avec l’activité', () => {
    const l = [h(1, '08:00', '17:00'), { ...h(2, '08:00', '17:00'), activite: 'Malfaçons' }, { ...h(3, '11:00', '20:00'), activite: 'malfaçons ' }];
    expect(activitesDesHoraires(l)).toEqual(['Malfaçons']);
    expect(horairesParActivite(l).map((g) => g.horaires.length)).toEqual([1, 2]);
    expect(libelleHoraire(l[1])).toBe('Malfaçons · H 08:00–17:00');
  });

  it('propose une activité par rôle et par cellule, sinon rien', () => {
    const a = activitesDesHoraires(modele());
    expect(activiteProposee({ role: 'Superviseur', activite: 'Support technicien' }, a)).toBe('Superviseurs');
    expect(activiteProposee({ role: 'Référent technique', activite: 'SUPPORT TECHNICIEN' }, a)).toBe('Support technicien');
    expect(activiteProposee({ role: 'Référent technique', activite: 'Tickets qualité' }, a)).toBe(RDV);
    expect(activiteProposee({ role: 'Référent technique', activite: 'ATLAS' }, a)).toBeNull();
    expect(activiteProposee({ role: 'RP', activite: 'Malfaçons' }, a)).toBeNull();
  });

  it('signale les membres sans activité, sauf horaire fixe ; rien sans activités', () => {
    const m = (userId: number, x = {}) => ({ userId, nom: `P${userId}`, role: null, groupeSamedi: 1, ...x });
    const gens = [m(1), m(2, { activitePlanning: 'malfaçons' }), m(3, { horaireFixeId: 9 }), m(4, { activitePlanning: 'Supprimée' })];
    expect(membresSansActivite(gens, modele()).map((x) => x.userId)).toEqual([1, 4]);
    expect(membresSansActivite(gens, [h(1, '08:00', '17:00')])).toEqual([]);
  });

  it('une ouverture et une fin par activité ; ancien format toujours lu', () => {
    const s = { ...semaine(), ouvertureId: 1, finDeServiceId: 2 };
    expect([estOuverture(s, 1), estOuverture(s, 5), estFinDeService(s, 2)]).toEqual([true, false, true]);
    const t = { ...s, ouvertureId: null, ouvertureIds: [1, 5], finDeServiceIds: [4, 6] };
    expect([estOuverture(t, 5), estFinDeService(t, 6), estFinDeService(t, 2), estOuverture(t, null)]).toEqual([true, true, false, false]);
  });
});

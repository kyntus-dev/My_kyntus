import { describe, expect, it } from 'vitest';
import type { EvpDto, PresenceAgentDto, PresenceJourDto } from '../../../core/models/presence.models';
import {
  CATEGORIES_EVP, COLONNES_FIN, categorieEvp, entetesPaie, hhmmss, joursOuvres, joursPayes, lignePaie, lignesDetailPenalites,
  moisCivilDePeriode, nomsExport, reglesExport, totauxControle, valeursPaie, joursAvantMois, enteteJourAvant, classeurExportPaie,
  COLONNES_PRESENCE, CODES_DEDUITS,
} from './paie.util';
import { penalitesAgent } from './manquements.util';
import { joursDeLaPeriode } from './presence.util';

function jour(date: string, code: string | null, extra: Partial<PresenceJourDto> = {}): PresenceJourDto {
  return {
    jour: date, code, auto: true, codeAuto: code, statut: '', planning: null, arrivee: null, depart: null, pointages: [],
    retardEntreeMinutes: 0, retardPauseMinutes: 0, retardAutorise: false, retardPauseAutorise: false, motifAutorisation: null,
    retardRetenuMinutes: 0, retardAutoriseMinutes: 0, manquePointage: false, commentaire: null, modifiePar: null, modifieLe: null,
    ...extra,
  };
}

function agent(jours: PresenceJourDto[], extra: Partial<PresenceAgentDto> = {}): PresenceAgentDto {
  return {
    userId: 7, nom: 'alpha', type: 'Sous-traitant', pole: 'Pôle 1', poleId: 'p1', cellule: 'Sfr Ftth', celluleId: 'c1',
    service: 'S', dateEntree: null, dateSortie: null, jours,
    totaux: { presents: 0, formation: 0, absences: {}, retardRetenuMinutes: 0, retardAutoriseMinutes: 0, joursEnRetard: 0, manquesPointage: 0, absencesNonQualifiees: 0 },
    pilote: 'ALPHA Agent',
    ...extra,
  };
}

describe('export paie', () => {
  it('reprend les 52 colonnes du fichier d’octobre 2026 (27 jours du lundi au samedi), plus « Statut paie », « Type de formation » (v48) et les colonnes v61', () => {
    const entetes = entetesPaie('2026-10-01', '2026-10-31');
    // v61 : + 3 colonnes de présence, + 6 catégories d'EVP, + 5 colonnes d'heures supplémentaires.
    // v195 : + AT, ENF, PAT (affichés, non déduits). v200 : + Jours vides (non payés).
    expect(entetes).toHaveLength(54 + 3 + 6 + 5 + 3 + 2 + 6); // v214 : + 6 colonnes de saisies
    expect(entetes.slice(0, 4)).toEqual(['Type', 'Affectation', 'Pilote', 'jeu\n01/10']);
    expect(entetes).not.toContain('dim\n04/10');
    expect(entetes.slice(-2)).toEqual(['Sortie (AR)', 'Statut paie']);
    expect(entetes.slice(-49, -42)).toEqual(['Formation', 'Type de formation', 'Date entrée', 'Abs. partielle', 'ABS N (déduit)', 'AM (déduit)', 'AR (déduit)']);
    // Les colonnes existantes gardent leur ordre relatif.
    const ordre = ['Jrs travaillés', 'Total des absences', 'Cumul retards', 'Manque de Pointage', 'Commentaire Présence', 'Éléments Variables de Paie', 'Total EVP', 'Montant pénalité', 'Origine pénalité', 'Sortie (AR)', 'Statut paie'];
    expect(ordre.map((c) => entetes.indexOf(c))).toEqual([...ordre.map((c) => entetes.indexOf(c))].sort((a, b) => a - b));
    expect(hhmmss(1505)).toBe('25:05:00');
  });

  it('paie sur 26 jours : mois complet = 26 − absences ; jours de production sinon ; entier ; jamais négatif', () => {
    expect(joursPayes(27, 27, 3)).toBe(23);
    expect(joursPayes(26, 26, 0)).toBe(26);
    expect(joursPayes(24, 24, 0)).toBe(26); // février complet : forfait
    expect(joursPayes(15, 27, 1)).toBe(14);
    expect(joursPayes(12, 27, 0)).toBe(12); // l'ancien prorata donnait 11,56
    expect(joursPayes(26, 27, 0)).toBe(26); // borné au forfait
    for (let p = 0; p <= 27; p++) for (let a = 0; a <= 5; a++) expect(Number.isInteger(joursPayes(p, 27, a))).toBe(true);
    expect(joursPayes(1, 27, 1)).toBe(0);
    expect(joursPayes(0, 27, 0)).toBe(0);
  });

  it('jours travaillés = 26 − absences déduites (ABS comprise, v201) ; CP payé ; REC déduit (v214)', () => {
    const du = '2026-10-01';
    const au = '2026-10-31';
    const codes: Record<string, string> = {
      '2026-10-01': 'ABS N', '2026-10-02': 'AM', '2026-10-03': 'CP', '2026-10-05': 'ABS', '2026-10-06': 'REC', '2026-10-07': 'MAT',
    };
    const jours = joursDeLaPeriode(du, au).map((d) => jour(d, codes[d] ?? 'P', d === '2026-10-08'
      ? { commentaire: 'Justificatif reçu', modifiePar: 'sup', absencePartielle: true }
      : {}));
    const evp: EvpDto[] = [
      { id: 2, userId: 7, agent: '', date: '2026-10-20', type: 'Prime', montant: 300, commentaire: 'Objectif', auteur: null, createdAt: '' },
      { id: 1, userId: 7, agent: '', date: '2026-10-05', type: 'Heures Supp. (à valoriser)', montant: 0, commentaire: '4 h', auteur: null, createdAt: '' },
      { id: 3, userId: 8, agent: '', date: '2026-10-05', type: 'Prime', montant: 999, commentaire: 'autre', auteur: null, createdAt: '' },
    ];
    const a = agent(jours, { totaux: { ...agent([]).totaux, retardRetenuMinutes: 125, manquesPointage: 2 } });
    const l = lignePaie(a, evp, du, au);

    expect(joursOuvres(du, au)).toHaveLength(27);
    expect(l.totalAbsences).toBe(5);
    expect(l.deduits.ABS).toBe(1);
    expect(l.nonDeduits).toEqual({ CP: 1 });
    expect(l.deduits.REC).toBe(1);
    expect(l.jrsTravailles).toBe(21);
    expect(l.statutPaie).toBe('Production');
    expect(l.type).toBe('Sous-Traitant');
    expect(l.affectation).toBe('SFR FTTH');
    expect(l.cumulRetards).toBe('02:05:00');
    expect(l.penalite).toBe(0);
    expect(l.originePenalite).toBe('');
    expect(l.absPartielle).toBe(1);
    expect(l.commentaires).toBe('08/10 : (sup) Justificatif reçu');
    // v61 : détail regroupé par type, sans les longs commentaires ; montants rangés par catégorie.
    expect(l.evp).toBe('Heures Supp. (à valoriser) = 4 h : 4 h (05/10) | Prime : 300 (20/10)');
    expect(l.evpCategories).toEqual([0, 0, 300, 0, 0, 0]);
    expect(l.joursPresents).toBe(21);
    expect(l.presentsParDefaut).toBe(0);
    expect(l.totalEvp).toBe(300);
    expect(l.alertes).toContain('EVP à valoriser');
    expect(valeursPaie(l)).toHaveLength(entetesPaie(du, au).length);
    const avecPenalite = lignePaie(a, evp, du, au, { montant: 250, details: [], origine: 'R01 ×1', disciplinaires: 0, alertes: [], occurrences: [] });
    expect(avecPenalite.penalite).toBe(-250);
    expect(avecPenalite.originePenalite).toBe('R01 ×1');
  });

  it('formation en jours lundi-samedi, intégration puis sortie : prorata, AR jusqu’à la sortie', () => {
    const du = '2026-10-01';
    const au = '2026-10-31';
    const jours = joursDeLaPeriode(du, au).map((d) => jour(d, d >= '2026-10-12' && d <= '2026-10-14' ? 'AR' : 'FOR'));
    const l = lignePaie(agent(jours, {
      dateEntree: '2026-09-28', dateSortie: '2026-10-12', formationDu: '2026-09-28', formationAu: '2026-10-11',
    }), [], du, au);

    expect(l.formation).toBe(9);
    expect(l.joursProduction).toBe(1);
    expect(l.deduits.AR).toBe(1);
    expect(l.dateEntree).toBe('28/09/2026');
    expect(l.sortie).toBe('Sorti le 12/10/2026 (pendant la période) — à vérifier');
    expect(l.jrsTravailles).toBe(0);
    expect(l.statutPaie).toBe('Intégré en production le 12/10/2026 (prorata)');
  });

  it('agent en formation : dans l’export, hors paie, absences et retards ignorés', () => {
    const du = '2026-10-01';
    const au = '2026-10-31';
    const jours = joursDeLaPeriode(du, au).map((d) => jour(d, d === '2026-10-05' ? 'ABS N' : 'FOR'));
    const l = lignePaie(agent(jours, { enFormation: true, formationDu: '2026-09-28', formationAu: null, dateEntree: '2026-09-28' }), [], du, au);
    expect(l.formation).toBe(27);
    expect(l.joursProduction).toBe(0);
    expect(l.totalAbsences).toBe(0);
    expect(l.jrsTravailles).toBe(0);
    expect(l.statutPaie).toBe('En formation – hors paie');
  });

  it('intégré en production le 15 : jours de production ouvrés (entiers), absences de production seules', () => {
    const du = '2026-10-01';
    const au = '2026-10-31';
    const codes: Record<string, string> = { '2026-10-06': 'ABS N', '2026-10-20': 'ABS N' };
    const jours = joursDeLaPeriode(du, au).map((d) => jour(d, codes[d] ?? 'P'));
    const l = lignePaie(agent(jours, { enFormation: false, formationDu: '2026-09-28', formationAu: '2026-10-14' }), [], du, au);
    expect(l.formation).toBe(12);
    expect(l.joursProduction).toBe(15);
    expect(l.deduits['ABS N']).toBe(1);
    expect(l.jrsTravailles).toBe(14);
    expect(l.statutPaie).toBe('Intégré en production le 15/10/2026 (prorata)');
  });

  it('nomme la feuille et le fichier comme l’export actuel', () => {
    expect(nomsExport('2026-10-24', '2026-11-23')).toEqual({
      feuille: 'Récap 24-10 au 23-11',
      fichier: 'recap_absences_2026-10-24_2026-11-23.xlsx',
    });
  });
});

describe('export paie v37 : formation en couleur, détail et contrôle', () => {
  const du = '2026-10-01';
  const au = '2026-10-31';

  it('distingue en formation, formation terminée et production', () => {
    const tous = joursDeLaPeriode(du, au);
    const enFormation = lignePaie(agent(tous.map((d) => jour(d, 'FOR')), { enFormation: true, formationDu: '2026-09-28', formationAu: null }), [], du, au);
    const integre = lignePaie(agent(tous.map((d) => jour(d, 'P')), { enFormation: false, formationDu: '2026-09-28', formationAu: '2026-10-14' }), [], du, au);
    const production = lignePaie(agent(tous.map((d) => jour(d, 'P'))), [], du, au);
    expect([enFormation.etatFormation, integre.etatFormation, production.etatFormation]).toEqual(['en-formation', 'integre', 'production']);
    const totaux = new Map(totauxControle([enFormation, integre, production]));
    expect(totaux.get('dont agents en formation – hors paie (bleu)')).toBe(1);
    expect(totaux.get('dont formation terminée pendant la période – prorata (vert d’eau)')).toBe(1);
    expect(totaux.get('Total jours travaillés')).toBe(0 + integre.jrsTravailles + 26);
  });

  it('feuille « Détail pénalités » : une ligne par retard, somme = Montant pénalité', () => {
    const codes: Record<string, Partial<PresenceJourDto>> = {
      '2026-10-05': { retardEntreeMinutes: 45 },
      '2026-10-06': { retardEntreeMinutes: 90 },
      '2026-10-07': { retardEntreeMinutes: 40 },
    };
    const a = agent(joursDeLaPeriode(du, au).map((d) => jour(d, 'P', codes[d] ?? {})));
    const pen = penalitesAgent(a, { du, au, saisies: [], precedents: [null, null] });
    const l = lignePaie(a, [], du, au, pen);
    const det = lignesDetailPenalites([l]);
    expect(det.map((r) => r[3])).toEqual(['R01', 'R02', 'R01']);
    expect(det.map((r) => r[7])).toEqual([-50, -100, -50]);
    expect(det.reduce((s, r) => s + (r[7] as number), 0)).toBe(l.penalite);
    expect(l.penalite).toBe(-200);
  });
});

describe('export paie v61 : mois civil + décalage (absences du 24 au 23)', () => {
  // Paie de novembre 2026 : colonnes 01/11 → 30/11 ; absences 24/10 → 23/11 ; 24/11 → 30/11 présents par défaut.
  const du = '2026-10-24';
  const au = '2026-11-23';
  const mois = moisCivilDePeriode(au);

  function grilles(codes: Record<string, string>, extra: Partial<PresenceAgentDto> = {}, jourExtra: Record<string, Partial<PresenceJourDto>> = {}) {
    const ref = agent(joursDeLaPeriode(du, au).map((d) => jour(d, codes[d] ?? 'P', jourExtra[d] ?? {})), extra);
    const civ = agent(joursDeLaPeriode(mois.du, mois.au).map((d) => jour(d, codes[d] ?? 'P', jourExtra[d] ?? {})), extra);
    return { ref, civ };
  }

  it('mois civil du 23 : du 1er au dernier jour', () => {
    expect(mois).toEqual({ du: '2026-11-01', au: '2026-11-30' });
    expect(moisCivilDePeriode('2026-12-23')).toEqual({ du: '2026-12-01', au: '2026-12-31' });
    expect(moisCivilDePeriode('2027-02-23')).toEqual({ du: '2027-02-01', au: '2027-02-28' });
  });

  it('mois complet : 26 − absences du 24/10 au 23/11 ; du 24/11 au 30/11 présent par défaut, sans double comptage', () => {
    const { ref, civ } = grilles({ '2026-10-27': 'ABS N', '2026-11-05': 'AM', '2026-11-10': 'CP', '2026-11-25': 'ABS N' });
    const l = lignePaie(ref, [], du, au, undefined, { mois, agentMois: civ });

    expect(l.jours).toHaveLength(25); // novembre 2026 du lundi au samedi
    expect(l.joursProduction).toBe(25);
    expect(l.deduits['ABS N']).toBe(1); // 27/10 (le 25/11 sera déduit en décembre)
    expect(l.deduits.AM).toBe(1);
    expect(l.nonDeduits.CP).toBe(1);
    expect(l.totalAbsences).toBe(2);
    expect(l.absencesAvantMois).toBe(1);
    expect(l.jrsTravailles).toBe(24);
    const i25 = joursOuvres(mois.du, mois.au).indexOf('2026-11-25');
    expect(l.jours[i25]).toBe('ABS N'); // v184 : jour passé → code réel (pas de « P » s'il n'était pas là)
    expect(l.presentsParDefaut).toBe(6); // 24, 25, 26, 27, 28, 30
    expect(l.statutPaie).toBe('Production');
  });

  it('v213 : présence automatique du 24 à la fin du mois, P affiché d’avance ; un jour passé montre la réalité', () => {
    const { ref, civ } = grilles({ '2026-11-24': 'P', '2026-11-25': 'AM' });
    const l = lignePaie(ref, [], du, au, undefined, { mois, agentMois: civ, aujourdhui: '2026-11-25' });
    const col = joursOuvres(mois.du, mois.au);
    expect(l.jours[col.indexOf('2026-11-24')]).toBe('P');
    expect(l.jours[col.indexOf('2026-11-25')]).toBe('AM');
    expect(l.jours[col.indexOf('2026-11-26')]).toBe('P');
    expect(l.jours[col.indexOf('2026-11-30')]).toBe('P');
    // Samedi 28/11 : pas de P affiché d'avance.
    expect(l.jours[col.indexOf('2026-11-28')]).toBe('');
    expect(col.filter((_, i) => l.joursAuto[i])).toEqual(['2026-11-26', '2026-11-27', '2026-11-30']);
    expect(l.presentsParDefaut).toBe(6);
  });

  it('nouvel entrant le 10/11 : jours de production depuis son arrivée réelle, absences d’avant ignorées', () => {
    const { ref, civ } = grilles({ '2026-10-27': 'ABS N', '2026-11-12': 'AM' }, { dateEntree: '2026-11-10' });
    const l = lignePaie(ref, [], du, au, undefined, { mois, agentMois: civ });
    expect(l.joursProduction).toBe(18);
    expect(l.totalAbsences).toBe(1);
    expect(l.absencesAvantMois).toBe(0);
    expect(l.jrsTravailles).toBe(17); // v64 : 18 jours de production ouvrés − 1 (entier)
    expect(l.dateEntree).toBe('10/11/2026');
    expect(l.statutPaie).toBe('Prorata (entrée, sortie ou formation)');
  });

  it('agent sortant le 26/11 : prorata jusqu’à la sortie, jours suivants vides, signalé', () => {
    const { ref, civ } = grilles({}, { dateSortie: '2026-11-26' });
    const l = lignePaie(ref, [], du, au, undefined, { mois, agentMois: civ });
    const cols = joursOuvres(mois.du, mois.au);
    expect(l.joursProduction).toBe(22);
    expect(l.jrsTravailles).toBe(22); // v64 : 22 jours de production ouvrés (entier)
    expect(['2026-11-27', '2026-11-28', '2026-11-30'].map((d) => l.jours[cols.indexOf(d)])).toEqual(['', '', '']);
    expect(l.presentsParDefaut).toBe(3);
    expect(l.sortie).toBe('Sorti le 26/11/2026 (pendant la période) — à vérifier');
  });

  it('changement de contrat dans le mois : un seul agent, une seule ligne, mêmes jours', () => {
    const { ref, civ } = grilles({ '2026-11-05': 'AM' }, { cellule: 'Bytel Kyntus' });
    const l = lignePaie(ref, [], du, au, undefined, { mois, agentMois: { ...civ, cellule: 'Sfr Ftth' } });
    expect(l.affectation).toBe('BYTEL KYNTUS');
    expect(l.totalAbsences).toBe(1);
    expect(l.jrsTravailles).toBe(25);
  });

  it('heures supplémentaires : totalisées par catégorie sur la période 24 → 23, détail par date', () => {
    const { ref, civ } = grilles({}, {}, {
      '2026-11-03': { hsAvant21Minutes: 60, finPrevue: '19:00' },
      '2026-11-05': { hsAvant21Minutes: 120, hsApres21Minutes: 60, finPrevue: '19:00' },
      '2026-11-08': { hsDimancheFerieMinutes: 390 },
      '2026-11-25': { hsAvant21Minutes: 90, finPrevue: '19:00' }, // compté en décembre
    });
    const l = lignePaie(ref, [], du, au, undefined, { mois, agentMois: civ });
    expect([l.hsAvant21, l.hsApres21, l.hsDimancheFerie, l.hsTotal]).toEqual([3, 1, 6.5, 10.5]);
    expect(l.hsDetail).toBe('03/11 1h (fin prévue 19:00) | 05/11 2h + 1h après 21h (fin prévue 19:00) | 08/11 6h30 dim./férié');
    const totaux = new Map(totauxControle([l]));
    expect(totaux.get('Total heures supplémentaires (h)')).toBe(10.5);
    const v = valeursPaie(l);
    // v69 : les jours du 24/10 au 31/10 (absences seulement) précèdent les jours du mois.
    const e = entetesPaie(mois.du, mois.au, joursAvantMois(du, mois));
    expect(v).toHaveLength(e.length);
    expect(v[e.indexOf('Total HS (h)')]).toBe(10.5);
    expect(v[e.indexOf('Abs. déduites avant le 1er')]).toBe(0);
  });

  it('catégories d’EVP et noms du fichier', () => {
    expect(['Heures Supp. (à valoriser)', 'Samedis (à valoriser)', 'Challenges (à valoriser)', 'Prime', 'Indemnité', 'Rappel de salaire', 'Retenue', 'Avance sur salaire', 'Autre', 'Type perso']
      .map(categorieEvp)).toEqual([0, 1, 2, 2, 3, 3, 4, 4, 5, 5]);
    expect(CATEGORIES_EVP.every((c) => (COLONNES_FIN as readonly string[]).includes(c.colonne))).toBe(true);
    // v69 : natures de la fenêtre Journée, sans nouvelle colonne dans le fichier.
    expect(['Sanctions', 'Renforts (à valoriser)'].map(categorieEvp)).toEqual([4, 5]);
    const n = nomsExport(du, au, mois);
    expect(n).toEqual({ feuille: 'Récap 11-2026 abs 24-10→23-11', fichier: 'recap_paie_2026-11_absences_2026-10-24_2026-11-23.xlsx' });
    expect(n.feuille.length).toBeLessThanOrEqual(31);
    expect(reglesExport(du, au, mois)[2]).toContain('Du 24/11/2026 au 30/11/2026 : présence automatique pour tous');
  });
});

describe('export paie v69 : jours du 24 à la fin du mois précédent (absences seulement)', () => {
  const du = '2026-10-24';
  const au = '2026-11-23';
  const mois = moisCivilDePeriode(au);
  const codes: Record<string, string> = { '2026-10-27': 'ABS N', '2026-10-29': 'CP', '2026-11-05': 'AM' };
  const ref = agent(joursDeLaPeriode(du, au).map((d) => jour(d, codes[d] ?? 'P')));
  const civ = agent(joursDeLaPeriode(mois.du, mois.au).map((d) => jour(d, codes[d] ?? 'P')));

  it('jours du 24/10 au 31/10, du lundi au samedi ; rien en mois civil simple', () => {
    expect(joursAvantMois(du, mois)).toEqual(['2026-10-24', '2026-10-26', '2026-10-27', '2026-10-28', '2026-10-29', '2026-10-30', '2026-10-31']);
    expect(joursAvantMois('2026-11-01', mois)).toEqual([]);
    expect(joursAvantMois(du, null)).toEqual([]);
    expect(enteteJourAvant('2026-10-27')).toBe('mar\n27/10\nabs.');
  });

  it('les codes affichés justifient « Abs. déduites avant le 1er » ; aucun autre calcul ne change', () => {
    const avec = lignePaie(ref, [], du, au, undefined, { mois, agentMois: civ });
    expect(avec.joursAvant).toEqual(['P', 'P', 'ABS N', 'P', 'CP', 'P', 'P']);
    const deduitsAvant = avec.joursAvant.filter((c) => (CODES_DEDUITS as readonly string[]).includes(c)).length;
    expect(deduitsAvant).toBe(avec.absencesAvantMois);
    // Mêmes résultats qu'avant la v69 : 26 − 2 absences déduites (27/10 ABS N, 05/11 AM).
    expect(avec.jours).toHaveLength(25);
    expect(avec.jrsTravailles).toBe(24);
    expect(avec.totalAbsences).toBe(2);
    expect(avec.joursPresents + avec.presentsParDefaut).toBe(24);
    // Hors mode paie : aucune colonne en plus.
    expect(lignePaie(ref, [], du, au).joursAvant).toEqual([]);
  });

  it('en-têtes et valeurs alignés ; colonnes du fichier inchangées après les jours', () => {
    const l = lignePaie(ref, [], du, au, undefined, { mois, agentMois: civ });
    const e = entetesPaie(mois.du, mois.au, joursAvantMois(du, mois));
    const v = valeursPaie(l);
    expect(v).toHaveLength(e.length);
    expect(e.slice(3, 10).every((h) => h.endsWith('abs.'))).toBe(true);
    expect(e[10]).toContain('02/11'); // 01/11/2026 est un dimanche
    expect(e.slice(-COLONNES_FIN.length)).toEqual([...COLONNES_FIN]);
    expect(v[e.indexOf(COLONNES_PRESENCE[2])]).toBe(1);
    expect(v[5]).toBe('ABS N');
  });

  it('le fichier Excel contient les colonnes « abs. » grisées et la règle', async () => {
    const l = lignePaie(ref, [], du, au, undefined, { mois, agentMois: civ });
    const buf = await classeurExportPaie([l], du, au, mois);
    const ExcelJS = (await import('exceljs')).default;
    const wb = new ExcelJS.Workbook();
    await wb.xlsx.load(buf);
    const ws = wb.worksheets[0];
    expect(String(ws.getRow(1).getCell(4).value)).toBe('sam\n24/10\nabs.');
    expect(String(ws.getRow(1).getCell(11).value)).toContain('02/11');
    expect(ws.getRow(2).getCell(6).value).toBe('ABS N');
    const fond = (c: import('exceljs').Cell) => (c.fill as { fgColor?: { argb?: string } } | undefined)?.fgColor?.argb;
    expect(fond(ws.getRow(1).getCell(4))).toBe('FF6B7280'); // en-tête « abs. » gris
    expect(fond(ws.getRow(2).getCell(4))).toBe('FFF3F4F6'); // jours « abs. » sur fond gris
    expect(fond(ws.getRow(1).getCell(11))).toBe('FF1F2937'); // jours du mois : en-tête habituel
    expect(fond(ws.getRow(2).getCell(11))).toBeUndefined();
    const regles = wb.getWorksheet('Règles et contrôle')!;
    const textes: string[] = [];
    regles.eachRow((r) => textes.push(String(r.getCell(1).value ?? '')));
    expect(textes.some((t) => t.includes('Colonnes « abs. »'))).toBe(true);
  });
});

describe('v195 — chaque motif pris en compte, absence partielle et retard justifié', () => {
  const du = '2026-10-01';
  const au = '2026-10-31';

  it('AT, ENF et PAT : comptés, affichés et déduits (v214)', () => {
    const codes: Record<string, string> = { '2026-10-01': 'AT', '2026-10-02': 'ENF', '2026-10-03': 'PAT', '2026-10-05': 'AM' };
    const l = lignePaie(agent(joursDeLaPeriode(du, au).map((d) => jour(d, codes[d] ?? 'P'))), [], du, au);
    expect(l.deduits.AT).toBe(1);
    expect(l.deduits.ENF).toBe(1);
    expect(l.deduits.PAT).toBe(1);
    expect(l.totalAbsences).toBe(4);
    expect(l.jrsTravailles).toBe(22);
    const entetes = entetesPaie(du, au);
    const v = valeursPaie(l);
    expect(v[entetes.indexOf('AT (déduit)')]).toBe(1);
    expect(v[entetes.indexOf('PAT (déduit)')]).toBe(1);
  });

  it('absence partielle pointée : ni comptée ni déduite, même avec un motif ; comptée présente', () => {
    const jours = joursDeLaPeriode(du, au).map((d) => d === '2026-10-06'
      ? jour(d, 'ABS N', { absencePartielle: true, pointages: ['11:00', '18:00'] })
      : jour(d, 'P'));
    const l = lignePaie(agent(jours), [], du, au);
    expect(l.deduits['ABS N']).toBe(0);
    expect(l.totalAbsences).toBe(0);
    expect(l.absPartielle).toBe(1);
    expect(l.joursPresents).toBe(27);
    // v214 : même sans pointage, une absence partielle compte comme travaillée.
    const sans = lignePaie(agent(joursDeLaPeriode(du, au).map((d) => d === '2026-10-06'
      ? jour(d, 'ABS N', { absencePartielle: true }) : jour(d, 'P'))), [], du, au);
    expect(sans.deduits['ABS N']).toBe(0);
  });

  it('retard autorisé (ou justifié par une absence partielle) : ni cumul, ni pénalité', () => {
    const jours = joursDeLaPeriode(du, au).map((d) => d === '2026-10-06'
      ? jour(d, 'P', { retardEntreeMinutes: 90, retardAutorise: true, retardAutoriseMinutes: 90 })
      : jour(d, 'P'));
    const a = agent(jours);
    expect(penalitesAgent(a, { du, au, saisies: [], precedents: [null, null] }).occurrences).toHaveLength(0);
    // Le même retard non autorisé est pénalisé (R02).
    const nonAut = agent(joursDeLaPeriode(du, au).map((d) => d === '2026-10-06'
      ? jour(d, 'P', { retardEntreeMinutes: 90, retardRetenuMinutes: 90 }) : jour(d, 'P')));
    expect(penalitesAgent(nonAut, { du, au, saisies: [], precedents: [null, null] }).occurrences.map((o) => o.code)).toEqual(['R02']);
    expect(lignePaie(a, [], du, au).cumulRetards).toBe('00:00:00');
  });
});

describe('v200 — jours vides non payés (le pointage avant la date d’entrée)', () => {
  const du = '2026-11-24';
  const au = '2026-12-23';
  const mois = moisCivilDePeriode(au);
  const samediOuDimanche = (d: string) => [0, 6].includes(new Date(`${d}T12:00:00`).getDay());
  /** Codes par défaut : P du lundi au vendredi, vide le week-end, F le 25/12. */
  const ligne = (code: (d: string) => string | null | undefined, extra: Partial<PresenceAgentDto> = {}, aujourdhui = '2027-01-05') => {
    const c = (d: string) => {
      const v = code(d);
      return v !== undefined ? v : d === '2026-12-25' ? 'F' : samediOuDimanche(d) ? null : 'P';
    };
    const ref = agent(joursDeLaPeriode(du, au).map((d) => jour(d, c(d))), extra);
    const civ = agent(joursDeLaPeriode(mois.du, mois.au).map((d) => jour(d, c(d))), extra);
    return lignePaie(ref, [], du, au, undefined, { mois, agentMois: civ, aujourdhui });
  };

  it('mois complet, samedis non travaillés : toujours 26', () => {
    const l = ligne(() => undefined);
    expect([l.jrsTravailles, l.joursVides, l.statutPaie]).toEqual([26, 0, 'Production']);
  });

  it('cas réel : rien du 27/11 au 15/12, présent depuis le 16/12 : 14 avec la date d’entrée ; sans elle, novembre payé d’avance est repris → 11', () => {
    const cas = (d: string) => d >= '2026-11-25' && d <= '2026-12-15' && d !== '2026-11-26' ? null
      : d === '2026-12-19' ? 'P' : d === '2026-12-24' ? 'ABS N' : undefined;
    for (const aujourdhui of ['2026-12-28', '2027-01-05']) {
      const l = ligne(cas, {}, aujourdhui);
      expect([l.jrsTravailles, l.joursVides, l.statutPaie]).toEqual([11, 15, 'Jours vides non payés']);
      expect(l.alertes).toContain('15 jour(s) vide(s) non payé(s) à vérifier');
      expect(ligne(cas, { dateEntree: '2026-12-16' }, aujourdhui).jrsTravailles).toBe(14);
    }
  });

  it('entré dans l’application le 01/12 mais venu le 16/12 : 14 aussi', () => {
    expect(ligne((d) => d <= '2026-12-15' ? null : undefined, { dateEntree: '2026-12-01' }).jrsTravailles).toBe(14);
  });

  it('un jour vide isolé, ou une semaine vide (samedi compris)', () => {
    expect(ligne((d) => d === '2026-12-09' ? null : undefined).jrsTravailles).toBe(25);
    expect(ligne((d) => d === '2026-12-01' ? null : undefined).jrsTravailles).toBe(25);
    const l = ligne((d) => d >= '2026-12-07' && d <= '2026-12-11' ? null : undefined);
    expect([l.jrsTravailles, l.joursVides]).toEqual([20, 6]);
  });

  it('samedi travaillé : le jour de repos de la semaine reste payé', () => {
    const l = ligne((d) => d === '2026-12-12' ? 'P' : d === '2026-12-09' ? null : undefined);
    expect([l.jrsTravailles, l.joursVides]).toEqual([26, 0]);
  });

  it('CP payés, absences déduites, jamais deux fois', () => {
    expect(ligne((d) => d >= '2026-12-07' && d <= '2026-12-11' ? 'CP' : undefined).jrsTravailles).toBe(26);
    expect(ligne((d) => d === '2026-12-09' ? 'AM' : d === '2026-12-10' ? null : undefined).jrsTravailles).toBe(24);
  });

  it('jamais venu : 0 jour, férié compris', () => {
    expect(ligne((d) => d === '2026-12-25' ? 'F' : null).jrsTravailles).toBe(0);
  });

  it('jours à venir : jamais vides', () => {
    expect(ligne((d) => d >= '2026-12-10' ? null : undefined, {}, '2026-12-10').jrsTravailles).toBe(26);
  });

  it('pointeuse non reliée : payé, mais signalé', () => {
    const l = ligne(() => null, { pointeuseReliee: false });
    expect([l.jrsTravailles, l.joursVides]).toEqual([26, 0]);
    expect(l.alertes.some((a) => a.includes('pointeuse non reliée'))).toBe(true);
  });
});

describe('v201 — absence autorisée non payée, rien après un départ (AR)', () => {
  const du = '2026-11-24';
  const au = '2026-12-23';
  const mois = moisCivilDePeriode(au);
  const ligne = (codes: Record<string, string>, extra: Partial<PresenceAgentDto> = {}, jx: Record<string, Partial<PresenceJourDto>> = {}) => {
    const c = (d: string) => codes[d] ?? (d === '2026-12-25' ? 'F' : [0, 6].includes(new Date(`${d}T12:00:00`).getDay()) ? null : 'P');
    const faire = (a: string, b: string) => agent(joursDeLaPeriode(a, b).map((d) => jour(d, c(d), jx[d] ?? {})), extra);
    return lignePaie(faire(du, au), [], du, au, undefined, { mois, agentMois: faire(mois.du, mois.au), aujourdhui: '2026-12-28' });
  };
  const ar = (depuis: string, jusqua = '2026-12-28') => Object.fromEntries(joursDeLaPeriode(depuis, jusqua)
    .filter((d) => d !== '2026-12-25' && ![0, 6].includes(new Date(`${d}T12:00:00`).getDay())).map((d) => [d, 'AR']));

  it('ABS déduite comme les autres absences', () => {
    const taj = ligne({ '2026-11-30': 'ABS', '2026-12-01': 'ABS', '2026-12-04': 'ABS N', '2026-12-10': 'ABS N', '2026-12-11': 'ABS N' });
    expect([taj.jrsTravailles, taj.totalAbsences]).toEqual([21, 5]);
    const radi = ligne({ '2026-11-25': 'ABS N', '2026-11-27': 'ABS', '2026-11-28': 'AM', '2026-12-03': 'AM', '2026-12-08': 'AM', '2026-12-22': 'ABS N', '2026-12-23': 'ABS N' });
    expect(radi.jrsTravailles).toBe(19);
  });

  it('ABS partielle avec pointage : journée payée', () => {
    const l = ligne({ '2026-12-04': 'ABS' }, {}, { '2026-12-04': { absencePartielle: true, pointages: ['08:00', '10:00'] } });
    expect([l.jrsTravailles, l.totalAbsences]).toEqual([26, 0]);
  });

  it('parti depuis le 01/12 sans date de sortie : 0 jour', () => {
    const l = ligne({ '2026-11-28': 'ABS N', '2026-11-30': 'ABS N', ...ar('2026-12-01') });
    expect([l.jrsTravailles, l.presentsParDefaut]).toEqual([0, 0]);
    expect(l.sortie).toContain('depuis le 01/12/2026');
  });

  it('parti le 15/12 : 12 jours, rien du 24 au 31 ; départ le 24/12 : 20 jours', () => {
    expect(ligne(ar('2026-12-15')).jrsTravailles).toBe(12);
    expect(ligne(ar('2026-12-24')).jrsTravailles).toBe(20);
  });

  it('même résultat que la date de sortie saisie, jamais déduit deux fois', () => {
    expect(ligne(ar('2026-12-21', '2026-12-21'), { dateSortie: '2026-12-21' }).jrsTravailles).toBe(17);
    expect(ligne(ar('2026-12-21'), { dateSortie: '2026-12-19' }).jrsTravailles).toBe(17);
  });

  it('AR puis de nouveau présent : pas un départ, le jour AR seul est déduit', () => {
    const l = ligne({ '2026-12-08': 'AR' });
    expect([l.jrsTravailles, l.sortie]).toEqual([25, '']);
  });
});

describe('v206 — samedis off (planning) pendant une absence', () => {
  const du = '2026-11-24';
  const au = '2026-12-23';
  const mois = moisCivilDePeriode(au);
  const we = (d: string) => [0, 6].includes(new Date(`${d}T12:00:00`).getDay());
  const absent = (code: string, ...plages: [string, string][]) => Object.fromEntries(plages.flatMap(([a, b]) =>
    joursDeLaPeriode(a, b).filter((d) => !we(d) && d !== '2026-12-25').map((d) => [d, code])));
  const ligne = (codes: Record<string, string | null>, aujourdhui = '2026-12-29') => {
    const c = (d: string) => (d in codes ? codes[d] : d === '2026-12-25' ? 'F' : we(d) || d > aujourdhui ? null : 'P');
    const faire = (a: string, b: string) => agent(joursDeLaPeriode(a, b).map((d) => jour(d, c(d))));
    return lignePaie(faire(du, au), [], du, au, undefined, { mois, agentMois: faire(mois.du, mois.au), aujourdhui });
  };

  const samedis = (...j: string[]) => Object.fromEntries(j.map((x) => [x, 'AM']));

  it('cas réel : arrêt depuis le 27/11, samedis non travaillés → 3 jours, sans motif à saisir', () => {
    const arret = absent('AM', ['2026-11-27', '2026-12-29']);
    const vide = ligne(arret);
    expect([vide.jrsTravailles, vide.deduits.AM, vide.samedisOff]).toEqual([3, 19, 4]);
    // Motif déjà saisi sur une partie des samedis (12, 19 et 26/12) : même résultat, jamais compté deux fois.
    const partiel = ligne({ ...arret, ...samedis('2026-12-12', '2026-12-19', '2026-12-26') });
    expect([partiel.jrsTravailles, partiel.deduits.AM, partiel.samedisOff]).toEqual([3, 21, 2]);
  });

  it('semaine entière, ou vendredi et lundi ; pas une absence isolée, un congé payé ni un mois complet', () => {
    expect(ligne(absent('AM', ['2026-12-07', '2026-12-11'])).jrsTravailles).toBe(20);
    expect(ligne(absent('ABS N', ['2026-12-11', '2026-12-14'])).jrsTravailles).toBe(23);
    expect(ligne(absent('ABS N', ['2026-12-11', '2026-12-11'])).jrsTravailles).toBe(25);
    expect(ligne(absent('CP', ['2026-12-07', '2026-12-14'])).jrsTravailles).toBe(26);
    expect(ligne({}).jrsTravailles).toBe(26);
  });

  it('un samedi sur deux : samedi planifié en AM déduit par son motif, samedi travaillé payé', () => {
    const arret = absent('AM', ['2026-11-30', '2026-12-14']);
    // 05/12 off, 12/12 planifié (AM) : 11 jours de semaine + 2 samedis.
    const l = ligne({ ...arret, '2026-12-12': 'AM' });
    expect([l.jrsTravailles, l.samedisOff]).toEqual([13, 1]);
    expect(ligne({ ...arret, '2026-12-12': 'P' }).jrsTravailles).toBe(14);
  });

  it('absence puis jours vides jusqu’à la fin : samedi compté une seule fois', () => {
    const vides = Object.fromEntries(joursDeLaPeriode('2026-12-14', '2026-12-31').filter((d) => d !== '2026-12-25').map((d) => [d, null]));
    const l = ligne({ ...absent('AM', ['2026-12-07', '2026-12-11']), ...vides }, '2027-01-05');
    // 26 − semaine d'arrêt (6) − jours vides du 14 au 23/12 (9) ; du 24 au 31/12 payé d'office, repris en janvier, et signalé.
    expect([l.samedisOff, l.joursVides, l.jrsTravailles]).toEqual([1, 9, 11]);
    expect(l.alertes).toContain('Plus aucune présence depuis le 14/12 : payé d’office du 24/12 au 31/12, à vérifier');
  });
});

describe('v213 — présence du 1er à la fin du mois, absences du 24 au 23', () => {
  const du = '2026-11-24';
  const au = '2026-12-23';
  const mois = moisCivilDePeriode(au);
  const sem = (d: string) => new Date(`${d}T12:00:00`).getDay();
  const semaine = (code: string | null, a: string, b: string) => Object.fromEntries(joursDeLaPeriode(a, b)
    .filter((d) => ![0, 6].includes(sem(d)) && d !== '2026-12-25').map((d) => [d, code]));
  const ligne = (codes: Record<string, string | null>, extra: Partial<PresenceAgentDto> = {}, manquants: string[] = [], aujourdhui = '2026-12-29') => {
    const c = (d: string) => (d in codes ? codes[d] : d === '2026-12-25' ? 'F' : [0, 6].includes(sem(d)) || d >= aujourdhui ? null : 'P');
    const faire = (a: string, b: string) => agent(joursDeLaPeriode(a, b).map((d) => jour(d, c(d), { motifManquant: manquants.includes(d) })), { role: 'Pilote', ...extra });
    return lignePaie(faire(du, au), [], du, au, undefined, { mois, agentMois: faire(mois.du, mois.au), aujourdhui });
  };
  const col = joursOuvres(mois.du, mois.au);
  const casier = (l: { jours: string[] }, d: string) => l.jours[col.indexOf(d)];

  it('sans absence : 26, samedis off payés ; absence de novembre (24 → 30) et de décembre (1 → 23) déduites, pas celle du 28/12', () => {
    expect(ligne({}).jrsTravailles).toBe(26);
    expect(ligne({ '2026-11-27': 'ABS N' }).jrsTravailles).toBe(25);
    expect(ligne({ '2026-12-23': 'ABS N' }).jrsTravailles).toBe(25);
    const l = ligne({ '2026-12-28': 'ABS N' });
    expect([l.jrsTravailles, casier(l, '2026-12-28')]).toEqual([26, 'ABS N']);
  });

  it('entrée le 17/12 : FOR avant (jamais P, jamais payé), P ensuite → 13', () => {
    const l = ligne({ ...semaine(null, '2026-11-24', '2026-11-30') }, { dateEntree: '2026-12-17' });
    expect([casier(l, '2026-12-01'), casier(l, '2026-12-16'), casier(l, '2026-12-17'), casier(l, '2026-12-31')]).toEqual(['FOR', 'FOR', 'P', 'P']);
    expect(casier(l, '2026-12-05')).toBe(''); // aucune trace ce jour-là : rien n'est inventé
    expect([l.jrsTravailles, l.formation, l.etatFormation, l.totalAbsences]).toEqual([13, 12, 'integre', 0]);
    // Jours du 24 au 30/11 avant l'entrée : FOR aussi, sans déduction.
    const avant = ligne({ '2026-11-26': 'ABS N' }, { dateEntree: '2026-12-17' });
    expect([avant.joursAvant[0], avant.jrsTravailles]).toEqual(['FOR', 13]);
  });

  it('pilote : samedi off payé même au milieu d’un arrêt ; samedi à travailler resté vide : retiré et motif demandé', () => {
    const agentA = { '2026-11-30': 'ABS N', '2026-12-05': 'P', ...semaine('AM', '2026-12-10', '2026-12-16'), '2026-12-19': 'P' };
    expect(ligne(agentA).jrsTravailles).toBe(20);
    expect(ligne({ ...agentA, '2026-12-12': 'ABS' }).jrsTravailles).toBe(19);
    const l = ligne(agentA, {}, ['2026-12-12']);
    expect([l.jrsTravailles, l.alertes]).toEqual([19, ['1 ABS N à confirmer', 'Motif à saisir : 12/12']]);
    // Hors absence : compté en attendant le motif, et signalé.
    const seul = ligne({}, {}, ['2026-12-12']);
    expect([seul.jrsTravailles, seul.alertes]).toEqual([26, ['Motif à saisir : 12/12']]);
  });

  it('autres rôles : samedi au milieu d’un arrêt non payé (cas réel : 3)', () => {
    expect(ligne(semaine('AM', '2026-11-27', '2026-12-29'), { role: 'Superviseur' }).jrsTravailles).toBe(3);
  });

  it('jour vide en semaine : non payé et signalé ; après le 23 : signalé, déduit le mois suivant', () => {
    const l = ligne({ '2026-12-09': null }, {}, ['2026-12-09']);
    expect([l.jrsTravailles, l.alertes]).toEqual([25, ['1 jour(s) vide(s) non payé(s) à vérifier', 'Motif à saisir : 09/12']]);
    const fin = ligne({ '2026-12-28': null }, {}, ['2026-12-28']);
    expect([fin.jrsTravailles, casier(fin, '2026-12-28'), fin.alertes]).toEqual([26, '', ['Motif à saisir : 28/12']]);
  });

  it('chaque jour payé une fois et déduit une fois : absence du 28/12 reprise en janvier', () => {
    const du2 = '2026-12-24';
    const au2 = '2027-01-23';
    const mois2 = moisCivilDePeriode(au2);
    const c = (d: string) => (d === '2026-12-28' ? 'ABS N' : ['2026-12-25', '2027-01-01'].includes(d) ? 'F' : [0, 6].includes(sem(d)) ? null : 'P');
    const faire = (a: string, b: string) => agent(joursDeLaPeriode(a, b).map((d) => jour(d, c(d))), { role: 'Pilote' });
    expect(lignePaie(faire(du2, au2), [], du2, au2, undefined, { mois: mois2, agentMois: faire(mois2.du, mois2.au), aujourdhui: '2027-02-02' }).jrsTravailles).toBe(25);
  });

  it('départ (AR) : rien après ; jamais venu : 0', () => {
    const ar = Object.fromEntries(joursDeLaPeriode('2026-12-15', '2026-12-31').map((d) => [d, 'AR']));
    expect(ligne(ar).jrsTravailles).toBe(12);
    expect(ligne({ ...semaine(null, '2026-11-24', '2026-12-31'), '2026-12-25': 'F' }).jrsTravailles).toBe(0);
    expect(ligne({ ...semaine(null, '2026-11-24', '2026-12-31'), '2026-12-25': 'F' }, { dateEntree: '2024-01-01' }).jrsTravailles).toBe(0);
  });
});

describe('v214 — heures supp. saisies', () => {
  const du = '2026-11-24';
  const au = '2026-12-23';
  const mois = moisCivilDePeriode(au);
  // Cas réel : 25 journées saisies, 46 h, dont 8 jours de congé payé et un samedi pointé (7h30).
  const HEURES: Record<string, number> = {
    '2026-11-24': 2, '2026-11-25': 2, '2026-11-26': 2, '2026-11-27': 2, '2026-11-28': 2, '2026-11-30': 3, '2026-12-01': 2, '2026-12-02': 2,
    '2026-12-03': 2, '2026-12-04': 2, '2026-12-05': 2, '2026-12-07': 2, '2026-12-08': 2, '2026-12-09': 1, '2026-12-10': 1, '2026-12-11': 2,
    '2026-12-12': 2, '2026-12-14': 2, '2026-12-15': 2, '2026-12-16': 2, '2026-12-17': 1, '2026-12-18': 1, '2026-12-19': 2, '2026-12-21': 1, '2026-12-22': 2,
  };
  const CP = ['2026-12-07', '2026-12-08', '2026-12-09', '2026-12-10', '2026-12-11', '2026-12-12', '2026-12-14', '2026-12-15'];
  const faire = (a: string, b: string) => agent(joursDeLaPeriode(a, b).map((d) => jour(d,
    CP.includes(d) ? 'CP' : d === '2026-12-05' || new Date(`${d}T12:00:00`).getDay() === 0 ? null : 'P',
    d === '2026-11-28' ? { hsDimancheFerieMinutes: 450 } : d === '2026-12-23' ? { hsAvant21Minutes: 60 } : {})), { role: 'Pilote' });
  const ligne = (evp: EvpDto[]) => lignePaie(faire(du, au), evp, du, au, undefined, { mois, agentMois: faire(mois.du, mois.au), aujourdhui: '2026-12-29' });
  const saisie = (date: string, id: number, extra: Partial<EvpDto>): EvpDto =>
    ({ id, userId: 7, agent: '', date, type: 'Heures Supp. (à valoriser)', montant: 0, commentaire: 'validé', auteur: null, createdAt: '', ...extra });

  it('46 h saisies (case ou justification) : toutes additionnées, la détection du même jour n’est pas ajoutée', () => {
    for (const extra of [(h: number) => ({ heures: h }), (h: number) => ({ commentaire: `${h}h supp validées` })]) {
      const l = ligne(Object.entries(HEURES).map(([d, h], i) => saisie(d, i, extra(h))));
      expect([l.hsSaisies, l.hsDimancheFerie, l.hsAvant21, l.hsTotal]).toEqual([46, 0, 1, 47]); // + 1 h pointée le 23/12, jour sans saisie
      expect(l.hsDetail).toContain('28/11 7h30 dim./férié au pointage, non ajouté | 28/11 2h saisies');
      expect(l.evp.startsWith('Heures Supp. (à valoriser) = 46 h : 2 h (24/11), 2 h (25/11)')).toBe(true);
      expect(l.alertes).toContain('Heures supp. saisies un jour de congé ou d’absence : 07/12, 08/12, 09/12, 10/12, 11/12, 12/12 (+2)');
      const v = valeursPaie(l);
      const e = entetesPaie(mois.du, mois.au, joursAvantMois(du, mois));
      expect(v).toHaveLength(e.length);
      expect([v[e.indexOf('HS saisies (h)')], v[e.indexOf('Total HS (h)')], v[e.indexOf('Renforts (nb)')], v[e.indexOf('Montant pénalité')]]).toEqual([46, 47, 0, 0]);
    }
  });

  it('nombre d’heures illisible : signalé, jamais deviné ; le pointage du jour reste compté', () => {
    const l = ligne([saisie('2026-11-28', 1, {}), saisie('2026-12-01', 2, { heures: 2 })]);
    expect([l.hsSaisies, l.hsTotal]).toEqual([2, 10.5]);
    expect(l.alertes).toContain('Heures supp. à préciser : 28/11');
  });

  it('renforts, samedis et challenges comptés à part', () => {
    const l = ligne([saisie('2026-12-01', 1, { type: 'Renforts (à valoriser)', heures: 4 }), saisie('2026-12-02', 2, { type: 'Renforts (à valoriser)' }),
      saisie('2026-12-05', 3, { type: 'Samedis (à valoriser)' }), saisie('2026-12-03', 4, { type: 'Challenges (à valoriser)' })]);
    expect([l.renforts, l.renfortsHeures, l.samedisSaisis, l.samedisSaisisHeures, l.challenges, l.hsSaisies]).toEqual([2, 4, 1, 0, 1, 0]);
  });
});

describe('v214 — motifs comptés comme travaillés', () => {
  const du = '2026-11-24';
  const au = '2026-12-23';
  const mois = moisCivilDePeriode(au);
  const sem = (d: string) => new Date(`${d}T12:00:00`).getDay();
  const ligne = (codes: Record<string, string | null>, role = 'Pilote', jx: Record<string, Partial<PresenceJourDto>> = {}) => {
    const c = (d: string) => (d in codes ? codes[d] : d === '2026-12-25' ? 'F' : [0, 6].includes(sem(d)) || d >= '2026-12-30' ? null : 'P');
    const faire = (a: string, b: string) => agent(joursDeLaPeriode(a, b).map((d) => jour(d, c(d), jx[d] ?? {})), { role });
    return lignePaie(faire(du, au), [], du, au, undefined, { mois, agentMois: faire(mois.du, mois.au), aujourdhui: '2026-12-29' });
  };

  it('P, CP, férié et absence partielle comptés ; tout autre motif retiré', () => {
    expect(ligne({ '2026-12-09': 'CP' }).jrsTravailles).toBe(26);
    expect(ligne({ '2026-12-09': 'F' }).jrsTravailles).toBe(26);
    expect(ligne({ '2026-12-09': 'ABS' }, 'Pilote', { '2026-12-09': { absencePartielle: true } }).jrsTravailles).toBe(26);
    for (const code of ['ABS N', 'AM', 'CSS', 'MAT', 'ABS', 'DF', 'REC', 'AT', 'ENF', 'PAT']) {
      expect([code, ligne({ '2026-12-09': code }).jrsTravailles]).toEqual([code, 25]);
    }
  });

  it('cas réel : AM tout le mois → 3, sans rien ajouter pour les P du 24 au 26/11 ; calcul écrit en clair', () => {
    const am = Object.fromEntries(joursDeLaPeriode('2026-11-27', '2026-12-29')
      .filter((d) => sem(d) !== 0 && !['2026-11-28', '2026-12-05', '2026-12-25'].includes(d)).map((d) => [d, 'AM']));
    const l = ligne(am, 'Ingénieur');
    expect([l.jrsTravailles, l.joursPresents, l.absencesAvantMois, l.totalAbsences, l.samedisOff]).toEqual([3, 0, 2, 21, 2]);
    expect(l.calculJours).toContain('Du 01/12 au 31/12 : 26 jour(s) − 19 absence(s) du 01/12 au 23/12 − 2 absence(s) du 24/11 au 30/11 − 2 samedi(s) au milieu d’une absence = 3.');
  });
});

import { describe, expect, it } from 'vitest';
import { casesModifiees, colonnesMois, grouperLignes, lireImport, normaliserCase, trouverAgent, versModele, type PlanningManuelMois } from './planning-manuel.util';

const lignes = [
  { userId: 1, nom: 'CHAHID Latifa' },
  { userId: 2, nom: 'MOUSTAOUI Mohammed Amine' },
];

describe('v131 planning Facturation (modèle Excel)', () => {
  it('écrit les cases comme le modèle', () => {
    expect(normaliserCase('9h30')).toBe('9h30');
    expect(normaliserCase('09:30')).toBe('9h30');
    expect(normaliserCase('10H')).toBe('10h00');
    expect(normaliserCase('off')).toBe('OFF');
    expect(normaliserCase('')).toBe('OFF');
    expect(normaliserCase('Ferié')).toBe('Férié');
    expect(normaliserCase('abc')).toBeNull();
    expect(normaliserCase('23h')).toBeNull();
  });

  it('semaines S-49 à S-53 de décembre 2026, dimanches repérés', () => {
    const c = colonnesMois(2026, 12);
    expect(c).toHaveLength(31);
    expect(c[0]).toMatchObject({ jour: '2026-12-01', semaine: 'S-49', debutSemaine: true });
    expect(c[27]).toMatchObject({ jour: '2026-12-28', semaine: 'S-53' });
    expect(c[5].dimanche).toBe(true);
  });

  it('retrouve les agents quel que soit l’ordre des mots ou les accents', () => {
    expect(trouverAgent('Latifa Chahid', lignes)).toBe(1);
    expect(trouverAgent('MOUSTAOUI Mohammed Amine', lignes)).toBe(2);
    expect(trouverAgent('INCONNU Personne', lignes)).toBeNull();
  });

  it('importe le modèle : dates en en-tête, noms en colonne A, jours hors mois ignorés', () => {
    const aoa: unknown[][] = [
      ['', 'S-49'],
      ['', new Date(2026, 11, 1), new Date(2026, 11, 2), new Date(2026, 11, 3), new Date(2026, 11, 4), new Date(2026, 11, 5), new Date(2027, 0, 1)],
      ['CHAHID Latifa', '9h30', '9h30', 'xx', '9h30', 'OFF', 'Ferié'],
      ['INCONNU Personne', '9h30'],
    ];
    const r = lireImport(aoa, lignes, '2026-12-01', '2026-12-31');
    expect(r.cases.find((c) => c.jour === '2026-12-01')).toEqual({ userId: 1, jour: '2026-12-01', valeur: '9h30' });
    expect(r.cases.find((c) => c.jour === '2026-12-05')).toEqual({ userId: 1, jour: '2026-12-05', valeur: 'OFF' });
    expect(r.cases).toHaveLength(4);
    expect(r.illisibles).toHaveLength(1);
    expect(r.inconnus).toEqual(['INCONNU Personne']);
    expect(r.horsMois).toBe(1);
  });

  it('n’envoie que les cases changées et exporte au format du modèle', () => {
    const mois = {
      equipeId: 1, equipe: 'Facturation', du: '2026-12-01', au: '2026-12-02', peutModifier: true, journee: '',
      lignes: [{ userId: 1, nom: 'CHAHID Latifa', role: null, estMoi: false, jours: [
        { jour: '2026-12-01', valeur: '9h30', absence: null, ferieNom: null, verrouillee: false, autre: null },
        { jour: '2026-12-02', valeur: 'OFF', absence: null, ferieNom: null, verrouillee: false, autre: null },
      ] }],
    } as PlanningManuelMois;
    const saisies = new Map([['1|2026-12-01', '9h30'], ['1|2026-12-02', '10h00']]);
    expect(casesModifiees(mois, saisies)).toEqual([{ userId: 1, jour: '2026-12-02', valeur: '10h00' }]);
    const aoa = versModele(mois);
    expect(aoa[0]).toEqual(['', 'S-49', '']);
    expect(aoa[2]).toEqual(['CHAHID Latifa', '9h30', 'OFF']);
  });
});

describe('v141 grille regroupée comme le modèle Excel', () => {
  const l = (userId: number, nom: string, unite: string | null, role: string | null = 'Pilote') =>
    ({ userId, nom, unite, role, estMoi: false, jours: [] });

  it('Bytel puis l\'autre unité (orange), puis l\'encadrement', () => {
    const g = grouperLignes([
      l(1, 'ZERHOUNI Imad', 'Facturation'),
      l(2, 'CHAHID Latifa', 'Facturation Bytel'),
      l(3, 'FATINI Mohammed', 'Facturation', 'Superviseur'),
      l(4, 'ARABI Amina', 'Facturation Bytel'),
      l(5, 'RAHMANI Miloud', 'Facturation Bytel', 'Référent technique'),
      l(6, 'ELKASSIMI Fatine', 'Facturation'),
    ]);
    expect(g.map((x) => [x.libelle, x.teinte])).toEqual([
      ['Facturation Bytel', 'bytel'], ['Facturation', 'orange'], ['Encadrement', 'encadrement'],
    ]);
    expect(g[0].lignes.map((x) => x.nom)).toEqual(['ARABI Amina', 'CHAHID Latifa']);
    expect(g[1].lignes.map((x) => x.nom)).toEqual(['ELKASSIMI Fatine', 'ZERHOUNI Imad']);
    expect(g[2].lignes.map((x) => x.nom)).toEqual(['FATINI Mohammed', 'RAHMANI Miloud']);
  });

  it('une unité nommée Orange garde l\'orange', () => {
    const g = grouperLignes([l(1, 'A', 'Facturation Orange'), l(2, 'B', 'Facturation Bytel')]);
    expect(g.map((x) => x.teinte)).toEqual(['bytel', 'orange']);
  });
});

describe('v196 — compte rendu de « Envoyer par e-mail »', () => {
  it('liste les semaines envoyées et leurs agents', async () => {
    const { resumeEnvoi } = await import('./planning-manuel.util');
    expect(
      resumeEnvoi([
        { planningId: 1, weekCode: '2026-W52', lundi: '2026-12-21', agents: 8 },
        { planningId: 2, weekCode: '2026-W53', lundi: '2026-12-28', agents: 1 },
      ]),
    ).toBe('S52 (8 agents), S53 (1 agent)');
  });
});

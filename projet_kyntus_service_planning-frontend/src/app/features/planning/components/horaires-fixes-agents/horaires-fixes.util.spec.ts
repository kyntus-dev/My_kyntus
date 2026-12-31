import {
  AUTRE_HORAIRE,
  creneauxDuJour,
  heuresDuChoix,
  nouvelleLigne,
  problemeSaisie,
  versEnvoi,
  versLigne,
} from './horaires-fixes.util';

const semaine = [
  { label: 'Shift 1', debut: '08:00', fin: '17:00', samedi: false },
  { label: 'Shift 4', debut: '11:00', fin: '20:00', samedi: false },
];
const nom = (id: number) => `Agent ${id}`;

describe('v219 — horaires fixes par agent', () => {
  it('reconnaît un shift de la cellule, sinon « Autre horaire »', () => {
    expect(versLigne({ userId: 3, heureDebut: '11:00', heureFin: '20:00' }, semaine).semaine).toBe('11:00|20:00');
    const l = versLigne({ userId: 3, heureDebut: '07:00', heureFin: '16:00', samediDebut: '08:00', samediFin: '17:00' }, semaine);
    expect(l.semaine).toBe(AUTRE_HORAIRE);
    expect(l.samedi).toBe('08:00|17:00');
  });

  it('samedi : horaires du samedi, sinon ceux de la semaine', () => {
    expect(creneauxDuJour(semaine, true)).toHaveLength(2);
    expect(creneauxDuJour([...semaine, { label: 'S', debut: '09:00', fin: '13:00', samedi: true }], true)).toHaveLength(1);
  });

  it('aller-retour sans perte, samedi vide = rotation habituelle', () => {
    const l = versLigne({ userId: 3, heureDebut: '08:00', heureFin: '17:00' }, semaine);
    expect(versEnvoi([l])).toEqual([{ userId: 3, heureDebut: '08:00', heureFin: '17:00', samediDebut: null, samediFin: null }]);
    expect(versEnvoi([{ ...l, samediDebut: '09:00', samediFin: '13:00' }])[0].samediDebut).toBeNull();
  });

  it('nouvelle ligne : mêmes heures que la précédente, agent à choisir', () => {
    const l = versLigne({ userId: 3, heureDebut: '11:00', heureFin: '20:00' }, semaine);
    expect(nouvelleLigne(l, semaine)).toEqual({ ...l, userId: 0 });
    expect(nouvelleLigne(undefined, semaine).debut).toBe('08:00');
    expect(nouvelleLigne(undefined, []).semaine).toBe(AUTRE_HORAIRE);
  });

  it('choix dans la liste', () => {
    expect(heuresDuChoix('11:00|20:00', '', '')).toEqual({ debut: '11:00', fin: '20:00' });
    expect(heuresDuChoix(AUTRE_HORAIRE, '08:00', '17:00')).toEqual({ debut: '08:00', fin: '17:00' });
    expect(heuresDuChoix('', '08:00', '17:00')).toEqual({ debut: '', fin: '' });
  });

  it('contrôle la saisie', () => {
    const l = versLigne({ userId: 3, heureDebut: '08:00', heureFin: '17:00' }, semaine);
    expect(problemeSaisie([l], nom)).toBeNull();
    expect(problemeSaisie([], nom)).toBeNull();
    expect(problemeSaisie([{ ...l, userId: 0 }], nom)).toContain('Choisissez un agent');
    expect(problemeSaisie([l, l], nom)).toBe('Agent 3 est choisi deux fois.');
    expect(problemeSaisie([{ ...l, fin: '07:00' }], nom)).toContain('après');
    expect(problemeSaisie([{ ...l, samedi: AUTRE_HORAIRE }], nom)).toContain('samedi');
  });
});

import { creneauParDefaut, lireRepartition, suiviRepartition, type CreneauRenfort } from './renfort-creneaux.util';

const CRENEAUX: CreneauRenfort[] = [
  { id: 1, label: 'Ouverture', start: '08:00', workHours: 4 },
  { id: 2, label: 'Matin', start: '09:00', workHours: 4 },
  { id: 3, label: 'Milieu', start: '10:00', workHours: 4 },
  { id: 4, label: 'Fin', start: '11:00', workHours: 4 },
];

describe('renfort-creneaux (v125)', () => {
  it('lit la répartition du motif', () => {
    expect(lireRepartition('Demande de renfort de 7 agents. Répartition : 8h : 2 9h : 2 10h : 2 11h : 1')).toEqual([
      { heure: 8, nombre: 2 },
      { heure: 9, nombre: 2 },
      { heure: 10, nombre: 2 },
      { heure: 11, nombre: 1 },
    ]);
    expect(lireRepartition('Besoin urgent')).toEqual([]);
    expect(lireRepartition(null)).toEqual([]);
  });

  it('donne à chaque agent coché le créneau qui manque le plus', () => {
    const besoins = lireRepartition('8h : 2 9h : 2 10h : 2 11h : 1');
    const choisis: number[] = [];
    for (let i = 0; i < 7; i++) choisis.push(creneauParDefaut(CRENEAUX, besoins, choisis)!);
    expect(choisis.filter((x) => x === 1).length).toBe(2);
    expect(choisis.filter((x) => x === 2).length).toBe(2);
    expect(choisis.filter((x) => x === 3).length).toBe(2);
    expect(choisis.filter((x) => x === 4).length).toBe(1);
  });

  it('sans répartition : le créneau le moins utilisé, puis le plus tôt', () => {
    expect(creneauParDefaut(CRENEAUX, [], [])).toBe(1);
    expect(creneauParDefaut(CRENEAUX, [], [1])).toBe(2);
    expect(creneauParDefaut([], [], [])).toBeNull();
  });

  it('suit la répartition demandée', () => {
    const besoins = lireRepartition('8h : 2 9h : 2');
    expect(suiviRepartition(CRENEAUX, besoins, [1, 3])).toEqual([
      { heure: 8, pris: 1, demande: 2 },
      { heure: 9, pris: 0, demande: 2 },
      { heure: 10, pris: 1, demande: null },
    ]);
  });
});

import { describe, expect, it } from 'vitest';
import { cleNom, dateEntete, filtrerPeriode, lireFeuilles, nombreCases, texteCellule } from './planning-import.util';
import { messageEnvoiTardif } from '../../pointage/lib/pointage.util';

const SEMAINE = '2026-11-09';

describe('v167 — lecture du planning Excel de l’équipe', () => {
  it('texte des cellules : heures Excel, texte riche, formules', () => {
    expect(texteCellule(10 / 24)).toBe('10:00');
    expect(texteCellule(new Date(Date.UTC(1899, 11, 30, 15, 0)))).toBe('15:00');
    expect(texteCellule({ richText: [{ text: '10' }, { text: 'h00' }] })).toBe('10h00');
    expect(texteCellule({ formula: 'A1', result: 'F' })).toBe('F');
    expect(texteCellule(null)).toBe('');
  });

  it('dates d’en-tête : vraie date, série Excel, 09/11, 9-Nov, lun. 9 nov.', () => {
    expect(dateEntete(new Date(Date.UTC(2026, 10, 9)), SEMAINE)).toBe('2026-11-09');
    expect(dateEntete(46335, SEMAINE)).toBe('2026-11-09');
    expect(dateEntete('09/11', SEMAINE)).toBe('2026-11-09');
    expect(dateEntete('09/11/2026', SEMAINE)).toBe('2026-11-09');
    expect(dateEntete('9-Nov', SEMAINE)).toBe('2026-11-09');
    expect(dateEntete('lun. 9 nov.', SEMAINE)).toBe('2026-11-09');
    expect(dateEntete('2-Jan', '2026-12-28')).toBe('2027-01-02');
    expect(dateEntete('10h00', SEMAINE)).toBeNull();
    expect(dateEntete('08.00', SEMAINE)).toBeNull();
    expect(dateEntete('BENSAAD Amal', SEMAINE)).toBeNull();
  });

  it('noms : ordre libre, sans accents', () => {
    expect(cleNom('BENSAAD Amal')).toBe(cleNom('Amal  Bensaad'));
    expect(cleNom('Hélène DURAND')).toBe(cleNom('durand helene'));
  });

  it('modèle d’équipe : arrivée puis pause, férié fusionné, nom fusionné sur deux lignes', () => {
    const feuille = [
      ['PLANNING S46 Support technicien'],
      ['Nom', '9-Nov', '10-Nov', '11-Nov', '12-Nov', '13-Nov', '14-Nov'],
      ['BENSAAD Amal', '10h00', '08h00', 'F', '08h00', '11h00', '08h00'],
      [null, '15:00', '12:00', null, '12:00', '16:00', '11:00'],
      ['DURAND Paul', 10 / 24, 'OFF', 'F', 'CP', 9 / 24, ''],
      [null, 14 / 24, null, null, null, 13 / 24, null],
    ];
    const r = lireFeuilles([feuille], SEMAINE);
    expect(r.semaines).toEqual(['2026-11-09']);
    expect(r.lignes.map((l) => l.nom)).toEqual(['BENSAAD Amal', 'DURAND Paul']);
    expect(r.lignes[0].jours).toEqual([
      { jour: '2026-11-09', valeur: '10h00', pause: '15:00' },
      { jour: '2026-11-10', valeur: '08h00', pause: '12:00' },
      { jour: '2026-11-11', valeur: 'F', pause: null },
      { jour: '2026-11-12', valeur: '08h00', pause: '12:00' },
      { jour: '2026-11-13', valeur: '11h00', pause: '16:00' },
      { jour: '2026-11-14', valeur: '08h00', pause: '11:00' },
    ]);
    expect(r.lignes[1].jours.map((j) => [j.jour, j.valeur, j.pause])).toEqual([
      ['2026-11-09', '10:00', '14:00'], ['2026-11-10', 'OFF', null], ['2026-11-11', 'F', null],
      ['2026-11-12', 'CP', null], ['2026-11-13', '09:00', '13:00'],
    ]);
    expect(r.avertissements).toEqual([]);
  });

  it('plusieurs semaines dans la même feuille : une ligne par personne', () => {
    const feuille = [
      ['Nom', '02/11', '03/11', '04/11'],
      ['BENSAAD Amal', '10h00', '09h00', '08h00'],
      [null, '15:00', '14:00', '11:00'],
      [],
      ['Nom', '09/11', '10/11', '12/11'],
      ['Amal BENSAAD', '10h00', '08h00', '08h00'],
      [null, '15:00', '12:00', '12:00'],
    ];
    const r = lireFeuilles([feuille], SEMAINE);
    expect(r.lignes).toHaveLength(1);
    expect(r.lignes[0].jours).toHaveLength(6);
    expect(r.semaines).toEqual(['2026-11-02', '2026-11-09']);
    expect(nombreCases(filtrerPeriode(r.lignes, '2026-11-09', '2026-11-30'))).toBe(3);
  });

  it('sans ligne de dates : lundi → samedi de la semaine choisie, avec un avertissement', () => {
    const r = lireFeuilles([[['BENSAAD Amal', '10h00', '08h00', 'F', '08h00', '11h00', '08h00'], [null, '15:00', '12:00', null, '12:00', '16:00', '11:00']]], SEMAINE);
    expect(r.lignes[0].jours.map((j) => j.jour)).toEqual(['2026-11-09', '2026-11-10', '2026-11-11', '2026-11-12', '2026-11-13', '2026-11-14']);
    expect(r.avertissements).toHaveLength(1);
  });

  it('message du retard non compté (Mon suivi)', () => {
    expect(messageEnvoiTardif('2026-11-25T13:56:01')).toBe('planning envoyé le 25/11 à 13h56');
    expect(messageEnvoiTardif(null)).toBe('planning jamais envoyé');
  });
});

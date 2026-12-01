import { estEncadrement, estPilote, estReferentTechnique, estRp, estSuperviseur } from './presence.util';

/**
 * v97 — L'export de paie ne porte que sur les pilotes ; RP, superviseurs et référents techniques
 * sont consultables par le filtre de rôle. Ces tests gardent la reconnaissance des rôles, y compris
 * leurs anciens noms et les variantes d'accents ou de séparateurs qui existent en base.
 */
describe('v97 — rôles de l’export de paie', () => {
  it('reconnaît un pilote, ancien nom compris', () => {
    for (const r of ['Pilote', 'pilote', 'Employee', 'employee']) expect(estPilote(r)).toBe(true);
    for (const r of ['RP', 'Superviseur', 'Référent technique', 'Coach', '', null]) expect(estPilote(r)).toBe(false);
  });

  it('reconnaît un RP, « chef de projet » compris', () => {
    for (const r of ['RP', 'rp', 'Chef de projet', 'chef_de_projet', 'CHEFDEPROJET']) expect(estRp(r)).toBe(true);
    for (const r of ['Pilote', 'Superviseur', 'Référent technique', '', null]) expect(estRp(r)).toBe(false);
  });

  it('distingue superviseur et référent technique', () => {
    expect(estSuperviseur('Superviseur')).toBe(true);
    expect(estSuperviseur('RP')).toBe(false);
    for (const r of ['Référent technique', 'Referent technique', 'referent_technique', 'Coach']) {
      expect(estReferentTechnique(r)).toBe(true);
      expect(estRp(r)).toBe(false);
    }
  });

  it('les quatre rôles filtrés ne se recouvrent jamais', () => {
    const roles = ['Pilote', 'RP', 'Superviseur', 'Référent technique'];
    for (const r of roles) {
      const t = [estPilote(r), estRp(r), estSuperviseur(r), estReferentTechnique(r)].filter(Boolean);
      expect(t.length).toBe(1);
    }
  });

  it('l’encadrement reste superviseur ou référent, le RP n’en fait pas partie', () => {
    expect(estEncadrement('Superviseur')).toBe(true);
    expect(estEncadrement('Référent technique')).toBe(true);
    expect(estEncadrement('RP')).toBe(false);
    expect(estEncadrement('Pilote')).toBe(false);
  });
});

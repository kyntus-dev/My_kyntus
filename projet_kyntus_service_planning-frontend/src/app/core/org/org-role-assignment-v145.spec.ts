import { exigeSuperviseurDesigne } from './org-role-assignment';

describe('v145 — superviseur désigné (qualiticien / formateur)', () => {
  it('concerne qualiticien, formateur et équipe formation', () => {
    expect(exigeSuperviseurDesigne('Qualiticien')).toBe(true);
    expect(exigeSuperviseurDesigne('Formateur')).toBe(true);
    expect(exigeSuperviseurDesigne('EquipeFormation')).toBe(true);
  });
  it('ne concerne pas les autres rôles', () => {
    for (const r of ['Pilote', 'Superviseur', 'RH', 'Admin', 'Chef de projet', '']) {
      expect(exigeSuperviseurDesigne(r)).toBe(false);
    }
  });
});

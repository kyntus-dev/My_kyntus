import { describe, expect, it } from 'vitest';
import type { User } from '../../features/users/users-module';
import { buildEmployeeDetailSections, resolveResponsablesNames } from './user-hr-display.util';

const asmae = { id: 'A1', firstName: 'Asmae', lastName: 'RAMDANI' };
const salah = { id: 'S2', firstName: 'Salah Eddine', lastName: 'ZEMMOURI' };

describe('v128 responsables affichés partout (principal + ajoutés)', () => {
  it('principal puis ajoutés, sans doublon', () => {
    expect(resolveResponsablesNames([asmae, salah], 'A1', ['S2', 'a1'])).toBe('Asmae RAMDANI, Salah Eddine ZEMMOURI');
    expect(resolveResponsablesNames([asmae], 'A1', [])).toBe('Asmae RAMDANI');
    expect(resolveResponsablesNames([], null, null)).toBe('—');
  });

  it('fiche employé : libellé au pluriel et les deux chefs de projet', () => {
    const user = {
      id: 1, isActive: true, chefDeProjetId: 'A1', superviseurId: null, referentTechniqueId: null,
      responsablesSupplementaires: { chefsDeProjet: ['S2'], superviseurs: [], referentsTechniques: [] },
    } as unknown as User;
    const rows = buildEmployeeDetailSections(user, { mentorEmployees: [asmae, salah] }).find((s) => s.id === 'mentors')!.rows;
    expect(rows[0]).toEqual({ label: 'Chefs de projet', value: 'Asmae RAMDANI, Salah Eddine ZEMMOURI' });
    expect(rows[1]).toEqual({ label: 'Superviseur', value: '—' });
  });
});

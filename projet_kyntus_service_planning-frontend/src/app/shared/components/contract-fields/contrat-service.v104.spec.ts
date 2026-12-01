import { describe, expect, it } from 'vitest';
import {
  CONTRACT_TYPE_LABELS,
  DEFAULT_PROBATION_DAYS,
  createEmptyContractFields,
  defaultContractStatus,
  finContratObligatoire,
  libelleTypeContrat,
  sansPeriodeEssai,
} from './contract-fields.model';

/** v104 — Contrat de service (auto-entrepreneur). */
describe('v104 — contrat de service', () => {
  it('libellés', () => {
    expect(libelleTypeContrat('ContratService')).toBe('Contrat de service (auto-entrepreneur)');
    expect(libelleTypeContrat('CDI')).toBe('CDI');
    expect(libelleTypeContrat('Interim')).toBe('Interim');
    expect(libelleTypeContrat(null)).toBe('');
    expect(Object.keys(CONTRACT_TYPE_LABELS)).toEqual(['CDI', 'CDD', 'Stage', 'ANAPEC', 'ContratService']);
  });

  it('pas de date de fin obligatoire ni de période d’essai', () => {
    expect(finContratObligatoire('ContratService')).toBe(false);
    expect(finContratObligatoire('CDI')).toBe(false);
    expect(finContratObligatoire('CDD')).toBe(true);
    expect(finContratObligatoire('Stage')).toBe(true);
    expect(finContratObligatoire('ANAPEC')).toBe(true);
    expect(sansPeriodeEssai('ContratService')).toBe(true);
    expect(sansPeriodeEssai('CDI')).toBe(false);
    expect(DEFAULT_PROBATION_DAYS['ContratService']).toBe(0);
    expect(defaultContractStatus(null, 'ContratService')).toBe(1); // Actif d'emblée
    expect(createEmptyContractFields('ContratService').status).toBe(1);
  });
});

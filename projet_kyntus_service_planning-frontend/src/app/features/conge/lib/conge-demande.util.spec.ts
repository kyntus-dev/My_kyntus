import { describe, expect, it } from 'vitest';
import { TypeConge, TypeCongeExceptionnel } from '../../../core/models/conge.models';
import { finDeLaDemande } from './conge-demande.util';

describe('finDeLaDemande — date de fin toujours envoyée', () => {
  it('congé exceptionnel : début + durée légale − 1', () => {
    expect(finDeLaDemande(TypeConge.Exceptionnel, TypeCongeExceptionnel.Mariage, '2027-01-04', '')).toBe('2027-01-07');
    expect(finDeLaDemande(TypeConge.Exceptionnel, TypeCongeExceptionnel.DecesParent, '2026-12-31', '')).toBe('2027-01-01');
    expect(finDeLaDemande(TypeConge.Exceptionnel, TypeCongeExceptionnel.Maternite, '2027-01-01', '')).toBe('2027-04-08');
  });

  it('événement pas encore choisi ou congé annuel : fin saisie, sinon le début', () => {
    expect(finDeLaDemande(TypeConge.Exceptionnel, null, '2027-01-04', '')).toBe('2027-01-04');
    expect(finDeLaDemande(TypeConge.Annuel, null, '2027-01-04', '2027-01-08')).toBe('2027-01-08');
    expect(finDeLaDemande(TypeConge.Annuel, null, '2027-01-04', '')).toBe('2027-01-04');
  });
});

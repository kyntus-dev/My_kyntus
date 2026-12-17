import { StatutDemande } from '../../../core/models/conge.models';
import { estAValider, etapeValidation, profilValidation, statutsAValider } from './conge-validation.util';

describe('v166 — validation des congés : qui agit sur quoi', () => {
  it('reconnaît le profil depuis le rôle', () => {
    expect(profilValidation('Admin')).toBe('admin');
    expect(profilValidation(' rh ')).toBe('rh');
    expect(profilValidation('Superviseur')).toBe('responsable');
    expect(profilValidation('Chef de projet')).toBe('responsable');
    expect(profilValidation('RP')).toBe('responsable');
    expect(profilValidation(null)).toBe('responsable');
  });

  it('Admin valide toutes les demandes à décider, à chaque étape', () => {
    expect(statutsAValider('admin')).toEqual([StatutDemande.EnAttente, StatutDemande.EnAttenteRh]);
    expect(estAValider('admin', StatutDemande.EnAttente)).toBe(true);
    expect(estAValider('admin', StatutDemande.EnAttenteRh)).toBe(true);
    expect(estAValider('admin', StatutDemande.Validee)).toBe(false);
    expect(estAValider('admin', StatutDemande.Refusee)).toBe(false);
  });

  it('RH : les demandes en attente RH ; responsable : les demandes en attente', () => {
    expect(estAValider('rh', StatutDemande.EnAttenteRh)).toBe(true);
    expect(estAValider('rh', StatutDemande.EnAttente)).toBe(false);
    expect(estAValider('responsable', StatutDemande.EnAttente)).toBe(true);
    expect(estAValider('responsable', StatutDemande.EnAttenteRh)).toBe(false);
  });

  it('« Valider » vise l’étape de la demande', () => {
    expect(etapeValidation(StatutDemande.EnAttenteRh)).toBe('rh');
    expect(etapeValidation(StatutDemande.EnAttente)).toBe('superviseur');
  });
});

import { PlanningExceptionalRequestsComponent } from './planning-exceptional-requests.component';

/** v218 — RH valide ou refuse aussi une demande « en attente superviseur » : une seule validation suffit. */
describe('Demandes exceptionnelles : boutons RH', () => {
  const ecran = (droits: { canRhAct: boolean; canSupervisorAct: boolean }) =>
    Object.assign(Object.create(PlanningExceptionalRequestsComponent.prototype), {
      ...droits,
      valideSansRh: false,
      droits: { autorise: () => true },
    }) as PlanningExceptionalRequestsComponent;

  it('RH : les deux attentes, jamais une demande déjà tranchée', () => {
    const rh = ecran({ canRhAct: true, canSupervisorAct: false });
    for (const status of ['PendingSupervisor', 'PendingRh']) {
      expect(rh.canRhApprove({ status })).toBe(true);
      expect(rh.canRhReject({ status })).toBe(true);
    }
    expect(rh.canRhApprove({ status: 'Approved' })).toBe(false);
  });

  it('Admin : un seul jeu de boutons par ligne', () => {
    const admin = ecran({ canRhAct: true, canSupervisorAct: true });
    expect(admin.canSupervisorApprove({ status: 'PendingSupervisor' })).toBe(true);
    expect(admin.canRhApprove({ status: 'PendingSupervisor' })).toBe(false);
    expect(admin.canRhApprove({ status: 'PendingRh' })).toBe(true);
  });

  it('Superviseur : pas de bouton RH', () => {
    const sup = ecran({ canRhAct: false, canSupervisorAct: true });
    expect(sup.canRhApprove({ status: 'PendingSupervisor' })).toBe(false);
  });
});

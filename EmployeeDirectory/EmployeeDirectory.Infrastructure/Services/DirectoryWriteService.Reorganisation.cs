using EmployeeDirectory.Application.Dtos;
using EmployeeDirectory.Domain.Entities;
using Kyntus.Messaging.Contracts;
using Microsoft.EntityFrameworkCore;

namespace EmployeeDirectory.Infrastructure.Services;

/// <summary>
/// v128 — Mise à jour d'une fiche depuis la liste des collaborateurs. Même chemin que l'enregistrement de la fiche
/// (rattachement, rôle, responsables, événement vers Planning / Congés / Primes / Auth) mais seules les informations
/// fournies changent : pas d'appel HTEL, profil RH, e-mail, nom ni statut touchés.
/// </summary>
public sealed partial class DirectoryWriteService
{
    public async Task<bool> AppliquerFicheReorganisationAsync(Guid id, FicheReorganisation fiche, Guid? changedBy, CancellationToken ct = default)
    {
        var employee = await db.Employees.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (employee is null) return false;

        if (!string.IsNullOrWhiteSpace(fiche.ServiceId))
        {
            var (poleId, celluleId, serviceId) = await ResolveOrgIdsAsync(fiche.ServiceId, ct);
            var deptId = fiche.ContratId;
            if (deptId is null && poleId is not null && !string.Equals(poleId, employee.PoleId, StringComparison.OrdinalIgnoreCase))
                deptId = await ContratDuPoleAsync(poleId, ct);
            employee.BusinessDepartmentId = deptId ?? employee.BusinessDepartmentId;
            employee.ServiceId = serviceId ?? employee.ServiceId;
            employee.CelluleId = celluleId ?? employee.CelluleId;
            employee.PoleId = poleId ?? employee.PoleId;
        }

        if (!string.IsNullOrWhiteSpace(fiche.Role))
            employee.Role = KyntusRoleNames.NormalizePlanningRole(fiche.Role);

        DirectoryHrProfileHelper.ApplyManagers(employee, fiche.ChefDeProjetId, fiche.SuperviseurId, fiche.ReferentTechniqueId);

        var actuels = ResponsablesSupplementaires.Lire(employee.ResponsablesSupplementaires);
        employee.ResponsablesSupplementaires = ResponsablesSupplementaires.Depuis(
            fiche.ChefsDeProjetAjoutes ?? actuels.ChefsDeProjet,
            fiche.SuperviseursAjoutes ?? actuels.Superviseurs,
            fiche.ReferentsAjoutes ?? actuels.ReferentsTechniques,
            employee.ChefDeProjetId, employee.SuperviseurId, employee.ReferentTechniqueId).EnJson();

        if (employee.ParentId is null)
            employee.ParentId = await hierarchy.ResolveDefaultParentIdAsync(employee, ct);
        employee.UpdatedAt = DateTime.UtcNow;

        await EnqueueEmployeeChangedAsync(employee, isDeleted: false, emitLegacyCreate: false, ct);
        await PersistAndInvalidateAsync(ct, employee.Id);
        return true;
    }
}

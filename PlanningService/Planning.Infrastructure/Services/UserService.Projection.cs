using System.Security.Claims;
using Kyntus.Iam;
using Kyntus.Identity.Jwt;
using Kyntus.Messaging.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Planning.Infrastructure.Messaging.Publishers;
using Planning.Infrastructure.Persistence;
using Planning.Infrastructure.Security;
using Planning.Application.DTOs;
using Planning.Application.Abstractions;
using Planning.Application.Users;
using Planning.Domain.Entities;

using Planning.Application.Abstractions.EmployeeImport;

namespace Planning.Infrastructure.Services;

// Lot 4 (v165) : partie « Projection » de UserService, déplacée telle quelle depuis UserService.cs.
public partial class UserService
{
    private async Task PublishEmployeCreatedForUserAsync(
        User user,
        int? subServiceId,
        bool skipRemoteSupervisorLookup = false)
    {
        var ctx = await BuildEmployePublishContextAsync(user, subServiceId, skipRemoteSupervisorLookup);
        await _employePublisher.PublishEmployeCreatedAsync(
            employeId: user.Guid,
            nom: user.LastName,
            prenom: user.FirstName,
            email: user.Email,
            managerId: ctx.SupervisorId,
            serviceId: ctx.ServiceId,
            serviceNom: ctx.ServiceNom,
            dateEmbauche: DateTime.SpecifyKind(user.HireDate, DateTimeKind.Utc),
            estMineur: false,
            role: user.Role?.Name ?? KyntusRoleNames.Employee,
            subServiceId: ctx.SubServiceId,
            primeServiceId: ctx.PrimeServiceId,
            supervisorId: ctx.SupervisorId);
    }

    private async Task PublishEmployeUpdatedForUserAsync(User user, int? subServiceId)
    {
        var ctx = await BuildEmployePublishContextAsync(user, subServiceId, skipRemoteSupervisorLookup: false);
        await _employePublisher.PublishEmployeUpdatedAsync(
            employeId: user.Guid,
            nom: user.LastName,
            prenom: user.FirstName,
            email: user.Email,
            managerId: ctx.SupervisorId,
            serviceId: ctx.ServiceId,
            serviceNom: ctx.ServiceNom,
            role: user.Role?.Name ?? KyntusRoleNames.Employee,
            subServiceId: ctx.SubServiceId,
            primeServiceId: ctx.PrimeServiceId,
            supervisorId: ctx.SupervisorId);
    }

    private async Task<EmployePublishContext> BuildEmployePublishContextAsync(
        User user,
        int? subServiceId,
        bool skipRemoteSupervisorLookup)
    {
        if (!subServiceId.HasValue)
        {
            if (skipRemoteSupervisorLookup)
                return new EmployePublishContext(Guid.Empty, Guid.Empty, string.Empty, null, null);

            var parentOnly = await _directoryHierarchy.ResolveSupervisorIdAsync(user.Guid);
            return new EmployePublishContext(parentOnly, Guid.Empty, string.Empty, null, null);
        }

        var subService = await _context.SubServices
            .AsNoTracking()
            .FirstOrDefaultAsync(ss => ss.Id == subServiceId.Value);

        if (subService == null)
            return new EmployePublishContext(Guid.Empty, Guid.Empty, string.Empty, subServiceId, null);

        Guid supervisorId = Guid.Empty;
        if (!skipRemoteSupervisorLookup)
        {
            supervisorId = await _directoryHierarchy.ResolveSupervisorIdAsync(user.Guid);
            if (supervisorId == Guid.Empty)
            {
                var legacySupervisor = await _context.UserSubServices
                    .AsNoTracking()
                    .Include(us => us.User)
                        .ThenInclude(u => u.Role)
                    .Where(us => us.SubServiceId == subServiceId.Value
                              && us.User.Role != null
                              && (us.User.Role.Name == KyntusRoleNames.Superviseur
                                  || us.User.Role.Name == KyntusRoleNames.Manager))
                    .Select(us => us.User)
                    .FirstOrDefaultAsync();
                supervisorId = legacySupervisor?.Guid ?? Guid.Empty;
            }
        }

        return new EmployePublishContext(
            SupervisorId: supervisorId,
            ServiceId: KyntusGuidEncoding.FromIntId(subService.Id),
            ServiceNom: subService.Name,
            SubServiceId: subService.Id,
            PrimeServiceId: subService.PrimeServiceId);
    }

    private sealed record EmployePublishContext(
        Guid SupervisorId,
        Guid ServiceId,
        string ServiceNom,
        int? SubServiceId,
        string? PrimeServiceId);

    private sealed record OrgNameContext(
        Dictionary<string, string> PoleIdToDeptName,
        Dictionary<string, string> DeptIdToName,
        Dictionary<Guid, string> EmployeeOperationalDeptId);

    private async Task<OrgNameContext> LoadOrgNameContextAsync()
    {
        if (_orgNameCache is { } enCache && DateTime.UtcNow - enCache.Le < OrgNameCacheDuree)
            return enCache.Contexte;
        var contexte = await LoadOrgNameContextSansCacheAsync();
        if (!ReferenceEquals(contexte, EmptyOrgNameContext))
            _orgNameCache = (DateTime.UtcNow, contexte);
        return contexte;
    }

    private async Task<OrgNameContext> LoadOrgNameContextSansCacheAsync()
    {
        try
        {
            var depts = await _directoryOrg.GetOperationalDepartmentsAsync();
            var poleToDept = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var deptIdToName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var dept in depts)
            {
                if (!string.IsNullOrWhiteSpace(dept.Id))
                    deptIdToName[dept.Id.Trim()] = dept.Name?.Trim() ?? dept.Code?.Trim() ?? dept.Id;
                foreach (var poleId in dept.PoleIds ?? [])
                {
                    if (string.IsNullOrWhiteSpace(poleId)) continue;
                    poleToDept[poleId.Trim()] = dept.Name?.Trim() ?? dept.Code?.Trim() ?? dept.Id;
                }
            }

            var employeeDeptIds = await _directoryOrg.GetEmployeeOperationalBusinessDepartmentIdsAsync();
            return new OrgNameContext(poleToDept, deptIdToName, employeeDeptIds.ToDictionary(k => k.Key, v => v.Value));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Impossible de charger le contexte org Directory — noms vides.");
            return EmptyOrgNameContext;
        }
    }

    private static UserDto ToDto(
        User u,
        Dictionary<string, string?>? customFields,
        OrgNameContext orgCtx,
        UserHrProfile? hr = null)
    {
        var (pole, cellule, service) = ResolveOrgNames(u);
        return new UserDto
        {
            Id = u.Id,
            Guid = u.Guid,
            AuthUserId = u.AuthUserId,
            RoleId = u.RoleId,
            RoleName = u.Role?.Name ?? string.Empty,
            SubServiceId = u.SubServiceId,
            SubServiceName = u.SubService?.Name,
            OrgPoleName = pole,
            OrgCelluleName = cellule,
            OrgServiceName = service,
            OrgOperationalDepartmentName = ResolveOperationalDepartmentName(u, orgCtx),
            ManagedSubServices = u.ManagedSubServices?
                .Where(us => us.SubService != null)
                .Select(us => new SubServiceSimpleDto
                {
                    Id = us.SubService.Id,
                    Name = us.SubService.Name,
                    ServiceName = us.SubService.Service?.Name ?? string.Empty
                }).ToList() ?? new(),
            ManagedServices = u.ManagedServices?
                .Where(us => us.Service != null)
                .Select(us => new ServiceSimpleDto
                {
                    Id = us.Service.Id,
                    Name = us.Service.Name,
                    FloorName = us.Service.Floor?.Name ?? string.Empty
                }).ToList() ?? new(),
            FirstName = u.FirstName,
            LastName = u.LastName,
            Email = u.Email,
            HireDate = u.HireDate,
            IsActive = u.IsActive,
            CreatedAt = u.CreatedAt,
            Level = u.Level,
            SaturdayWorkMode = u.SaturdayWorkMode,
            IsSpecialCase = u.IsSpecialCase,
            SpecialCaseDescription = u.SpecialCaseDescription,
            IsPlateauTraining = u.IsPlateauTraining,
            NiveauExpertiseMetier = hr?.NiveauExpertiseMetier,
            ChefDeProjetId = hr?.ChefDeProjetId,
            SuperviseurId = hr?.SuperviseurId,
            ReferentTechniqueId = hr?.ReferentTechniqueId,
            ResponsablesSupplementaires = MapSupplementaires(hr?.ResponsablesSupplementaires),
            IdTechnicien = u.IdTechnicien,
            HtelCode = u.HtelCode,
            HrProfile = hr is null ? null : MapHrProfileDto(hr),
            CustomFields = customFields ?? new Dictionary<string, string?>(),
            LifecycleStatus = BuildLifecycleStatus(u, hr),
        };
    }

    private static EmployeeLifecycleStatusDto BuildLifecycleStatus(User u, UserHrProfile? hr)
    {
        var enFormation = hr?.EnFormation == true;
        var authOk = u.AuthUserId is > 0;
        var active = u.IsActive;

        string phase;
        string label;
        if (!active)
        {
            phase = "inactive";
            label = "Inactif";
        }
        else if (!authOk)
        {
            phase = "awaiting_auth";
            label = "Compte Auth manquant";
        }
        else if (enFormation)
        {
            phase = "onboarding_formation";
            label = "En formation";
        }
        else
        {
            phase = "active";
            label = "Actif";
        }

        var steps = new List<EmployeeLifecycleStepDto>
        {
            new()
            {
                Id = "account",
                Label = "Compte Planning",
                State = active ? "done" : "blocked",
            },
            new()
            {
                Id = "auth",
                Label = "Compte Auth",
                State = authOk ? "done" : (active ? "current" : "pending"),
            },
            new()
            {
                Id = "formation",
                Label = "Formation initiale",
                State = enFormation ? "current" : (authOk && active ? "done" : "pending"),
            },
            new()
            {
                Id = "production",
                Label = "Passage en production",
                State = !enFormation && authOk && active ? "done" : (enFormation ? "pending" : "pending"),
            },
        };

        return new EmployeeLifecycleStatusDto
        {
            Phase = phase,
            Label = label,
            IsActive = active,
            EnFormation = enFormation,
            AuthProvisioned = authOk,
            FormationDeepLink = enFormation ? $"/users/{u.Id}/edit" : null,
            PassageProductionDeepLink = enFormation ? "/formations/passage-production" : null,
            EditDeepLink = $"/users/{u.Id}/edit",
            Steps = steps,
        };
    }

    private static UserHrProfileDto MapHrProfileDto(UserHrProfile p) => new()
    {
        DateNaissance = p.DateNaissance,
        VilleNaissance = p.VilleNaissance,
        Nationalite = p.Nationalite,
        NumeroCarteAutoentrepreneur = p.NumeroCarteAutoentrepreneur,
        Sexe = p.Sexe,
        SituationFamiliale = p.SituationFamiliale,
        NombreEnfants = p.NombreEnfants,
        Cin = p.Cin,
        Adresse = p.Adresse,
        EmailPersonnel = p.EmailPersonnel,
        Telephone1 = p.Telephone1,
        TelephoneUrgence = p.TelephoneUrgence,
        RelationUrgence = p.RelationUrgence,
        Rib = p.Rib,
        ImmatriculationInterne = p.ImmatriculationInterne,
        ImmatriculationCnss = p.ImmatriculationCnss,
        DateEntree = p.DateEntree,
        DateEmbauche = p.DateEmbauche,
        DateAnciennete = p.DateAnciennete,
        DateSortie = p.DateSortie,
        DateEvolutionPoste = p.DateEvolutionPoste,
        AncienPoste = p.AncienPoste,
        AncienService = p.AncienService,
        NiveauScolaire = p.NiveauScolaire,
        IntitulesEtudes = p.IntitulesEtudes,
        EnFormation = p.EnFormation,
        TypeFormation = p.TypeFormation,
        DateDebutFormation = p.DateDebutFormation,
        DateFinFormationPrevue = p.DateFinFormationPrevue,
        Poste = p.Poste,
        TypeContrat = p.TypeContrat,
        NumeroBox = p.NumeroBox,
        TypeEmploye = TypesEmploye.Code(p),
        CarteImmatriculation = p.CarteImmatriculation,
        NumeroPasseport = p.NumeroPasseport,
    };

    private async Task<Dictionary<int, UserHrProfile>> LoadHrProfilesAsync(IReadOnlyList<int> userIds)
    {
        if (userIds.Count == 0) return new Dictionary<int, UserHrProfile>();
        var profiles = await _context.UserHrProfiles.AsNoTracking()
            .Where(p => userIds.Contains(p.UserId))
            .ToListAsync();
        return profiles.ToDictionary(p => p.UserId);
    }

    /// <summary>v126 — Responsables ajoutés de la fiche (listes vides si personne).</summary>
    private static ResponsablesSupplementairesDto MapSupplementaires(string? json)
    {
        var r = ResponsablesSupplementaires.Lire(json);
        return new ResponsablesSupplementairesDto
        {
            ChefsDeProjet = r.ChefsDeProjet.ToList(),
            Superviseurs = r.Superviseurs.ToList(),
            ReferentsTechniques = r.ReferentsTechniques.ToList(),
        };
    }

    private static string? ResolveOperationalDepartmentName(User u, OrgNameContext orgCtx)
    {
        if (orgCtx.EmployeeOperationalDeptId.TryGetValue(u.Guid, out var deptId)
            && orgCtx.DeptIdToName.TryGetValue(deptId, out var managerDeptName))
        {
            return managerDeptName;
        }

        var poleId = u.SubService?.Service?.Floor?.PrimePoleId
            ?? u.ManagedSubServices?.FirstOrDefault()?.SubService?.Service?.Floor?.PrimePoleId
            ?? u.ManagedServices?.FirstOrDefault()?.Service?.Floor?.PrimePoleId;
        if (!string.IsNullOrWhiteSpace(poleId)
            && orgCtx.PoleIdToDeptName.TryGetValue(poleId.Trim(), out var deptName))
        {
            return deptName;
        }

        return null;
    }

    private static (string? Pole, string? Cellule, string? Service) ResolveOrgNames(User u)
    {
        if (u.SubService?.Service != null)
        {
            return (
                u.SubService.Service.Floor?.Name,
                u.SubService.Service.Name,
                u.SubService.Name);
        }

        var managedSub = u.ManagedSubServices?.FirstOrDefault()?.SubService;
        if (managedSub?.Service != null)
        {
            return (
                managedSub.Service.Floor?.Name,
                managedSub.Service.Name,
                managedSub.Name);
        }

        var managedSvc = u.ManagedServices?.FirstOrDefault()?.Service;
        if (managedSvc != null)
        {
            return (managedSvc.Floor?.Name, managedSvc.Name, null);
        }

        return (null, null, null);
    }
}

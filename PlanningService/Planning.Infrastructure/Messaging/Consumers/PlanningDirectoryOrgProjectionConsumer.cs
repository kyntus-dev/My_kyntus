using Kyntus.Caching;
using Kyntus.Messaging.Contracts;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Planning.Application.Abstractions;
using Planning.Infrastructure.Persistence;
using Planning.Domain.Entities;
using Planning.Infrastructure.Services;

namespace Planning.Infrastructure.Messaging.Consumers;

/// <summary>Projection org canonique Directory → miroir Planning (Floor/Service/SubService).</summary>
public sealed class PlanningDirectoryOrgProjectionConsumer(
    AppDbContext db,
    IUserService userService,
    ILogger<PlanningDirectoryOrgProjectionConsumer> logger,
    ICacheService? cache = null) :
    IConsumer<DirectoryOrgNodeChangedMessage>,
    IConsumer<DirectoryAssignmentChangedMessage>
{
    public async Task Consume(ConsumeContext<DirectoryOrgNodeChangedMessage> context)
    {
        var msg = context.Message;
        if (msg.IsDeleted)
        {
            // Nœud supprimé dans l'Organisation RH : masqué dans Planning, historique conservé.
            await PlanningOrgMirrorArchive.ArchiveAsync(db, msg.Level, msg.NodeId, context.CancellationToken);
            return;
        }

        switch (msg.Level)
        {
            case OrgNodeLevel.Pole:
                await UpsertFloorAsync(msg.NodeId, msg.Name);
                break;
            case OrgNodeLevel.Cellule:
                await UpsertServiceAsync(msg.NodeId, msg.Name, msg.ParentNodeId);
                break;
            case OrgNodeLevel.Service:
                await UpsertSubServiceAsync(msg.NodeId, msg.Name, msg.ParentNodeId);
                break;
        }
    }

    public async Task Consume(ConsumeContext<DirectoryAssignmentChangedMessage> context)
    {
        var msg = context.Message;
        if (msg.Removed)
        {
            await HandleRemovalAsync(msg, context.CancellationToken);
            return;
        }

        if (msg.EmployeeId == Guid.Empty)
            return;

        var user = await db.Users.FirstOrDefaultAsync(
            u => u.Guid == msg.EmployeeId, context.CancellationToken);
        if (user is null && !string.IsNullOrWhiteSpace(msg.EmployeeEmail))
        {
            var email = msg.EmployeeEmail.Trim().ToLowerInvariant();
            user = await db.Users.FirstOrDefaultAsync(
                u => u.Email.ToLower() == email, context.CancellationToken);
        }

        if (user is null)
        {
            logger.LogWarning("Directory assignment: user {Id} not found in Planning", msg.EmployeeId);
            return;
        }

        var roleName = !string.IsNullOrWhiteSpace(msg.NewRole)
            ? KyntusRoleNames.NormalizePlanningRole(msg.NewRole!)
            : msg.Kind switch
            {
                OrgAssignmentKind.ChefDeProjet => KyntusRoleNames.ChefDeProjet,
                OrgAssignmentKind.Superviseur => KyntusRoleNames.Superviseur,
                OrgAssignmentKind.ReferentTechnique => KyntusRoleNames.ReferentTechnique,
                OrgAssignmentKind.Pilote => KyntusRoleNames.Pilote,
                _ => KyntusRoleNames.Employee,
            };

        var role = await db.Roles.FirstOrDefaultAsync(r => r.Name == roleName, context.CancellationToken);
        if (role is not null)
            user.RoleId = role.Id;

        if (msg.Kind == OrgAssignmentKind.Superviseur && !string.IsNullOrWhiteSpace(msg.NodeId))
        {
            var planningService = await db.Services.FirstOrDefaultAsync(
                s => s.PrimeCelluleId == msg.NodeId.Trim(), context.CancellationToken);
            if (planningService is not null)
            {
                user.SubServiceId = null;
                var alreadyLinked = await db.UserManagedServices.AnyAsync(
                    us => us.UserId == user.Id && us.ServiceId == planningService.Id,
                    context.CancellationToken);
                if (!alreadyLinked)
                {
                    db.UserManagedServices.Add(new UserManagedService
                    {
                        UserId = user.Id,
                        ServiceId = planningService.Id,
                    });
                }
            }
        }
        else if (msg.Kind == OrgAssignmentKind.ReferentTechnique && !string.IsNullOrWhiteSpace(msg.NodeId))
        {
            var sub = await db.SubServices.FirstOrDefaultAsync(
                s => s.PrimeServiceId == msg.NodeId.Trim(), context.CancellationToken);
            if (sub is not null)
            {
                user.SubServiceId = sub.Id;
                var alreadyLinked = await db.UserSubServices.AnyAsync(
                    us => us.UserId == user.Id && us.SubServiceId == sub.Id,
                    context.CancellationToken);
                if (!alreadyLinked)
                    db.UserSubServices.Add(new UserSubService { UserId = user.Id, SubServiceId = sub.Id });
            }
        }
        else if (msg.Kind == OrgAssignmentKind.ChefDeProjet)
        {
            user.SubServiceId = null;
        }

        await db.SaveChangesAsync(context.CancellationToken);
        // v57 : le périmètre en cache devient faux à la seconde où la responsabilité change.
        await OublierPerimetreAsync(user.Id, context.CancellationToken);
        logger.LogInformation("Planning Directory assignment {Kind} applied to user {UserId}", msg.Kind, user.Id);

        // Toujours pousser Auth : corrige aussi les désync JWT (rôle Planning déjà à jour).
        await userService.SyncUserRoleToAuthAsync(user.Id, context.CancellationToken);
    }

    /// <summary>
    /// v57 — Efface le périmètre mis en cache pour ce compte (périmètre local, pôles du chef de
    /// projet, nœuds d'Organisation RH). Sans cela, un contrat retiré restait visible jusqu'à
    /// cinq minutes, et l'utilisateur croyait que son retrait n'avait pas été pris en compte.
    /// </summary>
    private async Task OublierPerimetreAsync(int userId, CancellationToken ct)
    {
        if (cache is null) return;
        try
        {
            await cache.RemoveByPrefixAsync(KyntusCacheKeys.PlanningPerimeter(userId), ct);
            await cache.RemoveAsync(KyntusCacheKeys.PlanningPerimeter(userId), ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Périmètre en cache non effacé pour l'utilisateur {UserId}", userId);
        }
    }

    private async Task HandleRemovalAsync(DirectoryAssignmentChangedMessage msg, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Guid == msg.EmployeeId, ct);
        if (user is null)
        {
            logger.LogWarning("Directory assignment removal: user {Id} not found in Planning", msg.EmployeeId);
            return;
        }

        switch (msg.Kind)
        {
            case OrgAssignmentKind.Superviseur when !string.IsNullOrWhiteSpace(msg.NodeId):
            {
                var planningService = await db.Services.FirstOrDefaultAsync(
                    s => s.PrimeCelluleId == msg.NodeId.Trim(), ct);
                if (planningService is not null)
                {
                    var links = await db.UserManagedServices
                        .Where(us => us.UserId == user.Id && us.ServiceId == planningService.Id)
                        .ToListAsync(ct);
                    db.UserManagedServices.RemoveRange(links);
                }
                break;
            }
            case OrgAssignmentKind.ReferentTechnique when !string.IsNullOrWhiteSpace(msg.NodeId):
            {
                var sub = await db.SubServices.FirstOrDefaultAsync(
                    s => s.PrimeServiceId == msg.NodeId.Trim(), ct);
                if (sub is not null)
                {
                    var links = await db.UserSubServices
                        .Where(us => us.UserId == user.Id && us.SubServiceId == sub.Id)
                        .ToListAsync(ct);
                    db.UserSubServices.RemoveRange(links);
                    if (user.SubServiceId == sub.Id)
                    {
                        var remaining = await db.UserSubServices
                            .Where(us => us.UserId == user.Id)
                            .OrderBy(us => us.SubServiceId)
                            .Select(us => (int?)us.SubServiceId)
                            .FirstOrDefaultAsync(ct);
                        user.SubServiceId = remaining;
                    }
                }
                break;
            }
        }

        await db.SaveChangesAsync(ct);
        // v57 : un retrait doit se voir tout de suite, pas après l'expiration du cache.
        await OublierPerimetreAsync(user.Id, ct);
        logger.LogInformation("Planning Directory assignment removal {Kind} applied for user {UserId}", msg.Kind, user.Id);
    }

    private async Task UpsertFloorAsync(string primePoleId, string name)
    {
        var floor = await db.Floors.FirstOrDefaultAsync(f => f.PrimePoleId == primePoleId);
        if (floor is null)
        {
            db.Floors.Add(new Floor
            {
                Name = PlanningOrgMirrorService.NomOrganisation(name) ?? name,
                FloorNumber = await db.Floors.CountAsync() + 1,
                PrimePoleId = primePoleId,
            });
        }
        else
        {
            floor.Name = PlanningOrgMirrorService.NomOrganisation(name) ?? floor.Name;
            floor.IsArchived = false;
        }

        await db.SaveChangesAsync();
    }

    private async Task UpsertServiceAsync(string primeCelluleId, string name, string? parentPoleId)
    {
        // v120 : renommage sans parent (anciens messages) : le nom suit quand même, rattachement inchangé.
        if (string.IsNullOrWhiteSpace(parentPoleId))
        {
            var existante = await db.Services.FirstOrDefaultAsync(s => s.PrimeCelluleId == primeCelluleId);
            if (existante is not null && PlanningOrgMirrorService.NomOrganisation(name) is { } nom && existante.Name != nom)
            {
                existante.Name = nom;
                await db.SaveChangesAsync();
            }
            return;
        }

        var floor = await db.Floors.FirstOrDefaultAsync(f => f.PrimePoleId == parentPoleId);
        if (floor is null)
        {
            floor = new Floor
            {
                Name = $"Pôle {parentPoleId}",
                FloorNumber = await db.Floors.CountAsync() + 1,
                PrimePoleId = parentPoleId,
            };
            db.Floors.Add(floor);
            await db.SaveChangesAsync();
        }

        var service = await db.Services.FirstOrDefaultAsync(s => s.PrimeCelluleId == primeCelluleId);
        if (service is null)
        {
            db.Services.Add(new Service
            {
                FloorId = floor.Id,
                Name = PlanningOrgMirrorService.NomOrganisation(name) ?? name,
                Code = PlanningOrgMirrorCodes.ForCellule(primeCelluleId),
                PrimeCelluleId = primeCelluleId,
            });
        }
        else
        {
            service.Name = PlanningOrgMirrorService.NomOrganisation(name) ?? service.Name;
            service.FloorId = floor.Id;
            service.IsArchived = false;
        }

        await db.SaveChangesAsync();
    }

    private async Task UpsertSubServiceAsync(string primeServiceId, string name, string? parentCelluleId)
    {
        // v120 : renommage sans parent (anciens messages) : le nom suit quand même, rattachement inchangé.
        if (string.IsNullOrWhiteSpace(parentCelluleId))
        {
            var existant = await db.SubServices.FirstOrDefaultAsync(s => s.PrimeServiceId == primeServiceId);
            if (existant is not null && PlanningOrgMirrorService.NomOrganisation(name) is { } nom && existant.Name != nom)
            {
                existant.Name = nom;
                await db.SaveChangesAsync();
            }
            return;
        }

        var service = await db.Services.FirstOrDefaultAsync(s => s.PrimeCelluleId == parentCelluleId);
        if (service is null)
            throw new InvalidOperationException($"Parent cellule {parentCelluleId} not mirrored yet");

        var sub = await db.SubServices.FirstOrDefaultAsync(s => s.PrimeServiceId == primeServiceId);
        if (sub is null)
        {
            db.SubServices.Add(new SubService
            {
                ServiceId = service.Id,
                Name = PlanningOrgMirrorService.NomOrganisation(name) ?? name,
                Code = PlanningOrgMirrorCodes.ForLeafService(primeServiceId),
                PrimeServiceId = primeServiceId,
            });
        }
        else
        {
            sub.Name = PlanningOrgMirrorService.NomOrganisation(name) ?? sub.Name;
            sub.ServiceId = service.Id;
            sub.IsArchived = false;
        }

        await db.SaveChangesAsync();
    }
}

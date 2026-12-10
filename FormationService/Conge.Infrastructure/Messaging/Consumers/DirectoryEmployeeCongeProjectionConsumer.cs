using Conge.Application.Abstractions;
using Conge.Application.Commands.InitialiserSolde;
using Conge.Domain.Entities;
using Conge.Domain.Enums;
using Conge.Domain.Interfaces;
using Kyntus.Messaging.Contracts;
using MassTransit;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Conge.Infrastructure.Messaging.Consumers;

/// <summary>Projection depuis Employee Directory (source canonique employé).</summary>
public sealed class DirectoryEmployeeCongeProjectionConsumer(
    IEmployeSnapshotRepository employeRepo,
    IDemandeCongeRepository demandeRepo,
    IUnitOfWork unitOfWork,
    IMediator mediator,
    IDirectoryOrgCatalog? orgCatalog = null,
    ILogger<DirectoryEmployeeCongeProjectionConsumer>? logger = null,
    ISoldeCongeRepository? soldeRepo = null) : IConsumer<DirectoryEmployeeChangedMessage>
{
    public async Task Consume(ConsumeContext<DirectoryEmployeeChangedMessage> context)
    {
        var msg = context.Message;
        var ct = context.CancellationToken;
        var snapshot = await employeRepo.GetByEmployeIdAsync(msg.EmployeeId, ct);

        if (msg.IsDeleted || !msg.IsActive)
        {
            await HandleInactiveAsync(snapshot, msg.EmployeeId, ct);
            return;
        }

        var managerId = msg.SuperviseurId ?? msg.ParentId ?? Guid.Empty;
        var serviceId = Guid.TryParse(msg.ServiceId, out var parsedSvc) ? parsedSvc : Guid.Empty;
        var orgServiceId = msg.ServiceId;
        var serviceNom = await ResolveServiceNomAsync(orgServiceId, ct);
        var isNew = snapshot is null;

        if (isNew)
        {
            snapshot = EmployeSnapshot.Creer(
                msg.EmployeeId,
                msg.LastName,
                msg.FirstName,
                msg.Email,
                managerId,
                serviceId,
                serviceNom,
                msg.HireDate ?? DateTime.UtcNow,
                false,
                msg.Role,
                msg.PoleId,
                msg.CelluleId,
                orgServiceId,
                msg.BusinessDepartmentId);
            await employeRepo.AddAsync(snapshot, ct);
        }
        else
        {
            if (snapshot!.IsArchived)
                snapshot.Reactiver();

            var previousCellule = snapshot.CelluleId;
            var previousService = snapshot.OrgServiceId;
            var previousEmbauche = snapshot.DateEmbauche.Date;

            snapshot.MettreAJour(
                msg.LastName,
                msg.FirstName,
                msg.Email,
                managerId,
                serviceId,
                serviceNom,
                msg.Role,
                // v119 : la date du compte ne remplace plus l'ancienneté (pour un compte synchronisé, c'est le
                // jour de la synchro). L'ancienneté suit la fiche RH (DirectoryEmployeeHrProfileCongeProjectionConsumer).
                null,
                msg.PoleId,
                msg.CelluleId,
                orgServiceId,
                msg.BusinessDepartmentId);
            employeRepo.Update(snapshot);

            // v104 : date d'ancienneté corrigée (fichier RH) → droit annuel de l'année recalculé.
            if (snapshot.DateEmbauche.Date != previousEmbauche)
                await RecalculerDroitAnnuelAsync(snapshot, ct);

            await SyncOpenDemandesValidationNodeAsync(
                snapshot,
                previousCellule,
                previousService,
                ct);
        }

        await unitOfWork.SaveChangesAsync(ct);

        if (isNew)
        {
            var employe = await employeRepo.GetByEmployeIdAsync(msg.EmployeeId, ct);
            var anciennete = employe!.GetAncienneteAnnees();
            await mediator.Send(
                new InitialiserSoldeCommand(
                    msg.EmployeeId,
                    anciennete,
                    employe!.EstMineur,
                    DateTime.UtcNow.Year),
                ct);
        }
    }

    /// <summary>
    /// v104 — Après un changement de date d'ancienneté, le droit annuel de l'année en cours suit la
    /// nouvelle ancienneté (bonus de 1,5 jour tous les 5 ans) ; les jours déjà pris restent comptés.
    /// </summary>
    private async Task RecalculerDroitAnnuelAsync(EmployeSnapshot snapshot, CancellationToken ct)
    {
        if (soldeRepo is null) return;
        // v105 : avec le compteur cumulé, la lecture du solde le recalcule déjà sur la nouvelle date
        // (le snapshot est enregistré juste après) ; sinon, droit annuel recalculé comme en v104.
        if (await soldeRepo.GetCompteurAsync(snapshot.EmployeId, ct) is not null) return;
        var solde = await soldeRepo.GetByEmployeAndAnneeAsync(snapshot.EmployeId, DateTime.UtcNow.Year, ct);
        if (solde is null) return;
        var droit = PolitiqueConge.CalculerSoldeAnnuel(snapshot.GetAncienneteAnnees(), snapshot.EstMineur);
        if (solde.RecalculerSoldeInitial(droit))
        {
            soldeRepo.Update(solde);
            logger?.LogInformation(
                "CONGE droit annuel de {Id} recalculé après correction de l'ancienneté : {Droit} j", snapshot.EmployeId, droit);
        }
    }

    private async Task HandleInactiveAsync(EmployeSnapshot? snapshot, Guid employeId, CancellationToken ct)
    {
        if (snapshot is null) return;

        var demandes = (await demandeRepo.GetByEmployeIdAsync(employeId, ct)).ToList();
        var hasOpen = demandes.Any(d =>
            d.Statut is StatutDemande.EnAttente or StatutDemande.EnAttenteRh);

        if (hasOpen)
        {
            snapshot.Archiver();
            employeRepo.Update(snapshot);
            await unitOfWork.SaveChangesAsync(ct);
            logger?.LogInformation(
                "CONGE employé {Id} archivé (demandes ouvertes) au lieu d’être supprimé",
                employeId);
            return;
        }

        employeRepo.Remove(snapshot);
        await unitOfWork.SaveChangesAsync(ct);
    }

    private async Task SyncOpenDemandesValidationNodeAsync(
        EmployeSnapshot snapshot,
        string? previousCellule,
        string? previousService,
        CancellationToken ct)
    {
        var celluleChanged = !string.Equals(previousCellule, snapshot.CelluleId, StringComparison.OrdinalIgnoreCase);
        var serviceChanged = !string.Equals(previousService, snapshot.OrgServiceId, StringComparison.OrdinalIgnoreCase);
        if (!celluleChanged && !serviceChanged)
            return;

        var (nodeId, level) = ResolveValidationNode(snapshot);
        if (string.IsNullOrWhiteSpace(nodeId))
            return;

        var demandes = await demandeRepo.GetByEmployeIdAsync(snapshot.EmployeId, ct);
        var updated = false;
        foreach (var d in demandes.Where(x =>
                     x.Statut is StatutDemande.EnAttente or StatutDemande.EnAttenteRh))
        {
            if (string.Equals(d.ValidationNodeId, nodeId, StringComparison.OrdinalIgnoreCase))
                continue;
            d.AssignerNoeudValidation(nodeId, level);
            demandeRepo.Update(d);
            updated = true;
        }

        if (updated)
            logger?.LogInformation(
                "CONGE ValidationNodeId recalculé pour {Email} → {Node}/{Level}",
                snapshot.Email, nodeId, level);
    }

    private async Task<string> ResolveServiceNomAsync(string? orgServiceId, CancellationToken ct)
    {
        var id = QuotaCongeService.NormalizeNodeId(orgServiceId);
        if (id is null) return string.Empty;
        if (orgCatalog is null) return string.Empty;
        try
        {
            var name = await orgCatalog.ResolveNodeNameAsync(id, ct);
            if (!string.IsNullOrWhiteSpace(name)
                && !string.Equals(name, id, StringComparison.OrdinalIgnoreCase))
                return name;
        }
        catch
        {
            /* soft */
        }

        return string.Empty;
    }

    private static (string? NodeId, string? Level) ResolveValidationNode(EmployeSnapshot employe)
    {
        if (!string.IsNullOrWhiteSpace(employe.CelluleId))
            return (employe.CelluleId, "Cellule");
        if (!string.IsNullOrWhiteSpace(employe.OrgServiceId))
            return (employe.OrgServiceId, "Service");
        if (employe.ServiceId != Guid.Empty)
            return (employe.ServiceId.ToString(), "Service");
        return (null, null);
    }
}

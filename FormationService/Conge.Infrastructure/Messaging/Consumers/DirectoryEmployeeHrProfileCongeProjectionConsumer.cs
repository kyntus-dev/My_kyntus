using Conge.Domain.Entities;
using Conge.Domain.Interfaces;
using Kyntus.Messaging.Contracts;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace Conge.Infrastructure.Messaging.Consumers;

/// <summary>
/// Projection profil RH canonique — met à jour EstMineur depuis DateNaissance.
/// v119 : et la date d'ancienneté des congés depuis la fiche RH (ancienneté, sinon embauche, sinon entrée),
/// pour que les corrections des RH soient prises en compte par le solde (1,5 j par mois depuis cette date).
/// </summary>
public sealed class DirectoryEmployeeHrProfileCongeProjectionConsumer(
    IEmployeSnapshotRepository employeRepo,
    IUnitOfWork unitOfWork,
    ISoldeCongeRepository? soldeRepo = null,
    ILogger<DirectoryEmployeeHrProfileCongeProjectionConsumer>? logger = null,
    Conge.Application.Abstractions.IEmployeSnapshotEnsure? snapshotEnsure = null) : IConsumer<DirectoryEmployeeHrProfileChangedMessage>
{
    public async Task Consume(ConsumeContext<DirectoryEmployeeHrProfileChangedMessage> context)
    {
        var msg = context.Message;
        var ct = context.CancellationToken;
        if (msg.IsDeleted)
            return;

        var snapshot = await employeRepo.GetByEmployeIdAsync(msg.EmployeeId, ct);
        // v188 — Fiche Congés pas encore créée : on la crée depuis l'annuaire, sinon la date d'ancienneté de la
        // fiche RH était perdue et le compteur partait de la date du compte.
        if (snapshot is null && snapshotEnsure is not null)
        {
            try
            {
                snapshot = await snapshotEnsure.EnsureAsync(new(msg.EmployeeId, null, null, null, false), ct);
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "CONGE fiche introuvable pour {Id} : ancienneté non appliquée.", msg.EmployeeId);
            }
            if (snapshot is not null)
                snapshot = await employeRepo.GetByEmployeIdAsync(msg.EmployeeId, ct) ?? snapshot;
        }
        if (snapshot is null)
            return;

        snapshot.MettreAJourEstMineur(EmployeSnapshot.ComputeEstMineur(msg.DateNaissance));

        var anciennete = EmployeSnapshot.DateAncienneteFiche(msg.DateAnciennete, msg.DateEmbauche, msg.DateEntree);
        if (anciennete is DateOnly date && snapshot.MettreAJourDateAnciennete(date))
        {
            logger?.LogInformation("CONGE ancienneté de {Id} alignée sur la fiche RH : {Date}", snapshot.EmployeId, date);
            await RecalculerDroitAnnuelAsync(snapshot, ct);
        }

        employeRepo.Update(snapshot);
        await unitOfWork.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Comme en v104 : sans compteur cumulé, le droit annuel de l'année suit la nouvelle ancienneté. Avec le
    /// compteur cumulé (v105), rien à faire : la lecture du solde recalcule l'acquis depuis la nouvelle date.
    /// </summary>
    private async Task RecalculerDroitAnnuelAsync(EmployeSnapshot snapshot, CancellationToken ct)
    {
        if (soldeRepo is null) return;
        if (await soldeRepo.GetCompteurAsync(snapshot.EmployeId, ct) is not null) return;
        var solde = await soldeRepo.GetByEmployeAndAnneeAsync(snapshot.EmployeId, DateTime.UtcNow.Year, ct);
        if (solde is null) return;
        var droit = PolitiqueConge.CalculerSoldeAnnuel(snapshot.GetAncienneteAnnees(), snapshot.EstMineur);
        if (solde.RecalculerSoldeInitial(droit))
            soldeRepo.Update(solde);
    }
}

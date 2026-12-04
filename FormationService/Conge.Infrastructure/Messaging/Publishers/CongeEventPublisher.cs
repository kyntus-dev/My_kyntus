using Conge.Application.Contracts;
using Kyntus.Messaging.Contracts;
using MassTransit;

namespace Conge.Infrastructure.Messaging.Publishers;

public class CongeEventPublisher : ICongeEventPublisher
{
    private readonly IPublishEndpoint _publishEndpoint;

    public CongeEventPublisher(IPublishEndpoint publishEndpoint)
        => _publishEndpoint = publishEndpoint;

    public async Task PublishCongeValideAsync(
        Guid employeId,
        Guid demandeId,
        DateTime dateDebut,
        DateTime dateFin,
        double nombreJours,
        string typeConge,
        string? typeExceptionnel = null,
        Guid? validateurId = null,
        string? validateurNom = null,
        CancellationToken ct = default)
    {
        await _publishEndpoint.Publish(new CongeValideMessage
        {
            DemandeId = demandeId,
            EmployeId = employeId,
            DateDebut = dateDebut,
            DateFin = dateFin,
            NombreJours = nombreJours,
            DateValidation = DateTime.UtcNow,
            TypeConge = typeConge,
            TypeExceptionnel = typeExceptionnel,
            ValidateurId = validateurId,
            ValidateurNom = validateurNom,
        }, ct);
    }

    public async Task PublishCongeModifieAsync(
        Guid employeId,
        Guid demandeId,
        DateTime dateDebut,
        DateTime dateFin,
        double nombreJours,
        string typeConge,
        string? typeExceptionnel,
        DateTime ancienneDateDebut,
        DateTime ancienneDateFin,
        Guid? acteurId = null,
        string? acteurNom = null,
        CancellationToken ct = default)
    {
        await _publishEndpoint.Publish(new CongeValideMessage
        {
            DemandeId = demandeId,
            EmployeId = employeId,
            DateDebut = dateDebut,
            DateFin = dateFin,
            NombreJours = nombreJours,
            DateValidation = DateTime.UtcNow,
            TypeConge = typeConge,
            TypeExceptionnel = typeExceptionnel,
            ValidateurId = acteurId,
            ValidateurNom = acteurNom,
            Modification = true,
            AncienneDateDebut = ancienneDateDebut,
            AncienneDateFin = ancienneDateFin,
        }, ct);
    }

    public async Task PublishCongeHistoriqueAsync(
        Guid employeId,
        Guid demandeId,
        DateTime dateDebut,
        DateTime dateFin,
        double nombreJours,
        string typeConge,
        Guid? acteurId = null,
        string? acteurNom = null,
        CancellationToken ct = default)
    {
        await _publishEndpoint.Publish(new CongeValideMessage
        {
            DemandeId = demandeId,
            EmployeId = employeId,
            DateDebut = dateDebut,
            DateFin = dateFin,
            NombreJours = nombreJours,
            DateValidation = DateTime.UtcNow,
            TypeConge = typeConge,
            ValidateurId = acteurId,
            ValidateurNom = acteurNom,
            HistoriqueImporte = true,
        }, ct);
    }

    public async Task PublishCongeHistoriqueRetireAsync(
        Guid employeId,
        Guid demandeId,
        Guid? acteurId = null,
        string? acteurNom = null,
        CancellationToken ct = default)
    {
        await _publishEndpoint.Publish(new CongeRefuseMessage
        {
            DemandeId = demandeId,
            EmployeId = employeId,
            Motif = "Annulation de la reprise de l'historique HTEL",
            ValidateurId = acteurId,
            ValidateurNom = acteurNom,
            HistoriqueImporte = true,
        }, ct);
    }

    /// <summary>v119 — congé HTEL à venir repris automatiquement (planning marqué, aucune notification).</summary>
    public async Task PublishCongeHtelAVenirAsync(
        Guid employeId,
        Guid demandeId,
        DateTime dateDebut,
        DateTime dateFin,
        double nombreJours,
        CancellationToken ct = default)
    {
        await _publishEndpoint.Publish(new CongeValideMessage
        {
            DemandeId = demandeId,
            EmployeId = employeId,
            DateDebut = dateDebut,
            DateFin = dateFin,
            NombreJours = nombreJours,
            DateValidation = DateTime.UtcNow,
            TypeConge = "Annuel",
            ValidateurNom = "HTEL",
            SynchroHtel = true,
        }, ct);
    }

    /// <summary>v119 — congé HTEL à venir retiré de HTEL (journées rendues au planning, aucune notification).</summary>
    public async Task PublishCongeHtelAVenirRetireAsync(
        Guid employeId,
        Guid demandeId,
        CancellationToken ct = default)
    {
        await _publishEndpoint.Publish(new CongeRefuseMessage
        {
            DemandeId = demandeId,
            EmployeId = employeId,
            Motif = "Congé retiré du calendrier de présence HTEL",
            SynchroHtel = true,
        }, ct);
    }

    public Task PublishJournalAsync(JournalActionMessage message, CancellationToken ct = default)
        => _publishEndpoint.Publish(message, ct);

    public async Task PublishCongeRefuseAsync(
        Guid employeId,
        Guid demandeId,
        string motif,
        Guid? validateurId = null,
        string? validateurNom = null,
        CancellationToken ct = default)
    {
        await _publishEndpoint.Publish(new CongeRefuseMessage
        {
            DemandeId = demandeId,
            EmployeId = employeId,
            Motif = motif,
            ValidateurId = validateurId,
            ValidateurNom = validateurNom,
        }, ct);
    }

    public async Task PublishCongeDemandeAsync(
        Guid employeId,
        Guid demandeId,
        Guid managerId,
        DateTime dateDebut,
        DateTime dateFin,
        CancellationToken ct = default)
    {
        await _publishEndpoint.Publish(new CongeDemandeMessage
        {
            DemandeId = demandeId,
            EmployeId = employeId,
            ManagerId = managerId,
            DateDebut = dateDebut,
            DateFin = dateFin
        }, ct);
    }
}

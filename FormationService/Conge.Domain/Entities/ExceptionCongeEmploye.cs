namespace Conge.Domain.Entities;

/// <summary>
/// v194 — Exception aux règles de congés pour un collaborateur (réglée par l'Admin ou la RH dans Congés ›
/// Paramètres) : hors périodes interdites, hors quota d'absents simultanés, et/ou valide lui-même ses demandes.
/// Une ligne par collaborateur ; sans aucune case cochée, la ligne est supprimée.
/// </summary>
public class ExceptionCongeEmploye
{
    public Guid EmployeId { get; private set; }
    public bool SansPeriodesInterdites { get; private set; }
    public bool SansQuota { get; private set; }
    public bool ValideSesConges { get; private set; }
    public string? Motif { get; private set; }
    public DateTime UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }

    private ExceptionCongeEmploye() { }

    public static ExceptionCongeEmploye Creer(Guid employeId)
    {
        if (employeId == Guid.Empty) throw new ArgumentException("Collaborateur requis.", nameof(employeId));
        return new ExceptionCongeEmploye { EmployeId = employeId, UpdatedAt = DateTime.UtcNow };
    }

    public void Definir(bool sansPeriodesInterdites, bool sansQuota, bool valideSesConges, string? motif, Guid? updatedBy)
    {
        SansPeriodesInterdites = sansPeriodesInterdites;
        SansQuota = sansQuota;
        ValideSesConges = valideSesConges;
        Motif = string.IsNullOrWhiteSpace(motif) ? null : motif.Trim()[..Math.Min(motif.Trim().Length, 300)];
        UpdatedAt = DateTime.UtcNow;
        UpdatedBy = updatedBy;
    }

    public bool Vide => !SansPeriodesInterdites && !SansQuota && !ValideSesConges;
}

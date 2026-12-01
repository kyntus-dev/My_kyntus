using Conge.Application.Abstractions;
using Conge.Domain.Entities;

namespace Conge.Application.Services;

/// <summary>v99 — Jour férié exclu d'un décompte.</summary>
public sealed record FerieExcluDto(DateOnly Jour, string Nom);

/// <summary>v99 — Décompte d'un congé annuel tel que le serveur l'appliquera, pour l'afficher avant l'envoi.</summary>
public sealed record DecompteCongeDto(
    double Jours,
    int JoursCalendaires,
    int DimanchesExclus,
    int SamedisOffExclus,
    double SamedisDecomptes,
    IReadOnlyList<FerieExcluDto> FeriesExclus,
    bool SamedisVerifies,
    string RegleSamedi);

/// <summary>
/// v99 — Calcule le décompte d'une période pour un agent : mêmes règles et même calendrier des samedis
/// que la création et la modification d'un congé annuel.
/// </summary>
public sealed class DecompteCongeService(ICalendrierSamedisProvider? samedis = null)
{
    public async Task<DecompteCongeDto> CalculerAsync(Guid employeId, DateTime du, DateTime au, CancellationToken ct = default)
    {
        if (au.Date < du.Date) (du, au) = (au, du);
        var calendrier = await ObtenirAsync(samedis, employeId, du, au, ct);
        var d = PolitiqueConge.DecompterJours(du, au, calendrier);
        return new DecompteCongeDto(
            d.Jours, d.JoursCalendaires, d.DimanchesExclus, d.SamedisOffExclus, d.SamedisDecomptes,
            d.FeriesExclus.Select(f => new FerieExcluDto(f.Jour, f.Nom)).ToList(),
            d.SamedisVerifies, d.RegleSamedi);
    }

    /// <summary>Calendrier des samedis d'une période ; sans fournisseur, aucun samedi (règle d'avant la v99).</summary>
    public static async Task<CalendrierSamedis> ObtenirAsync(
        ICalendrierSamedisProvider? fournisseur, Guid employeId, DateTime du, DateTime au, CancellationToken ct)
    {
        if (fournisseur is null) return CalendrierSamedis.Aucun();
        try
        {
            return await fournisseur.ObtenirAsync(employeId, DateOnly.FromDateTime(du.Date), DateOnly.FromDateTime(au.Date), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return CalendrierSamedis.NonVerifie();
        }
    }
}

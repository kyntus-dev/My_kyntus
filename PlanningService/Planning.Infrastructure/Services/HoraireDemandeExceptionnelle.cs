using Planning.Domain.Entities;

namespace Planning.Infrastructure.Services;

/// <summary>
/// v218 — Horaire à poser pour une demande exceptionnelle approuvée. C'est l'heure demandée qui compte, pas l'horaire
/// de la cellule choisi ce jour-là : il peut avoir été renommé, déplacé ou retiré depuis. Fonction pure, testée.
/// </summary>
public static class HoraireDemandeExceptionnelle
{
    /// <param name="Horaire">Horaire de la semaine (effectifs, pause).</param>
    /// <param name="Debut">Heures exactes de la journée quand aucun horaire de la semaine ne commence à l'heure demandée.</param>
    public sealed record Pose(SubServiceShiftConfig Horaire, TimeOnly? Debut = null, TimeOnly? Fin = null);

    /// <param name="semaine">Horaires du lundi au vendredi.</param>
    /// <param name="samedi">Horaires du samedi quand la demande porte sur un samedi ; sinon null.</param>
    /// <returns>Null si l'heure demandée est inconnue (ancienne demande) ou si la semaine n'a aucun horaire.</returns>
    public static Pose? Resoudre(
        TimeOnly? heure, string? libelle, IReadOnlyList<SubServiceShiftConfig> semaine, IReadOnlyList<SubServiceShiftConfig>? samedi = null)
    {
        if (heure is not { } h) return null;

        foreach (var horaires in new[] { semaine, samedi ?? [] })
        {
            var memeHeure = horaires.Where(s => s.StartTime == h).ToList();
            if (memeHeure.Count > 0)
                return new Pose(memeHeure.FirstOrDefault(s => string.Equals(s.Label, libelle, StringComparison.OrdinalIgnoreCase)) ?? memeHeure[0]);
        }

        // Plus aucun horaire à cette heure : l'heure demandée est posée telle quelle, sur l'horaire le plus proche.
        var proche = (samedi is { Count: > 0 } ? samedi : semaine)
            .OrderBy(s => Math.Abs((s.StartTime.ToTimeSpan() - h.ToTimeSpan()).TotalMinutes))
            .ThenBy(s => s.DisplayOrder)
            .FirstOrDefault();
        if (proche is null) return null;
        var fin = h.Add(proche.EndTime - proche.StartTime);
        return fin > h ? new Pose(proche, h, fin) : new Pose(proche);
    }
}

using Planning.Domain.Entities;

namespace Planning.Infrastructure.Services;

/// <summary>v219 — Horaire fixe d'un agent : journée à poser à la génération. Fonctions pures, testées.</summary>
public static class HoraireFixeAgent
{
    /// <param name="Horaire">Horaire de la cellule auquel la journée est rattachée (effectifs, pause).</param>
    /// <param name="Debut">Heures exactes quand elles diffèrent de cet horaire ; sinon null.</param>
    /// <param name="DansQuota">
    /// L'agent occupe une place de cet horaire (même heure de début). Sinon il est en plus : les places de la cellule
    /// restent toutes aux agents en rotation.
    /// </param>
    public sealed record Pose(SubServiceShiftConfig Horaire, TimeOnly? Debut, TimeOnly? Fin, bool DansQuota);

    /// <returns>Null si la semaine n'a aucun horaire.</returns>
    public static Pose? Resoudre(TimeOnly debut, TimeOnly fin, IReadOnlyList<SubServiceShiftConfig> horaires)
    {
        var memeDebut = horaires.Where(h => h.StartTime == debut).OrderBy(h => h.EndTime == fin ? 0 : 1).ThenBy(h => h.DisplayOrder).FirstOrDefault();
        if (memeDebut is not null)
            return memeDebut.EndTime == fin
                ? new Pose(memeDebut, null, null, true)
                : new Pose(memeDebut, debut, fin, true);
        return HorairesSamediManuels.PlusProche(horaires, debut, fin) is { } proche
            ? new Pose(proche, debut, fin, false)
            : null;
    }

    /// <summary>
    /// Pause d'une journée aux heures exactes : au même moment de la journée que dans l'horaire rattaché (« 4 h après
    /// l'arrivée »). Hors de la journée : pas de pause.
    /// </summary>
    public static TimeOnly? Pause(TimeOnly? pause, TimeOnly debutHoraire, TimeOnly debut, TimeOnly fin)
    {
        if (pause is not { } p) return null;
        var decalee = p.Add(debut.ToTimeSpan() - debutHoraire.ToTimeSpan());
        return HorairesSamediManuels.PauseDansLaJournee(decalee, debut, fin) ? decalee : null;
    }
}

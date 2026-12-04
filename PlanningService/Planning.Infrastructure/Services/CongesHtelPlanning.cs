using Microsoft.EntityFrameworkCore;
using Planning.Infrastructure.Persistence;

namespace Planning.Infrastructure.Services;

/// <summary>
/// v119 — Congés validés dans HTEL (calendrier de présence), à venir ou en cours, repris automatiquement
/// par Congés. L'absence est enregistrée comme tout congé validé (tableau de présence, paie, génération des
/// semaines à venir) ; sur les plannings déjà générés, seules les journées concernées passent en congé,
/// comme pour un motif saisi dans Présence : ni régénération, ni dépublication, le trou reste visible.
/// </summary>
public static class CongesHtelPlanning
{
    /// <summary>Journées du <paramref name="du"/> au <paramref name="au"/> inclus (ordre indifférent).</summary>
    public static List<DateOnly> JoursEntre(DateOnly du, DateOnly au)
    {
        if (au < du) (du, au) = (au, du);
        var jours = new List<DateOnly>(au.DayNumber - du.DayNumber + 1);
        for (var j = du; j <= au; j = j.AddDays(1)) jours.Add(j);
        return jours;
    }

    /// <summary>
    /// Pose la période (et rend l'ancienne quand les dates ont changé dans HTEL). Renvoie le nombre de
    /// journées de planning modifiées.
    /// </summary>
    public static async Task<int> PoserAsync(
        AppDbContext db, int userId, DateOnly du, DateOnly au, (DateOnly Debut, DateOnly Fin)? ancienne,
        CancellationToken ct = default)
    {
        var poses = JoursEntre(du, au);
        var retires = ancienne is { } a ? JoursEntre(a.Debut, a.Fin).Except(poses).ToList() : [];
        retires = await SansMotifPresenceAsync(db, userId, retires, ct);
        return await PresenceAbsencesPlanning.AppliquerAuPlanningAsync(db, userId, poses, retires, ct);
    }

    /// <summary>
    /// Période retirée de HTEL : ses journées retrouvent leur shift, sauf celles encore couvertes par un
    /// autre congé validé ou par un motif d'absence saisi dans Présence.
    /// </summary>
    public static async Task<int> RendreAsync(
        AppDbContext db, int userId, DateOnly du, DateOnly au, CancellationToken ct = default)
    {
        var retires = await SansMotifPresenceAsync(db, userId, JoursEntre(du, au), ct);
        return await PresenceAbsencesPlanning.AppliquerAuPlanningAsync(db, userId, [], retires, ct);
    }

    private static async Task<List<DateOnly>> SansMotifPresenceAsync(
        AppDbContext db, int userId, List<DateOnly> jours, CancellationToken ct)
    {
        if (jours.Count == 0) return jours;
        var du = jours.Min();
        var au = jours.Max();
        var motifs = (await db.PresenceJours.AsNoTracking()
                .Where(p => p.UserId == userId && p.Jour >= du && p.Jour <= au && p.Code != null && !p.AbsencePartielle)
                .Select(p => p.Jour)
                .ToListAsync(ct))
            .ToHashSet();
        return jours.Where(j => !motifs.Contains(j)).ToList();
    }
}

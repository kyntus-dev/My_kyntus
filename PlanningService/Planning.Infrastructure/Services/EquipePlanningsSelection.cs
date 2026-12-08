namespace Planning.Infrastructure.Services;

/// <summary>
/// v134 — Plannings de « Planning de l'équipe » (et unités proposées pour les renforts samedi) : les
/// <paramref name="parUnite"/> derniers plannings publiés de chaque unité du périmètre, et non plus les 10 derniers
/// de tout le périmètre, qui masquaient des pôles entiers aux responsables de plusieurs pôles.
/// </summary>
public static class EquipePlanningsSelection
{
    public static List<int> Choisir(IReadOnlyList<(int Id, int SubServiceId, DateOnly WeekStartDate)> publies, int parUnite = 3, int maximum = 400) =>
        publies
            .GroupBy(p => p.SubServiceId)
            .SelectMany(g => g.OrderByDescending(p => p.WeekStartDate).ThenByDescending(p => p.Id).Take(parUnite))
            .OrderByDescending(p => p.WeekStartDate)
            .ThenBy(p => p.SubServiceId)
            .Take(maximum)
            .Select(p => p.Id)
            .ToList();
}

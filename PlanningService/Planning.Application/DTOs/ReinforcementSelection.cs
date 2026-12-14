namespace Planning.Application.DTOs.Planning;

/// <summary>v125 — Renfort du samedi : choix des volontaires retenus et de leur créneau.</summary>
public static class ReinforcementSelection
{
    /// <summary>
    /// Agent → créneau. Avec <see cref="SelectReinforcementVolunteersDto.Affectations"/> : un créneau par agent
    /// (un agent cité deux fois garde son dernier choix). Sinon : les agents de <c>UserIds</c> sur
    /// <c>ShiftConfigId</c>, comme avant.
    /// </summary>
    public static IReadOnlyDictionary<int, int> CreneauxParAgent(SelectReinforcementVolunteersDto dto)
    {
        var res = new Dictionary<int, int>();
        if (dto.Affectations is { Count: > 0 })
        {
            foreach (var a in dto.Affectations)
            {
                if (a.UserId <= 0)
                    continue;
                if (a.ShiftConfigId <= 0)
                    throw new InvalidOperationException("Choisissez un créneau pour chaque agent retenu.");
                res[a.UserId] = a.ShiftConfigId;
            }
            return res;
        }

        foreach (var uid in (dto.UserIds ?? new List<int>()).Where(x => x > 0).Distinct())
        {
            if (dto.ShiftConfigId <= 0)
                throw new InvalidOperationException("Choisissez un créneau.");
            res[uid] = dto.ShiftConfigId;
        }
        return res;
    }
}

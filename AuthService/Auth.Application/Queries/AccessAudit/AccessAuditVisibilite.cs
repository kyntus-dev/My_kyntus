using Auth.Application.DTOs;

namespace Auth.Application.Queries.AccessAudit;

/// <summary>
/// v191 — Le Super Admin est invisible : ses connexions, échecs et déconnexions n'apparaissent dans
/// « Historique d'accès » que pour lui-même. Reconnu par son compte (id Auth) ou par son adresse.
/// </summary>
public static class AccessAuditVisibilite
{
    public static IReadOnlyList<AccessAuditEntryDto> SansSuperAdmins(
        IEnumerable<AccessAuditEntryDto> lignes,
        IReadOnlyCollection<int> idsSuperAdmins,
        IReadOnlyCollection<string> adressesSuperAdmins,
        int take)
    {
        var adresses = new HashSet<string>(
            adressesSuperAdmins.Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim()),
            StringComparer.OrdinalIgnoreCase);
        return lignes
            .Where(l => !(l.UserId is int id && idsSuperAdmins.Contains(id)))
            .Where(l => !adresses.Contains((l.Email ?? string.Empty).Trim()))
            .Take(Math.Max(0, take))
            .ToList();
    }
}

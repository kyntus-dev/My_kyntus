using Microsoft.EntityFrameworkCore;
using Planning.Domain.Entities;

namespace Planning.Infrastructure.Services;

/// <summary>
/// v128 — Les responsables ajoutés sur une fiche (v126, ex. « Asmae RAMDANI - Salah Eddine ZEMMOURI ») voient l'agent
/// comme le principal : liste « Mon équipe » et fiche en lecture. Les droits de modification sont inchangés.
/// </summary>
public partial class UserService
{
    public async Task<bool> EstResponsableAjouteAsync(int authUserId, int targetUserId, CancellationToken ct = default)
    {
        var moi = await _context.Users.AsNoTracking()
            .Where(u => u.AuthUserId == authUserId && u.IsActive)
            .Select(u => u.Id)
            .FirstOrDefaultAsync(ct);
        return moi != 0 && (await AgentsResponsableAjouteAsync(moi, ct)).Contains(targetUserId);
    }

    /// <summary>Agents actifs dont la fiche désigne ce compte Planning comme responsable ajouté.</summary>
    private async Task<List<int>> AgentsResponsableAjouteAsync(int planningUserId, CancellationToken ct)
    {
        var guid = await _context.Users.AsNoTracking()
            .Where(u => u.Id == planningUserId)
            .Select(u => u.Guid)
            .FirstOrDefaultAsync(ct);
        if (guid == Guid.Empty) return new List<int>();
        var cle = guid.ToString();
        return (await _context.UserHrProfiles.AsNoTracking()
                .Where(p => p.ResponsablesSupplementaires != null && p.ResponsablesSupplementaires.Contains(cle)
                            && p.User.IsActive && p.UserId != planningUserId)
                .Select(p => new { p.UserId, p.ResponsablesSupplementaires })
                .ToListAsync(ct))
            .Where(p => ResponsablesSupplementaires.Lire(p.ResponsablesSupplementaires).Contient(guid))
            .Select(p => p.UserId)
            .ToList();
    }
}

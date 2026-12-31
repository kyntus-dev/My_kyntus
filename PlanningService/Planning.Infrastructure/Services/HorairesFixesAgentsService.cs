using Microsoft.EntityFrameworkCore;
using Planning.Application.DTOs.Planning;
using Planning.Domain.Entities;
using Planning.Infrastructure.Helpers;
using Planning.Infrastructure.Persistence;

namespace Planning.Infrastructure.Services;

/// <summary>v219 — Horaires fixes des agents d'une cellule (« Configuration des shifts »).</summary>
public sealed class HorairesFixesAgentsService(AppDbContext db)
{
    public async Task<HorairesFixesCelluleDto> LireAsync(int subServiceId, CancellationToken ct = default)
    {
        var agents = await db.Users.AsNoTracking()
            .Where(u => u.SubServiceId == subServiceId && u.IsActive)
            .Where(PostesProduction.Planifiable)
            .Select(u => new { u.Id, u.FirstName, u.LastName })
            .ToListAsync(ct);
        var ids = agents.Select(a => a.Id).ToList();
        var fixes = await db.AgentsHorairesFixes.AsNoTracking()
            .Where(h => h.SubServiceId == subServiceId && ids.Contains(h.UserId))
            .ToListAsync(ct);
        var modele = await db.SubServiceShiftConfigs.AsNoTracking()
            .Where(c => c.SubServiceId == subServiceId && c.IsTemplate)
            .ToListAsync(ct);

        return new HorairesFixesCelluleDto(
            subServiceId,
            agents.Select(a => new HoraireFixeAgentOptionDto(a.Id, UserDisplayName.Format(a.FirstName, a.LastName)))
                .OrderBy(a => a.Nom, StringComparer.CurrentCultureIgnoreCase).ToList(),
            modele.OrderBy(c => c.StartTime).ThenBy(c => c.DisplayOrder)
                .Select(c => new HoraireFixeCreneauDto(c.Label, Texte(c.StartTime)!, Texte(c.EndTime)!, c.AppliesToSaturday))
                .DistinctBy(c => (c.Debut, c.Fin, c.Samedi)).ToList(),
            fixes.Select(h => new HoraireFixeAgentDto
            {
                UserId = h.UserId,
                HeureDebut = Texte(h.HeureDebut)!,
                HeureFin = Texte(h.HeureFin)!,
                SamediDebut = Texte(h.SamediDebut),
                SamediFin = Texte(h.SamediFin),
            }).ToList());
    }

    /// <summary>Remplace la liste de la cellule. Lève <see cref="InvalidOperationException"/> (message lisible) si la saisie est incorrecte.</summary>
    public async Task<HorairesFixesCelluleDto> EnregistrerAsync(
        int subServiceId, SaveHorairesFixesDto dto, int? par, CancellationToken ct = default)
    {
        var agents = (await db.Users.AsNoTracking()
                .Where(u => u.SubServiceId == subServiceId && u.IsActive)
                .Where(PostesProduction.Planifiable)
                .Select(u => new { u.Id, u.FirstName, u.LastName })
                .ToListAsync(ct))
            .ToDictionary(u => u.Id, u => UserDisplayName.Format(u.FirstName, u.LastName));

        var lignes = new Dictionary<int, AgentHoraireFixe>();
        foreach (var h in dto.Horaires)
        {
            if (!agents.TryGetValue(h.UserId, out var nom))
                throw new InvalidOperationException("Un agent choisi n'est plus dans cette cellule : rechargez la page.");
            if (lignes.ContainsKey(h.UserId))
                throw new InvalidOperationException($"{nom} est choisi deux fois.");
            var (semaine, samedi) = Heures(h, nom);
            lignes[h.UserId] = new AgentHoraireFixe
            {
                UserId = h.UserId,
                SubServiceId = subServiceId,
                HeureDebut = semaine.Debut,
                HeureFin = semaine.Fin,
                SamediDebut = samedi?.Debut,
                SamediFin = samedi?.Fin,
                UpdatedAt = DateTime.UtcNow,
                UpdatedBy = par,
            };
        }

        // Une ligne par agent, même s'il avait un horaire fixe dans son ancienne cellule.
        var choisis = lignes.Keys.ToList();
        var existants = await db.AgentsHorairesFixes
            .Where(h => h.SubServiceId == subServiceId || choisis.Contains(h.UserId))
            .ToListAsync(ct);
        foreach (var e in existants)
        {
            if (!lignes.Remove(e.UserId, out var n))
            {
                db.AgentsHorairesFixes.Remove(e);
                continue;
            }
            if (e.SubServiceId == n.SubServiceId && e.HeureDebut == n.HeureDebut && e.HeureFin == n.HeureFin
                && e.SamediDebut == n.SamediDebut && e.SamediFin == n.SamediFin)
                continue;
            (e.SubServiceId, e.HeureDebut, e.HeureFin, e.SamediDebut, e.SamediFin, e.UpdatedAt, e.UpdatedBy) =
                (n.SubServiceId, n.HeureDebut, n.HeureFin, n.SamediDebut, n.SamediFin, n.UpdatedAt, n.UpdatedBy);
        }
        db.AgentsHorairesFixes.AddRange(lignes.Values);
        await db.SaveChangesAsync(ct);
        return await LireAsync(subServiceId, ct);
    }

    private static ((TimeOnly Debut, TimeOnly Fin) Semaine, (TimeOnly Debut, TimeOnly Fin)? Samedi) Heures(HoraireFixeAgentDto h, string nom)
    {
        try
        {
            var semaine = HorairesSamediManuels.Lire(h.HeureDebut, h.HeureFin)
                ?? throw new InvalidOperationException("Choisissez un horaire.");
            return (semaine, HorairesSamediManuels.Lire(h.SamediDebut, h.SamediFin));
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException($"{nom} : {ex.Message}");
        }
    }

    private static string? Texte(TimeOnly? t) => t?.ToString("HH:mm");
}

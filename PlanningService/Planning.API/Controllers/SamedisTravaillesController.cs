using System.Globalization;
using Kyntus.Identity.Jwt;
using Kyntus.Messaging.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Planning.Infrastructure.Persistence;
using Planning.Infrastructure.Services;

namespace Planning.API.Controllers;

/// <summary>
/// v99 — Samedis travaillés d'un agent sur une période, lus par le module Congés pour décompter un
/// samedi seulement s'il est travaillé. Lecture seule. Réponse : la règle appliquée et la liste des
/// samedis travaillés (fraction 1 = journée, 0,5 = demi-journée).
/// Accès : l'agent lui-même (même sujet ou même e-mail, comme dans Congés), ou tout profil
/// au-delà du pilote (encadrement, RH, Admin), qui pose ou modifie des congés pour d'autres.
/// </summary>
[ApiController]
[Route("api/planning/samedis-travailles")]
[Authorize]
public sealed class SamedisTravaillesController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Lire(
        [FromQuery] Guid employeId, [FromQuery] string? du, [FromQuery] string? au, CancellationToken ct)
    {
        if (employeId == Guid.Empty
            || !DateOnly.TryParseExact(du, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var debut)
            || !DateOnly.TryParseExact(au, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fin))
            return BadRequest(new { message = "employeId, du et au (aaaa-mm-jj) sont obligatoires." });
        if (fin < debut) (debut, fin) = (fin, debut);
        if (fin.DayNumber - debut.DayNumber > 400)
            return BadRequest(new { message = "Période trop longue (400 jours au plus)." });

        var agent = await db.Users.AsNoTracking()
            .Where(u => u.Guid == employeId)
            .Select(u => new
            {
                u.Id,
                u.Email,
                Role = u.Role != null ? u.Role.Name : null,
                u.SubServiceId,
                u.SaturdayWorkMode,
                u.Level,
            })
            .FirstOrDefaultAsync(ct);

        var sujet = User.GetSubjectId();
        var email = User.GetEmail();
        var soiMeme = sujet == employeId
            || (agent is not null && !string.IsNullOrWhiteSpace(email)
                && string.Equals(agent.Email?.Trim(), email.Trim(), StringComparison.OrdinalIgnoreCase));
        if (!soiMeme && KyntusRoleNames.IsPilote(User.GetAuthRole()))
            return Forbid();

        if (agent is null)
            return Ok(new { regle = "agent inconnu du Planning : aucun samedi", samedis = Array.Empty<object>() });

        var groupe = await db.SaturdayGroups.AsNoTracking()
            .Where(g => g.UserId == agent.Id)
            .Select(g => (int?)g.GroupNumber)
            .FirstOrDefaultAsync(ct);

        var r = CalendrierSamediAgent.Calculer(agent.Role, agent.SubServiceId, agent.SaturdayWorkMode, agent.Level, groupe, debut, fin);
        return Ok(new
        {
            regle = r.Regle,
            samedis = r.Samedis.Select(s => new { date = s.Samedi.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), fraction = s.Fraction }),
        });
    }
}

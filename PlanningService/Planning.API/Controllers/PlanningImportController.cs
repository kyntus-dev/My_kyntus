using Kyntus.Identity.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Planning.Application.PlanningImport;
using Planning.Infrastructure.Persistence;
using KyntusRoleNames = Kyntus.Messaging.Contracts.KyntusRoleNames;

namespace Planning.API.Controllers;

/// <summary>
/// v167 — Import d'un planning fait hors de l'application (fichier Excel de l'équipe) pour les semaines passées.
/// Admin / RH : toute l'entreprise ; chef de projet, superviseur, référent : les équipes de leur périmètre.
/// Rubrique « Générer le planning » (règle large des écritures /api/planning).
/// </summary>
[ApiController]
[Authorize]
[Route("api/planning/import-excel")]
public sealed class PlanningImportController(IPlanningImportService service, AppDbContext db) : ControllerBase
{
    /// <summary>Aperçu (<c>Appliquer = false</c>, rien n'est écrit) ou import (<c>Appliquer = true</c>).</summary>
    [HttpPost]
    [RequestSizeLimit(5_000_000)]
    public async Task<IActionResult> Importer([FromBody] PlanningImportRequest body, CancellationToken ct)
    {
        var role = User.GetAuthRole();
        var toutVoir = string.Equals(role, KyntusRoleNames.Admin, StringComparison.OrdinalIgnoreCase)
                       || string.Equals(role, KyntusRoleNames.Rh, StringComparison.OrdinalIgnoreCase);
        try
        {
            return Ok(await service.ImporterAsync(await MeAsync(ct), toutVoir, body, ct));
        }
        catch (UnauthorizedAccessException e) { return StatusCode(StatusCodes.Status403Forbidden, new { message = e.Message }); }
        catch (InvalidOperationException e) { return BadRequest(new { message = e.Message }); }
    }

    /// <summary>Identifiant Planning de la personne connectée (lien Auth, puis identifiant employé, puis e-mail).</summary>
    private async Task<int?> MeAsync(CancellationToken ct)
    {
        if (User.GetAuthUserId() is int a && a > 0)
        {
            var id = await db.Users.AsNoTracking().Where(u => u.AuthUserId == a).Select(u => (int?)u.Id).FirstOrDefaultAsync(ct);
            if (id is not null) return id;
        }
        if (User.GetSubjectId() is Guid g && g != Guid.Empty)
        {
            var id = await db.Users.AsNoTracking().Where(u => u.Guid == g).Select(u => (int?)u.Id).FirstOrDefaultAsync(ct);
            if (id is not null) return id;
        }
        var email = User.GetEmail()?.Trim().ToLower();
        return string.IsNullOrEmpty(email)
            ? null
            : await db.Users.AsNoTracking().Where(u => u.Email.ToLower() == email).Select(u => (int?)u.Id).FirstOrDefaultAsync(ct);
    }
}

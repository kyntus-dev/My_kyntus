using Kyntus.Identity.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Planning.Application.PlanningManuel;
using Planning.Infrastructure.Persistence;

namespace Planning.API.Controllers;

/// <summary>
/// v131 — Planning saisi à la main (Facturation). Lecture : l'équipe, son encadrement, Admin / RH.
/// Saisie : référent technique, superviseur et chef de projet de l'équipe, Admin / RH.
/// </summary>
[ApiController]
[Authorize]
[Route("api/planning/planning-manuel")]
public sealed class PlanningManuelController(IPlanningManuelService service, AppDbContext db) : ControllerBase
{
    [HttpGet("equipes")]
    public async Task<IActionResult> Equipes(CancellationToken ct) =>
        Ok(await service.EquipesAsync(await MeAsync(ct), User.GetAuthRole(), ct, await ModifierAccordeAsync(ct), await ModifierRetireAsync(ct)));

    /// <summary>v152 — « Planning Facturation › Modifier » (ou l'écran) retiré au rôle ou au compte.</summary>
    private async Task<bool> ModifierRetireAsync(CancellationToken ct)
    {
        var restrictions = HttpContext.RequestServices.GetService<Kyntus.Iam.IAdminRestrictionProvider>();
        var sujet = Kyntus.Iam.KyntusAdminClaims.SubjectId(User);
        return restrictions is not null && sujet is Guid s
               && (await restrictions.GetAsync(s, ct)).IsDenied("planning.facturation", "Act");
    }

    /// <summary>v152 — « Planning Facturation › Modifier » accordé au rôle ou au compte (Accès par rôle / par compte).</summary>
    private async Task<bool> ModifierAccordeAsync(CancellationToken ct)
    {
        var droits = HttpContext.RequestServices.GetService<Kyntus.Iam.IDroitsAccordesProvider>();
        return droits is not null && (await droits.GetAsync(User, ct)).Contains("planning.facturation.Act");
    }

    [HttpGet("mois")]
    public async Task<IActionResult> Mois([FromQuery] int equipe, [FromQuery] int annee, [FromQuery] int mois, CancellationToken ct)
    {
        if (annee is < 2000 or > 2100 || mois is < 1 or > 12)
            return BadRequest(new { message = "Mois invalide." });
        try
        {
            return Ok(await service.MoisAsync(await MeAsync(ct), User.GetAuthRole(), equipe, annee, mois, ct, await ModifierAccordeAsync(ct), await ModifierRetireAsync(ct)));
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (KeyNotFoundException e) { return NotFound(new { message = e.Message }); }
    }

    [HttpPut("cases")]
    public async Task<IActionResult> Saisir([FromBody] PlanningManuelSaisieRequest body, CancellationToken ct)
    {
        try
        {
            return Ok(await service.SaisirAsync(await MeAsync(ct), User.GetAuthRole(), body, ct, await ModifierAccordeAsync(ct), await ModifierRetireAsync(ct)));
        }
        catch (UnauthorizedAccessException e) { return StatusCode(StatusCodes.Status403Forbidden, new { message = e.Message }); }
        catch (KeyNotFoundException e) { return NotFound(new { message = e.Message }); }
        catch (InvalidOperationException e) { return BadRequest(new { message = e.Message }); }
    }

    /// <summary>
    /// v196 — « Envoyer par e-mail » : chaque agent reçoit son planning des semaines non terminées du mois affiché
    /// (notification, poste de travail et e-mail, comme « Envoyer les plannings »). « Enregistrer » n'envoie rien.
    /// </summary>
    [HttpPost("envoyer")]
    public async Task<IActionResult> Envoyer([FromBody] PlanningManuelEnvoiRequest body, CancellationToken ct)
    {
        if (body is null || body.Annee is < 2000 or > 2100 || body.Mois is < 1 or > 12)
            return BadRequest(new { message = "Mois invalide." });
        try
        {
            var me = await MeAsync(ct);
            var semaines = await service.SemainesAEnvoyerAsync(me, User.GetAuthRole(), body.EquipeId, body.Annee, body.Mois,
                DateOnly.FromDateTime(DateTime.Now), ct, await ModifierAccordeAsync(ct), await ModifierRetireAsync(ct));
            if (semaines.Count == 0)
                return BadRequest(new { message = "Rien à envoyer pour ce mois : semaines terminées ou planning vide." });
            var planning = HttpContext.RequestServices.GetRequiredService<Planning.Application.Abstractions.IPlanningService>();
            foreach (var s in semaines)
                await planning.EnvoyerPlanningAsync(s.PlanningId, me ?? 0);
            return Ok(semaines);
        }
        catch (UnauthorizedAccessException e) { return StatusCode(StatusCodes.Status403Forbidden, new { message = e.Message }); }
        catch (KeyNotFoundException e) { return NotFound(new { message = e.Message }); }
        catch (InvalidOperationException e) { return BadRequest(new { message = e.Message }); }
    }

    /// <summary>Identifiant Planning du lecteur (lien Auth, puis identifiant employé, puis e-mail).</summary>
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

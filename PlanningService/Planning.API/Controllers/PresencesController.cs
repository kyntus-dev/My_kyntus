using Kyntus.Iam;
using Kyntus.Identity.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Planning.Application.Presence;
using KyntusRoleNames = Kyntus.Messaging.Contracts.KyntusRoleNames;

namespace Planning.API.Controllers;

/// <summary>
/// Tableau des présences (superviseur, référent technique, chef de projet, RH, Admin).
/// Droits dans « Accès par rôle » : écran « presences » (Voir / Agir). Chaque responsable ne voit
/// et ne modifie que les agents de son périmètre ; RH et Admin voient toute l'entreprise.
/// <para>
/// v57 — L'étendue se règle depuis l'interface : si « Tableau des présences › Consulter » est
/// accordé à un rôle avec la portée <b>« Toute l'entreprise »</b>, ce rôle voit tous les agents
/// (c'est ainsi que les RP partagent Présences et Paie). Avec toute autre portée, chacun reste
/// sur son périmètre. Rien n'est codé en dur en dehors d'Admin et RH.
/// </para>
/// Route sous /api/planning/… : déjà publiée par la passerelle.
/// </summary>
[ApiController]
[Authorize]
[Route("api/planning/presences")]
public sealed class PresencesController(IPresenceService presences, IPolicyEvaluator policy) : ControllerBase
{
    private const string CapVoir = "presences.View";
    private const string CapAgir = "presences.Act";
    private const string CapEncadrementVoir = "presences.encadrement.View";
    private const string CapEncadrementAgir = "presences.encadrement.Act";

    /// <summary>Tableau du <paramref name="du"/> au <paramref name="au"/> (31 jours au plus).</summary>
    [HttpGet]
    public async Task<ActionResult<PresenceGrilleDto>> Grille([FromQuery] DateOnly? du, [FromQuery] DateOnly? au, [FromQuery] string? vue, CancellationToken ct)
    {
        if (!await PeutAsync(CapVoir, ct)) return Forbid();
        var (d, a) = PeriodeParDefaut(du, au);
        // v140 : « vue=tableau » = écran Tableau des présences (consultation étendue des chefs de projet et superviseurs).
        var result = await presences.GetGrilleAsync(await ViewerAsync(ct), d, a, await PeutAsync(CapAgir, ct), ct,
            vueTableau: string.Equals(vue, "tableau", StringComparison.OrdinalIgnoreCase));
        return result is null ? NotFound(new { message = "Compte introuvable dans le Planning." }) : Ok(result);
    }

    /// <summary>
    /// Saisie sur une journée (ou une période) : motif d'absence, retard autorisé, commentaire.
    /// Renvoie la ligne de l'agent recalculée sur la période affichée (<paramref name="du"/> → <paramref name="au"/>).
    /// </summary>
    [HttpPut("jour")]
    public async Task<ActionResult<PresenceAgentDto>> Saisir(
        [FromBody] PresenceSaisieRequest body, [FromQuery] DateOnly? du, [FromQuery] DateOnly? au, CancellationToken ct)
    {
        if (!await PeutAsync(CapAgir, ct)) return Forbid();
        var (d, a) = PeriodeParDefaut(du, au);
        try
        {
            return Ok(await presences.SaisirAsync(await ViewerAsync(ct), body, d, a, ct));
        }
        catch (PresenceRefusException ex) when (ex.HorsPerimetre)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
        catch (PresenceRefusException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>v197 — Comptes qui ne voient que leur ligne dans le tableau des présences (Admin / RH).</summary>
    [HttpGet("vue-personnelle")]
    public async Task<IActionResult> VuePersonnelle(CancellationToken ct)
    {
        if (!EstAdminOuRh()) return Forbid();
        var db = HttpContext.RequestServices.GetRequiredService<Planning.Infrastructure.Persistence.AppDbContext>();
        return Ok(await Planning.Infrastructure.Services.Presence.PresenceVuePersonnelle.ListerAsync(db, ct));
    }

    /// <summary>v197 — Active ou retire « sa ligne seulement » pour un compte (Admin / RH).</summary>
    [HttpPut("vue-personnelle")]
    public async Task<IActionResult> DefinirVuePersonnelle([FromBody] VuePersonnelleRequest body, CancellationToken ct)
    {
        if (!EstAdminOuRh()) return Forbid();
        if (string.IsNullOrWhiteSpace(body?.Email) || !body.Email.Contains('@'))
            return BadRequest(new { message = "Adresse e-mail manquante." });
        var db = HttpContext.RequestServices.GetRequiredService<Planning.Infrastructure.Persistence.AppDbContext>();
        await Planning.Infrastructure.Services.Presence.PresenceVuePersonnelle.DefinirAsync(db, body.Email, body.Actif, ct);
        return NoContent();
    }

    /// <summary>v202 — Date d'intégration en production d'un agent (automatique et saisie à la main). Admin / RH.</summary>
    [HttpGet("integration/{userGuid:guid}")]
    public async Task<IActionResult> Integration(Guid userGuid, CancellationToken ct)
    {
        if (!EstAdminOuRh()) return Forbid();
        var profil = await ProfilAsync(userGuid, ct);
        return Ok(IntegrationDto(profil));
    }

    /// <summary>
    /// v202 — Saisit (ou efface, date null) la date d'intégration en production : la paie commence ce jour-là.
    /// Aucune fiche n'est modifiée automatiquement.
    /// </summary>
    [HttpPut("integration/{userGuid:guid}")]
    public async Task<IActionResult> DefinirIntegration(Guid userGuid, [FromBody] IntegrationRequest body, CancellationToken ct)
    {
        if (!EstAdminOuRh()) return Forbid();
        var profil = await ProfilAsync(userGuid, ct);
        if (profil is null) return NotFound(new { message = "Fiche introuvable dans le Planning." });
        if (body?.Date is DateOnly date)
        {
            if (profil.EnFormation)
                return BadRequest(new { message = "Agent encore en formation : décochez « En formation » et enregistrez la fiche d'abord." });
            if (profil.FinFormationEffective() is null)
                return BadRequest(new { message = "Aucune formation connue pour cet agent." });
            if (profil.DateDebutFormation is DateOnly debut && date < debut)
                return BadRequest(new { message = $"La date d'intégration ne peut pas précéder le début de la formation ({debut:dd/MM/yyyy})." });
        }
        profil.DateIntegrationProduction = body?.Date;
        profil.UpdatedAt = DateTimeOffset.UtcNow;
        await HttpContext.RequestServices.GetRequiredService<Planning.Infrastructure.Persistence.AppDbContext>().SaveChangesAsync(ct);
        return Ok(IntegrationDto(profil));
    }

    private async Task<Planning.Domain.Entities.UserHrProfile?> ProfilAsync(Guid userGuid, CancellationToken ct)
    {
        var db = HttpContext.RequestServices.GetRequiredService<Planning.Infrastructure.Persistence.AppDbContext>();
        return await db.UserHrProfiles.FirstOrDefaultAsync(p => db.Users.Any(u => u.Id == p.UserId && u.Guid == userGuid), ct);
    }

    private static object IntegrationDto(Planning.Domain.Entities.UserHrProfile? p) => new
    {
        enFormation = p?.EnFormation ?? false,
        aEteEnFormation = p?.FinFormationEffective() is not null,
        dateAutomatique = p?.FinFormationAutomatique()?.AddDays(1),
        dateSaisie = p?.DateIntegrationProduction,
        dateEntree = p?.DateEntree ?? p?.DateEmbauche,
    };

    public sealed record IntegrationRequest(DateOnly? Date);

    public sealed record VuePersonnelleRequest(string Email, bool Actif);

    private bool EstAdminOuRh()
    {
        var role = User.GetAuthRole();
        return string.Equals(role, KyntusRoleNames.Admin, StringComparison.OrdinalIgnoreCase)
               || string.Equals(role, KyntusRoleNames.Rh, StringComparison.OrdinalIgnoreCase)
               || string.Equals(role, "SuperAdmin", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Période de paie par défaut : du 24 du mois précédent au 23 du mois.</summary>
    internal static (DateOnly Du, DateOnly Au) PeriodeParDefaut(DateOnly? du, DateOnly? au)
    {
        if (du is DateOnly d && au is DateOnly a) return (d, a);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var fin = today.Day > 23 ? new DateOnly(today.Year, today.Month, 23).AddMonths(1) : new DateOnly(today.Year, today.Month, 23);
        return (fin.AddMonths(-1).AddDays(1), fin);
    }

    private async Task<bool> PeutAsync(string action, CancellationToken ct)
    {
        var role = User.GetAuthRole() ?? KyntusRoleNames.Employee;
        var decision = await policy.EvaluateAsync(new PolicyRequest(User.GetSubjectId() ?? Guid.Empty, role, action, "platform"), ct);
        return decision.Allowed;
    }

    /// <summary>
    /// v57 — Portée « Toute l'entreprise » accordée à ce rôle dans « Accès par rôle » : la
    /// vérification porte sur une ressource nommée, que seule une portée globale peut couvrir.
    /// </summary>
    private async Task<bool> PorteeGlobaleAsync(string action, CancellationToken ct)
    {
        var role = User.GetAuthRole() ?? KyntusRoleNames.Employee;
        var decision = await policy.EvaluateAsync(
            new PolicyRequest(User.GetSubjectId() ?? Guid.Empty, role, action, "platform", "toute-l-entreprise"), ct);
        return decision.Allowed;
    }

    private async Task<PresenceViewer> ViewerAsync(CancellationToken ct)
    {
        var role = User.GetAuthRole();
        var global = string.Equals(role, KyntusRoleNames.Admin, StringComparison.OrdinalIgnoreCase)
                     || string.Equals(role, KyntusRoleNames.Rh, StringComparison.OrdinalIgnoreCase)
                     || await PorteeGlobaleAsync(CapVoir, ct);
        // v61 : rubrique « Présences des superviseurs et référents » (Consulter / Modifier), réglée dans Accès par rôle.
        // v62 : évalué aussi pour RH, Admin et portée globale (listes Superviseurs / Référents proposées).
        return new PresenceViewer(User.GetAuthUserId(), User.GetSubjectId(), User.GetEmail(), role, global,
            await PeutAsync(CapEncadrementVoir, ct),
            await PeutAsync(CapEncadrementAgir, ct));
    }
}

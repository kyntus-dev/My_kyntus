using Kyntus.Iam;
using Kyntus.Identity.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Planning.Application.Pointage;
using KyntusRoleNames = Kyntus.Messaging.Contracts.KyntusRoleNames;

namespace Planning.API.Controllers;

/// <summary>
/// Pointages ZKBio Time calculés dans My-Kyntus (lecture seule côté ZKBio Time).
/// - « Mon suivi » : tout collaborateur ;
/// - équipe : superviseur / référent technique / chef de projet (son périmètre), RH et Admin (tous) ;
/// - correspondances ID pointeuse → collaborateur et état de la synchronisation : RH et Admin.
/// Route sous /api/planning/… : déjà publiée par la passerelle.
/// </summary>
[ApiController]
[Authorize]
[Route("api/planning/pointage")]
public sealed class PointageController(
    IPointageQueryService query,
    IPointageSyncService sync) : ControllerBase
{
    [HttpGet("moi")]
    public async Task<ActionResult<PointageSuiviDto>> MonSuivi([FromQuery] DateOnly? du, [FromQuery] DateOnly? au, CancellationToken ct)
    {
        var (d, a) = Periode(du, au);
        var result = await query.GetMonSuiviAsync(Viewer(), d, a, ct);
        return result is null ? NotFound(new { message = "Compte introuvable dans le Planning." }) : Ok(result);
    }

    [HttpGet("collaborateurs/{userId:int}")]
    public async Task<ActionResult<PointageSuiviDto>> Collaborateur(
        int userId, [FromQuery] DateOnly? du, [FromQuery] DateOnly? au, CancellationToken ct)
    {
        var (d, a) = Periode(du, au);
        var result = await query.GetSuiviCollaborateurAsync(Viewer(), userId, d, a, ct);
        return result is null ? Forbid() : Ok(result);
    }

    [HttpGet("equipe")]
    public async Task<ActionResult<PointageEquipeDto>> Equipe([FromQuery] DateOnly? du, [FromQuery] DateOnly? au, CancellationToken ct)
    {
        var role = User.GetAuthRole();
        // v152 — ou « Pointages de l'équipe » accordé (Accès par rôle / par compte).
        if (!PointageRoles.PeutVoirEquipe(role) && !await Kyntus.Iam.DroitsAccordes.AccordeAsync(HttpContext, ct))
            return Forbid();
        var (d, a) = Periode(du, au);
        var result = await query.GetEquipeAsync(Viewer(), d, a, ct);
        return result is null ? NotFound(new { message = "Compte introuvable dans le Planning." }) : Ok(result);
    }

    /// <summary>Planning prévu / réalisé de l'équipe, jour par jour (31 jours au plus).</summary>
    [HttpGet("equipe/detail")]
    public async Task<ActionResult<PointageEquipeDetailDto>> EquipeDetail([FromQuery] DateOnly? du, [FromQuery] DateOnly? au, CancellationToken ct)
    {
        var role = User.GetAuthRole();
        // v152 — ou « Pointages de l'équipe » accordé (Accès par rôle / par compte).
        if (!PointageRoles.PeutVoirEquipe(role) && !await Kyntus.Iam.DroitsAccordes.AccordeAsync(HttpContext, ct))
            return Forbid();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var debutSemaine = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var result = await query.GetEquipeDetailAsync(Viewer(), du ?? debutSemaine, au ?? debutSemaine.AddDays(6), ct);
        return result is null ? NotFound(new { message = "Compte introuvable dans le Planning." }) : Ok(result);
    }

    /// <summary>Journée en cours du collaborateur connecté (heure de sortie, tableau de bord).</summary>
    [HttpGet("aujourdhui")]
    public async Task<ActionResult<PointageAujourdhuiDto>> Aujourdhui(CancellationToken ct)
    {
        var result = await query.GetAujourdhuiAsync(Viewer(), ct);
        return result is null ? NotFound(new { message = "Compte introuvable dans le Planning." }) : Ok(result);
    }

    [HttpGet("correspondances")]
    [Authorize(Roles = "Admin,RH")]
    public async Task<ActionResult<IReadOnlyList<PointageCorrespondanceDto>>> Correspondances([FromQuery] string? statut, CancellationToken ct) =>
        Ok(await query.GetCorrespondancesAsync(statut, ct));

    [HttpPut("correspondances/{empCode}")]
    [Authorize(Roles = "Admin,RH")]
    public async Task<ActionResult<PointageCorrespondanceDto>> UpdateCorrespondance(
        string empCode, [FromBody] PointageCorrespondanceUpdateRequest body, CancellationToken ct)
    {
        try
        {
            var result = await query.UpdateCorrespondanceAsync(empCode, body, Viewer(), ct);
            return result is null ? NotFound() : Ok(result);
        }
        catch (InvalidOperationException e)
        {
            return BadRequest(new { message = e.Message });
        }
    }

    [HttpPost("correspondances/valider-auto")]
    [Authorize(Roles = "Admin,RH")]
    public async Task<IActionResult> ValiderAuto(CancellationToken ct) =>
        Ok(new { validees = await query.ValiderCorrespondancesAutoAsync(Viewer(), ct) });

    [HttpGet("etat")]
    [Authorize(Roles = "Admin,RH")]
    public async Task<ActionResult<PointageEtatDto>> Etat(CancellationToken ct) =>
        Ok(await query.GetEtatAsync(ct));

    /// <summary>Synchronisation immédiate (Admin), sans attendre le prochain tour.</summary>
    [HttpPost("synchroniser")]
    [Authorize(Roles = KyntusRoleNames.Admin)]
    public async Task<IActionResult> Synchroniser(CancellationToken ct)
    {
        try
        {
            return Ok(new { ajoutes = await sync.SynchroniserAsync(ct) });
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { message = $"ZKBio Time injoignable : {e.Message}" });
        }
    }

    /// <summary>
    /// Production mémorisée pour « Heure de sortie » : « 0840 » (08h40, 07h40 le vendredi), « 0740 » ou null.
    /// Réservé aux comptes ayant accès à « Heure de sortie ».
    /// </summary>
    /// <summary>v42 : choix de production faits jour par jour (solde des heures depuis le 24).</summary>
    [HttpGet("heure-sortie/choix")]
    public async Task<ActionResult<IReadOnlyList<ChoixProductionJourDto>>> MesChoixProduction([FromQuery] DateOnly? au, CancellationToken ct) =>
        Ok(await query.GetMesChoixProductionAsync(Viewer(), au ?? DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1), ct));

    /// <summary>v45 : choix d'une journée (correction d'un jour passé depuis le 24, ou aujourd'hui).</summary>
    [HttpPut("heure-sortie/choix/{jour}")]
    public async Task<IActionResult> ChoixProductionJour(DateOnly jour, [FromBody] ChoixProductionRequest body, CancellationToken ct)
    {
        try
        {
            return await query.EnregistrerChoixProductionJourAsync(Viewer(), jour, body.Choix, ct)
                ? Ok(new { jour, choix = body.Choix })
                : StatusCode(StatusCodes.Status403Forbidden, new { message = "« Heure de sortie » n'est pas ouvert à votre compte." });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
    }

    [HttpPut("heure-sortie/choix")]
    public async Task<IActionResult> ChoixProduction([FromBody] ChoixProductionRequest body, CancellationToken ct)
    {
        try
        {
            return await query.EnregistrerChoixProductionAsync(Viewer(), body.Choix, ct)
                ? Ok(new { choix = body.Choix })
                : StatusCode(StatusCodes.Status403Forbidden, new { message = "« Heure de sortie » n'est pas ouvert à votre compte." });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            // v43 : journée à 07h40 déjà prise cette semaine.
            return Conflict(new { message = ex.Message });
        }
    }

    private PointageViewer Viewer() =>
        new(User.GetAuthUserId(), User.GetSubjectId(), User.GetEmail(), User.GetAuthRole(), KyntusAdminClaims.IsSuperAdmin(User));

    /// <summary>Par défaut : du 1er du mois au jour même.</summary>
    private static (DateOnly Du, DateOnly Au) Periode(DateOnly? du, DateOnly? au)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var fin = au ?? today;
        var debut = du ?? new DateOnly(fin.Year, fin.Month, 1);
        return (debut, fin);
    }
}

/// <summary>Rôles autorisés à consulter les pointages d'une équipe.</summary>
public static class PointageRoles
{
    public static bool PeutVoirEquipe(string? role) =>
        string.Equals(role, KyntusRoleNames.Admin, StringComparison.OrdinalIgnoreCase)
        || string.Equals(role, KyntusRoleNames.Rh, StringComparison.OrdinalIgnoreCase)
        || Kyntus.Messaging.Contracts.KyntusRoleNames.IsSuperviseur(role)
        || Kyntus.Messaging.Contracts.KyntusRoleNames.IsReferentTechnique(role)
        || Kyntus.Messaging.Contracts.KyntusRoleNames.IsChefDeProjet(role)
        || Kyntus.Messaging.Contracts.KyntusRoleNames.IsSupportManager(role);
}

using System.Globalization;
using Kyntus.Iam;
using Kyntus.Identity.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Planning.Infrastructure.Persistence;
using Planning.Infrastructure.Services.Encadrement;

namespace Planning.API.Controllers;

/// <summary>
/// v100 — Planning de l'encadrement (RP, superviseurs, référents techniques, formateurs, qualiticiens),
/// un par pôle. Droits lus dans « Accès par rôle / par compte » (écran « planning-encadrement ») :
/// Voir = consulter les semaines publiées de ses pôles, Agir = générer, corriger, publier,
/// Configurer = horaires, minimums et membres du pôle.
/// </summary>
[ApiController]
[Authorize]
[Route("api/planning/encadrement")]
public sealed class PlanningEncadrementController(
    PlanningEncadrementService service,
    IPolicyEvaluator policy,
    AppDbContext db) : ControllerBase
{
    public sealed record DroitsEncadrement(bool Voir, bool Agir, bool Configurer);

    public sealed record PolesReponse(IReadOnlyList<PoleEncadrementDto> Poles, bool PeutModifier, bool PeutConfigurer);

    public sealed record SemaineRequest(int PoleId, string Lundi);

    [HttpGet("poles")]
    public async Task<IActionResult> Poles(CancellationToken ct)
    {
        var d = await DroitsAsync(ct);
        if (!d.Voir) return Forbid();
        // v102 : un seul planning managérial commun (plus de choix de pôle).
        var commun = new PoleEncadrementDto(PlanningEncadrementService.Commun, "Planning managérial", null, "Planning managérial");
        return Ok(new PolesReponse([commun], d.Agir, d.Configurer));
    }

    [HttpGet("semaine")]
    public async Task<IActionResult> Semaine([FromQuery] int pole, [FromQuery] DateOnly? lundi, CancellationToken ct)
    {
        var d = await DroitsAsync(ct);
        if (!d.Voir || !await PoleVisibleAsync(pole, ct)) return Forbid();
        var jour = lundi ?? DateOnly.FromDateTime(DateTime.UtcNow);
        return await Essayer(async () => Ok(await service.SemaineAsync(pole, jour, d.Agir, ct)));
    }

    [HttpPost("generer")]
    public async Task<IActionResult> Generer([FromBody] SemaineRequest body, CancellationToken ct)
    {
        var d = await DroitsAsync(ct);
        if (!d.Agir || !await PoleVisibleAsync(body.PoleId, ct)) return Forbid();
        return await Essayer(async () => Ok(await service.GenererAsync(body.PoleId, Lundi(body.Lundi), await MeAsync(ct), ct)));
    }

    [HttpPut("case")]
    public async Task<IActionResult> Case([FromBody] CaseEncadrementRequest body, CancellationToken ct)
    {
        var d = await DroitsAsync(ct);
        if (!d.Agir || !await PoleVisibleAsync(body.PoleId, ct)) return Forbid();
        return await Essayer(async () => { await service.ModifierCaseAsync(body, await MeAsync(ct), ct); return NoContent(); });
    }

    [HttpPost("publier")]
    public Task<IActionResult> Publier([FromBody] SemaineRequest body, CancellationToken ct) => Publication(body, true, ct);

    [HttpPost("depublier")]
    public Task<IActionResult> Depublier([FromBody] SemaineRequest body, CancellationToken ct) => Publication(body, false, ct);

    [HttpGet("config")]
    public async Task<IActionResult> Config([FromQuery] int pole, CancellationToken ct)
    {
        var d = await DroitsAsync(ct);
        if (!d.Voir || !await PoleVisibleAsync(pole, ct)) return Forbid();
        return await Essayer(async () => Ok(await service.ConfigAsync(pole, ct)));
    }

    [HttpPut("horaires")]
    public async Task<IActionResult> Horaires([FromQuery] int pole, [FromBody] List<HoraireEncadrementDto> body, CancellationToken ct)
    {
        var d = await DroitsAsync(ct);
        if (!d.Configurer || !await PoleVisibleAsync(pole, ct)) return Forbid();
        return await Essayer(async () => { await service.EnregistrerHorairesAsync(pole, body ?? [], ct); return Ok(await service.ConfigAsync(pole, ct)); });
    }

    [HttpGet("candidats")]
    public async Task<IActionResult> Candidats([FromQuery] int pole, CancellationToken ct)
    {
        var d = await DroitsAsync(ct);
        if (!d.Configurer || !await PoleVisibleAsync(pole, ct)) return Forbid();
        return await Essayer(async () => Ok(await service.CandidatsAsync(pole, ct)));
    }

    [HttpPut("membres")]
    public async Task<IActionResult> Membres([FromQuery] int pole, [FromBody] List<MembreEncadrementDto> body, CancellationToken ct)
    {
        var d = await DroitsAsync(ct);
        if (!d.Configurer || !await PoleVisibleAsync(pole, ct)) return Forbid();
        return await Essayer(async () =>
        {
            await service.EnregistrerMembresAsync(pole, body ?? [], await MeAsync(ct), ct);
            return Ok(await service.ConfigAsync(pole, ct));
        });
    }

    // ───────────── Interne ─────────────

    private async Task<IActionResult> Publication(SemaineRequest body, bool publier, CancellationToken ct)
    {
        var d = await DroitsAsync(ct);
        if (!d.Agir || !await PoleVisibleAsync(body.PoleId, ct)) return Forbid();
        return await Essayer(async () =>
        {
            await service.PublierAsync(body.PoleId, Lundi(body.Lundi), publier, await MeAsync(ct), ct);
            return Ok(await service.SemaineAsync(body.PoleId, Lundi(body.Lundi), true, ct));
        });
    }

    private async Task<IActionResult> Essayer(Func<Task<IActionResult>> action)
    {
        try
        {
            return await action();
        }
        catch (EncadrementException e)
        {
            return BadRequest(new { message = e.Message });
        }
    }

    private static DateOnly Lundi(string? texte) =>
        DateOnly.TryParseExact(texte, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? EncadrementRegles.LundiDe(d)
            : throw new EncadrementException("Semaine au format aaaa-mm-jj.");

    private string Role => User.GetAuthRole() ?? "Employee";

    /// <summary>v102 — Seul le planning commun est ouvert : les anciens plannings par pôle restent en base, inutilisés.</summary>
    private Task<bool> PoleVisibleAsync(int pole, CancellationToken ct) => Task.FromResult(pole == PlanningEncadrementService.Commun);

    private DroitsEncadrement? _droits;

    private async Task<DroitsEncadrement> DroitsAsync(CancellationToken ct)
    {
        if (_droits is not null) return _droits;
        var subject = User.GetSubjectId() ?? Guid.Empty;
        async Task<bool> A(string verbe) =>
            (await policy.EvaluateAsync(new PolicyRequest(subject, Role, $"planning-encadrement.{verbe}", "platform"), ct)).Allowed;
        var configurer = await A("Configure");
        var agir = await A("Act");
        var voir = configurer || agir || await A("View");
        return _droits = new DroitsEncadrement(voir, agir, configurer);
    }

    private int? _moi;
    private bool _moiLu;

    /// <summary>Identifiant Planning du lecteur (lien Auth, puis identifiant employé, puis e-mail).</summary>
    private async Task<int?> MeAsync(CancellationToken ct)
    {
        if (_moiLu) return _moi;
        _moiLu = true;
        if (User.GetAuthUserId() is int a && a > 0)
        {
            _moi = await db.Users.AsNoTracking().Where(u => u.AuthUserId == a).Select(u => (int?)u.Id).FirstOrDefaultAsync(ct);
            if (_moi is not null) return _moi;
        }
        if (User.GetSubjectId() is Guid g && g != Guid.Empty)
        {
            _moi = await db.Users.AsNoTracking().Where(u => u.Guid == g).Select(u => (int?)u.Id).FirstOrDefaultAsync(ct);
            if (_moi is not null) return _moi;
        }
        var email = User.GetEmail()?.Trim().ToLower();
        _moi = string.IsNullOrEmpty(email)
            ? null
            : await db.Users.AsNoTracking().Where(u => u.Email.ToLower() == email).Select(u => (int?)u.Id).FirstOrDefaultAsync(ct);
        return _moi;
    }
}

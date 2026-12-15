using System.Globalization;
using Kyntus.Iam;
using Kyntus.Identity.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Planning.Infrastructure.Persistence;
using Planning.Infrastructure.Services.Encadrement;
using KyntusRoleNames = Kyntus.Messaging.Contracts.KyntusRoleNames;

namespace Planning.API.Controllers;

/// <summary>
/// v100 — Planning de l'encadrement. v116 : trois plannings (Encadrement, Formation, Qualité). L'accès à la
/// page suit « Accès par rôle / par compte » (écran « planning-encadrement › Consulter ») ; ce que chacun voit
/// et corrige suit les règles de <see cref="DroitsManagerial"/> (périmètre, catégorie de la ligne,
/// responsables Formation / Qualité). Un droit retiré explicitement reste bloqué à l'entrée de l'API.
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

    /// <summary>
    /// v116 — Plannings visibles (Encadrement, Formation, Qualité). <see cref="PeutModifier"/> /
    /// <see cref="PeutConfigurer"/> : vrais si le lecteur gère au moins un de ces plannings (le détail par
    /// planning et par ligne vient avec la semaine). <see cref="PeutDesignerResponsables"/> : peut créer une équipe
    /// (v149 : Admin, RP, superviseur ; renommer / supprimer / responsables : selon l'équipe, PeutConfigurer de la semaine).
    /// </summary>
    public sealed record PolesReponse(IReadOnlyList<PoleEncadrementDto> Poles, bool PeutModifier, bool PeutConfigurer, bool PeutDesignerResponsables = false);

    public sealed record SemaineRequest(int PoleId, string Lundi);

    public sealed record ResponsablesRequest(List<int> UserIds);

    [HttpGet("poles")]
    public async Task<IActionResult> Poles(CancellationToken ct)
    {
        var d = await DroitsAsync(ct);
        if (!d.Voir) return Forbid();
        var l = await LecteurAsync(ct);
        var plannings = await service.PlanningsVisiblesAsync(l, ct);
        return Ok(new PolesReponse(
            plannings,
            plannings.Any(p => DroitsManagerial.Genere(l, p.Id)),
            plannings.Any(p => DroitsManagerial.Configure(l, p.Id)),
            // v149 : « + Nouvelle équipe » : Admin, RP et superviseurs.
            DroitsManagerial.CreeEquipe(l)));
    }

    // ───────────── v147 : équipes managériales (Admin) ─────────────

    [HttpPost("equipes")]
    public async Task<IActionResult> CreerEquipe([FromBody] EquipeEncadrementRequest body, CancellationToken ct)
    {
        var d = await DroitsAsync(ct);
        if (!d.Voir) return Forbid();
        return await Essayer(async () => Ok(await service.CreerEquipeAsync(body?.Nom, await LecteurAsync(ct), await MeAsync(ct), ct)));
    }

    [HttpPut("equipes/{numero:int}")]
    public async Task<IActionResult> RenommerEquipe(int numero, [FromBody] EquipeEncadrementRequest body, CancellationToken ct)
    {
        var d = await DroitsAsync(ct);
        if (!d.Voir || !DroitsManagerial.EstEquipe(numero)) return Forbid();
        return await Essayer(async () => { await service.RenommerEquipeAsync(numero, body?.Nom, await LecteurAsync(ct), ct); return NoContent(); });
    }

    [HttpDelete("equipes/{numero:int}")]
    public async Task<IActionResult> SupprimerEquipe(int numero, CancellationToken ct)
    {
        var d = await DroitsAsync(ct);
        if (!d.Voir || !DroitsManagerial.EstEquipe(numero)) return Forbid();
        return await Essayer(async () => { await service.SupprimerEquipeAsync(numero, await LecteurAsync(ct), ct); return NoContent(); });
    }

    [HttpGet("semaine")]
    public async Task<IActionResult> Semaine([FromQuery] int pole, [FromQuery] DateOnly? lundi, CancellationToken ct)
    {
        var d = await DroitsAsync(ct);
        if (!d.Voir || !PoleVisible(pole)) return Forbid();
        var jour = lundi ?? DateOnly.FromDateTime(DateTime.UtcNow);
        return await Essayer(async () => Ok(await service.SemaineAsync(pole, jour, await LecteurAsync(ct), ct)));
    }

    [HttpPost("generer")]
    public async Task<IActionResult> Generer([FromBody] SemaineRequest body, CancellationToken ct)
    {
        var d = await DroitsAsync(ct);
        if (!d.Voir || !PoleVisible(body.PoleId)) return Forbid();
        return await Essayer(async () => Ok(await service.GenererAsync(body.PoleId, Lundi(body.Lundi), await LecteurAsync(ct), await MeAsync(ct), ct)));
    }

    [HttpPut("case")]
    public async Task<IActionResult> Case([FromBody] CaseEncadrementRequest body, CancellationToken ct)
    {
        var d = await DroitsAsync(ct);
        if (!d.Voir || !PoleVisible(body.PoleId)) return Forbid();
        return await Essayer(async () => { await service.ModifierCaseAsync(body, await LecteurAsync(ct), await MeAsync(ct), ct); return NoContent(); });
    }

    [HttpPost("publier")]
    public Task<IActionResult> Publier([FromBody] SemaineRequest body, CancellationToken ct) => Publication(body, true, ct);

    [HttpPost("depublier")]
    public Task<IActionResult> Depublier([FromBody] SemaineRequest body, CancellationToken ct) => Publication(body, false, ct);

    [HttpGet("config")]
    public async Task<IActionResult> Config([FromQuery] int pole, CancellationToken ct)
    {
        var d = await DroitsAsync(ct);
        if (!d.Voir || !PoleVisible(pole)) return Forbid();
        return await Essayer(async () => Ok(await service.ConfigAsync(pole, await LecteurAsync(ct), ct)));
    }

    [HttpPut("horaires")]
    public async Task<IActionResult> Horaires([FromQuery] int pole, [FromBody] List<HoraireEncadrementDto> body, CancellationToken ct)
    {
        var d = await DroitsAsync(ct);
        if (!d.Voir || !PoleVisible(pole)) return Forbid();
        return await Essayer(async () => { await service.EnregistrerHorairesAsync(pole, body ?? [], await LecteurAsync(ct), ct); return Ok(await service.ConfigAsync(pole, ct)); });
    }

    [HttpGet("candidats")]
    public async Task<IActionResult> Candidats([FromQuery] int pole, CancellationToken ct)
    {
        var d = await DroitsAsync(ct);
        if (!d.Voir || !PoleVisible(pole)) return Forbid();
        return await Essayer(async () => Ok(await service.CandidatsAsync(pole, await LecteurAsync(ct), ct)));
    }

    [HttpPut("membres")]
    public async Task<IActionResult> Membres([FromQuery] int pole, [FromBody] List<MembreEncadrementDto> body, CancellationToken ct)
    {
        var d = await DroitsAsync(ct);
        if (!d.Voir || !PoleVisible(pole)) return Forbid();
        return await Essayer(async () =>
        {
            await service.EnregistrerMembresAsync(pole, body ?? [], await LecteurAsync(ct), await MeAsync(ct), ct);
            return Ok(await service.ConfigAsync(pole, ct));
        });
    }

    /// <summary>v116 — Responsables (superviseurs) des plannings Formation / Qualité.</summary>
    [HttpGet("responsables")]
    public async Task<IActionResult> Responsables([FromQuery] int pole, CancellationToken ct)
    {
        var d = await DroitsAsync(ct);
        if (!d.Voir || !PoleVisible(pole)) return Forbid();
        return await Essayer(async () => Ok(await service.ResponsablesAsync(pole, await LecteurAsync(ct), ct)));
    }

    [HttpPut("responsables")]
    public async Task<IActionResult> EnregistrerResponsables([FromQuery] int pole, [FromBody] ResponsablesRequest body, CancellationToken ct)
    {
        var d = await DroitsAsync(ct);
        if (!d.Voir || !PoleVisible(pole)) return Forbid();
        return await Essayer(async () => Ok(await service.EnregistrerResponsablesAsync(pole, body?.UserIds ?? [], await LecteurAsync(ct), await MeAsync(ct), ct)));
    }

    // ───────────── Interne ─────────────

    private async Task<IActionResult> Publication(SemaineRequest body, bool publier, CancellationToken ct)
    {
        var d = await DroitsAsync(ct);
        if (!d.Voir || !PoleVisible(body.PoleId)) return Forbid();
        return await Essayer(async () =>
        {
            var l = await LecteurAsync(ct);
            var envoyes = await service.PublierAsync(body.PoleId, Lundi(body.Lundi), publier, l, await MeAsync(ct), ct);
            var semaine = await service.SemaineAsync(body.PoleId, Lundi(body.Lundi), l, ct);
            return Ok(publier ? semaine with { EmailsEnvoyes = envoyes } : semaine);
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
        catch (EncadrementInterditException e)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = e.Message });
        }
    }

    private static DateOnly Lundi(string? texte) =>
        DateOnly.TryParseExact(texte, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? EncadrementRegles.LundiDe(d)
            : throw new EncadrementException("Semaine au format aaaa-mm-jj.");

    private string Role => User.GetAuthRole() ?? KyntusRoleNames.Employee;

    /// <summary>
    /// v102 — Seul le planning commun était ouvert ; v116 : les plannings Encadrement, Formation et Qualité
    /// (les anciens plannings par pôle restent en base, inutilisés). Qui voit quoi : <see cref="DroitsManagerial"/>.
    /// </summary>
    private static bool PoleVisible(int pole) => DroitsManagerial.EstPlanning(pole);

    /// <summary>Rôles qui voient tous les plannings managériaux et toutes leurs lignes.</summary>
    private static readonly string[] RolesGlobaux = [KyntusRoleNames.Admin, KyntusRoleNames.Rh, KyntusRoleNames.Audit];

    private DroitsManagerial.Lecteur? _lecteur;

    /// <summary>
    /// v116 — Lecteur : rôle, périmètre (Organisation RH), plannings dont il est responsable ou membre. Vue
    /// globale : Admin, RH, Audit, ou « Voir les périmètres des autres encadrants » accordé.
    /// </summary>
    private async Task<DroitsManagerial.Lecteur> LecteurAsync(CancellationToken ct)
    {
        if (_lecteur is not null) return _lecteur;
        var global = RolesGlobaux.Any(r => string.Equals(r, Role, StringComparison.OrdinalIgnoreCase))
            || (await policy.EvaluateAsync(new PolicyRequest(User.GetSubjectId() ?? Guid.Empty, Role, "perimetre.global.View", "platform"), ct)).Allowed;
        return _lecteur = await service.LecteurAsync(await MeAsync(ct), Role, global, ct);
    }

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

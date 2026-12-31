using Conge.Application.Abstractions;
using Conge.Application.Commands.AnnulerConge;
using Conge.Application.Commands.ChangerStatutConge;
using Conge.Application.Commands.ConfigConge;
using Conge.Application.Commands.DemanderConge;
using Conge.Application.Commands.ModifierConge;
using Conge.Application.Commands.RefuserConge;
using Conge.Application.Commands.ValiderConge;
using Conge.Application.Queries.GetCongesCellule;
using Conge.Application.Queries.GetCongesEquipe;
using Conge.Application.Queries.GetDemandesByEmploye;
using Conge.Application.Queries.GetDemandesByManager;
using Conge.Application.Queries.GetHistorique;
using Conge.Application.Queries.GetHistoriqueRh;
using Conge.Application.Queries.GetPendingCongesRhCount;
using Conge.Application.Queries.GetSoldeByEmploye;
using Conge.Application.Services;
using Conge.Domain.Enums;
using Conge.Domain.Interfaces;
using Kyntus.Iam;
using Kyntus.Identity.Jwt;
using Kyntus.Messaging.Contracts;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Conge.API.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class CongesController : ControllerBase
{
    private readonly IMediator _mediator;
    private readonly IDemandeCongeRepository _demandeRepo;
    private readonly IEmployeSnapshotRepository _employeRepo;
    private readonly IEmployeSnapshotEnsure _ensure;
    private readonly IRebacClient? _rebac;
    private readonly IPolicyEvaluator _policy;

    public CongesController(
        IMediator mediator,
        IDemandeCongeRepository demandeRepo,
        IEmployeSnapshotRepository employeRepo,
        IEmployeSnapshotEnsure ensure,
        IPolicyEvaluator policy,
        IRebacClient? rebac = null)
    {
        _mediator = mediator;
        _demandeRepo = demandeRepo;
        _employeRepo = employeRepo;
        _ensure = ensure;
        _policy = policy;
        _rebac = rebac;
    }

    // ── Demandes ─────────────────────────────────────────────────────────────

    /// <summary>POST /api/conges — Soumettre une demande de congé</summary>
    [HttpPost]
    public async Task<IActionResult> DemanderConge([FromBody] DemanderCongeCommand command, CancellationToken ct)
    {
        var access = await ResolveEmployeAccessAsync(command.EmployeId, ct);
        if (access.Error is not null)
            return access.Error;

        var employeId = access.CanonicalId;
        var id = await _mediator.Send(command with { EmployeId = employeId }, ct);

        // v197 — Exception « valide lui-même ses congés » : sa propre demande est validée dès l'envoi (pas d'attente).
        var auto = false;
        if (RequireActorId() is Guid acteur)
        {
            try { auto = await ValiderSaPropreDemandeAsync(id, acteur, "Validé directement (exception : valide lui-même ses congés).", ct) is not null; }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                // La demande reste en attente : elle se valide comme avant dans « Valider les congés ».
                HttpContext.RequestServices.GetService<ILogger<CongesController>>()?.LogWarning(ex, "v197 : validation directe de la demande {Id} impossible.", id);
            }
        }
        return CreatedAtAction(nameof(GetDemandesByEmploye), new { employeId }, new { id, valideeDirectement = auto });
    }

    /// <summary>GET /api/conges/employe/{employeId} — Consulter ses congés</summary>
    [HttpGet("employe/{employeId:guid}")]
    public async Task<IActionResult> GetDemandesByEmploye(
        Guid employeId,
        [FromQuery] StatutDemande? statut,
        CancellationToken ct)
    {
        var access = await ResolveEmployeAccessAsync(employeId, ct);
        if (access.Error is not null)
            return access.Error;
        employeId = access.CanonicalId;

        var result = await _mediator.Send(new GetDemandesByEmployeQuery(employeId, statut), ct);
        return Ok(result);
    }

    /// <summary>GET /api/conges/manager/{managerId} — File validation (superviseur ou RH)</summary>
    [HttpGet("manager/{managerId:guid}")]
    public async Task<IActionResult> GetDemandesByManager(Guid managerId, CancellationToken ct)
    {
        var actorId = RequireActorId();
        if (actorId is null)
            return Unauthorized(new { message = "Sujet JWT manquant." });

        // Chacun ne consulte que sa propre file (RH / Admin : toutes).
        if (!IsPrivilegedHrOrAdmin() && actorId.Value != managerId)
        {
            var email = User.GetEmail();
            var actorSnap = await _employeRepo.GetByEmployeIdOrEmailAsync(actorId.Value, email, ct);
            var managerSnap = await _employeRepo.GetByEmployeIdAsync(managerId, ct);
            var isSelf = actorSnap?.EmployeId == managerId
                || (managerSnap is not null && !string.IsNullOrWhiteSpace(email)
                    && string.Equals(managerSnap.Email, email, StringComparison.OrdinalIgnoreCase));
            if (!isSelf)
                return Forbid();
        }

        // v166 : Admin → toutes les demandes ; RH → file RH ; sinon le périmètre du responsable (rôle lu dans le jeton).
        // v191 : « Valider les congés › Valider » au périmètre « Toute l'entreprise » (hors RH, qui garde sa file) :
        // toutes les demandes, comme l'Admin.
        var toutVoir = IsAdmin() || (!IsRh() && await ValideToutesLesDemandesAsync(ct));
        var result = await _mediator.Send(new GetDemandesByManagerQuery(managerId, ToutVoir: toutVoir, EstRh: IsRh()), ct);
        return Ok(result);
    }

    /// <summary>
    /// GET /api/conges/equipe?annee=2026 — Congés de l'équipe du responsable connecté :
    /// superviseur (ses cellules), référent technique (ses services), chef de projet (ses pôles),
    /// d'après l'organisation RH ; RH et Admin voient toute l'entreprise.
    /// </summary>
    [HttpGet("equipe")]
    public async Task<IActionResult> GetCongesEquipe([FromQuery] int? annee, CancellationToken ct, [FromQuery] bool validation = false)
    {
        var actorId = RequireActorId();
        if (actorId is null)
            return Unauthorized(new { message = "Sujet JWT manquant." });
        var year = annee is >= 2000 and <= 2100 ? annee.Value : DateTime.UtcNow.Year;

        if (IsPrivilegedHrOrAdmin())
            return Ok(await _mediator.Send(new GetCongesEquipeQuery(year, null, "Toute l'entreprise"), ct));
        // v191 : « Congés de l'équipe » au périmètre « Toute l'entreprise » (rôle ou compte) : tout le monde.
        // v215 : appelée par « Valider les congés », la liste suit le périmètre de la validation.
        if (validation ? await ValideToutesLesDemandesAsync(ct) : await PorteeEntrepriseAsync("conges.equipe.View", ct))
            return Ok(await _mediator.Send(new GetCongesEquipeQuery(year, null, "Toute l'entreprise"), ct));

        var role = User.GetAuthRole();
        // v118 : un rôle à qui « Congés de l'équipe » ou « Valider les congés » est accordé (Accès par rôle /
        // par compte) ouvre aussi la liste de son équipe (périmètre Organisation RH).
        if (!KyntusRoleNames.IsSuperviseur(role)
            && !KyntusRoleNames.IsReferentTechnique(role)
            && !KyntusRoleNames.IsChefDeProjet(role)
            && !KyntusRoleNames.IsSupportManager(role)
            && !await DroitAccordeAsync("conges.equipe.View", ct)
            && !await DroitAccordeAsync("conges.validation.Validate", ct))
            return Forbid();
        if (_rebac is null)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = "Organisation RH indisponible." });

        var actorSnap = await _employeRepo.GetByEmployeIdOrEmailAsync(actorId.Value, User.GetEmail(), ct);
        var employeeId = actorSnap?.EmployeId ?? actorId.Value;
        IReadOnlyList<Guid> team;
        try
        {
            team = validation
                ? await _rebac.GetManagedEmployeeIdsCongesAsync(employeeId, ct)
                : await _rebac.GetManagedEmployeeIdsAsync(employeeId, ct);
        }
        catch
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                message = "Organisation RH temporairement indisponible.",
            });
        }

        return Ok(await _mediator.Send(
            new GetCongesEquipeQuery(year, team, $"Votre équipe ({team.Count} collaborateur(s))"),
            ct));
    }

    /// <summary>
    /// GET /api/conges/historique — Historique des congés par année.
    /// v67 : n'est plus réservé à Admin / RH. Tout compte à qui « Historique des congés » est accordé
    /// (par rôle ou par compte) l'ouvre réellement : toute l'entreprise pour Admin, RH et le périmètre
    /// « Toute l'entreprise » ; sinon les collaborateurs de son équipe (organisation RH).
    /// </summary>
    [HttpGet("historique")]
    public async Task<IActionResult> GetHistoriqueRh(
        [FromQuery] int annee,
        CancellationToken ct)
    {
        if (annee < 2000 || annee > 2100)
            return BadRequest(new { message = "Année invalide." });

        var perimetre = await PerimetreCongesAsync("conges.history.View", ct);
        if (perimetre.Error is not null)
            return perimetre.Error;

        var result = await _mediator.Send(new GetHistoriqueRhQuery(annee, perimetre.EmployeIds), ct);
        return Ok(result);
    }

    /// <summary>Résultat du contrôle d'un droit Congés à périmètre (historique, modification).</summary>
    private readonly record struct PerimetreConges(IActionResult? Error, IReadOnlyCollection<Guid>? EmployeIds);

    /// <summary>
    /// v67 — Droit « écran.Verbe » du compte et périmètre des données : null = toute l'entreprise
    /// (Admin, RH, ou droit accordé au périmètre « Toute l'entreprise ») ; sinon l'équipe gérée.
    /// Le droit est relu à chaque appel : un retrait s'applique aussitôt.
    /// </summary>
    private async Task<PerimetreConges> PerimetreCongesAsync(string action, CancellationToken ct)
    {
        var actorId = RequireActorId();
        if (actorId is null)
            return new(Unauthorized(new { message = "Sujet JWT manquant." }), null);
        var role = User.GetAuthRole() ?? "";
        var accorde = await _policy.EvaluateAsync(new PolicyRequest(actorId.Value, role, action, "platform"), ct);
        if (!accorde.Allowed)
            return new(StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Ce droit n'est pas ouvert à votre compte.",
            }), null);

        if (IsPrivilegedHrOrAdmin())
            return new(null, null);

        // Périmètre « Toute l'entreprise » : le droit vaut pour n'importe quel collaborateur
        // (un identifiant quelconque n'est accordé que par ce périmètre).
        var global = await _policy.EvaluateAsync(
            new PolicyRequest(actorId.Value, role, action, "employee", Guid.NewGuid().ToString()), ct);
        if (global.Allowed)
            return new(null, null);

        if (_rebac is null)
            return new(StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = "Organisation RH indisponible." }), null);
        try
        {
            var actorSnap = await _employeRepo.GetByEmployeIdOrEmailAsync(actorId.Value, User.GetEmail(), ct);
            var employeeId = actorSnap?.EmployeId ?? actorId.Value;
            var equipe = await _rebac.GetManagedEmployeeIdsAsync(employeeId, ct);
            return new(null, equipe);
        }
        catch
        {
            return new(StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                message = "Organisation RH temporairement indisponible.",
            }), null);
        }
    }

    /// <summary>GET /api/conges/rh/pending-count — Demandes RH en attente (dashboard)</summary>
    [HttpGet("rh/pending-count")]
    public async Task<IActionResult> GetPendingRhCount(CancellationToken ct)
    {
        // v191 : comme l'étape RH (Admin, RH ou validation à « Toute l'entreprise »).
        if (!await PeutEtapeRhAsync(ct))
            return Forbid();
        var count = await _mediator.Send(new GetPendingCongesRhCountQuery(), ct);
        return Ok(new { count });
    }

    /// <summary>GET /api/conges/employe/{employeId}/historique — Historique par année</summary>
    [HttpGet("employe/{employeId:guid}/historique")]
    public async Task<IActionResult> GetHistorique(
        Guid employeId,
        [FromQuery] int annee,
        CancellationToken ct)
    {
        var access = await ResolveEmployeAccessAsync(employeId, ct);
        if (access.Error is not null)
            return access.Error;
        employeId = access.CanonicalId;

        var result = await _mediator.Send(new GetHistoriqueQuery(employeId, annee), ct);
        return Ok(result);
    }

    /// <summary>GET /api/conges/disponibilite — Contrôle période interdite + quota avant demande</summary>
    [HttpGet("disponibilite")]
    public async Task<IActionResult> GetDisponibilite(
        [FromQuery] Guid employeId,
        [FromQuery] DateTime debut,
        [FromQuery] DateTime fin,
        CancellationToken ct)
    {
        var access = await ResolveEmployeAccessAsync(employeId, ct);
        if (access.Error is not null)
            return access.Error;
        employeId = access.CanonicalId;

        var result = await _mediator.Send(new GetDisponibiliteCongeQuery(employeId, debut, fin), ct);
        return Ok(result);
    }

    /// <summary>
    /// GET /api/conges/disponibilite/mois — Occupation du mois (absents par jour, jours
    /// saturés par le quota, mois interdits) pour griser le calendrier de demande.
    /// </summary>
    [HttpGet("disponibilite/mois")]
    public async Task<IActionResult> GetDisponibiliteMois(
        [FromQuery] Guid employeId,
        [FromQuery] int annee,
        [FromQuery] int mois,
        CancellationToken ct)
    {
        if (annee is < 2000 or > 2100 || mois is < 1 or > 12)
            return BadRequest(new { message = "Année ou mois invalide." });

        var access = await ResolveEmployeAccessAsync(employeId, ct);
        if (access.Error is not null)
            return access.Error;

        return Ok(await _mediator.Send(
            new GetDisponibiliteMoisQuery(access.CanonicalId, annee, mois), ct));
    }

    /// <summary>
    /// GET /api/conges/ma-cellule — Absences des collègues de sa propre cellule
    /// (nom, dates, statut), pour éviter les chevauchements. Accessible à tous.
    /// </summary>
    [HttpGet("ma-cellule")]
    public async Task<IActionResult> GetCongesMaCellule([FromQuery] int? annee, CancellationToken ct)
    {
        var access = await ResolveEmployeAccessAsync(Guid.Empty, ct);
        if (access.Error is not null)
            return access.Error;

        var year = annee is >= 2000 and <= 2100 ? annee.Value : DateTime.UtcNow.Year;
        return Ok(await _mediator.Send(new GetCongesCelluleQuery(access.CanonicalId, year), ct));
    }

    // ── Config ───────────────────────────────────────────────────────────────

    [HttpGet("config/periodes-interdites")]
    public async Task<IActionResult> GetPeriodesInterdites(
        [FromQuery] string? scopeKind,
        [FromQuery] string? scopeId,
        [FromQuery] Guid? employeId,
        [FromQuery] string? departmentId,
        [FromQuery] string? poleId,
        [FromQuery] string? celluleId,
        [FromQuery] string? serviceId,
        CancellationToken ct)
        => Ok(await _mediator.Send(new GetPeriodesInterditesQuery(
            scopeKind, scopeId, employeId, departmentId, poleId, celluleId, serviceId), ct));

    // ── v194 : exceptions aux règles par collaborateur ─────────────────────────

    /// <summary>GET /api/conges/config/exceptions — Collaborateurs en exception (périodes, quota, auto-validation).</summary>
    [HttpGet("config/exceptions")]
    [Authorize(Roles = "Admin,RH")]
    public async Task<IActionResult> GetExceptions([FromServices] IExceptionCongeRepository exceptions, CancellationToken ct)
    {
        var lignes = new List<ExceptionCongeDto>();
        foreach (var e in await exceptions.GetAllAsync(ct))
        {
            var emp = await _employeRepo.GetByEmployeIdAsync(e.EmployeId, ct);
            lignes.Add(new ExceptionCongeDto(e.EmployeId, emp?.NomComplet, emp?.Email,
                e.SansPeriodesInterdites, e.SansQuota, e.ValideSesConges, e.Motif, e.UpdatedAt));
        }
        return Ok(lignes.OrderBy(l => l.Nom ?? l.Email ?? ""));
    }

    /// <summary>PUT /api/conges/config/exceptions/{employeId} — Règle l'exception (aucune case : supprimée).</summary>
    [HttpPut("config/exceptions/{employeId:guid}")]
    [Authorize(Roles = "Admin,RH")]
    public async Task<IActionResult> PutException(
        Guid employeId,
        [FromBody] ExceptionCongeRequest body,
        [FromServices] IExceptionCongeRepository exceptions,
        [FromServices] IUnitOfWork unitOfWork,
        CancellationToken ct)
    {
        // Identifiant du compte et fiche congés peuvent différer : la fiche est retrouvée aussi par l'adresse.
        var fiche = await _employeRepo.GetByEmployeIdOrEmailAsync(employeId, body.Email, ct);
        if (fiche is null)
            return NotFound(new { message = "Collaborateur introuvable dans les congés." });
        employeId = fiche.EmployeId;
        var ligne = await exceptions.GetAsync(employeId, ct);
        var nouvelle = ligne is null;
        ligne ??= Conge.Domain.Entities.ExceptionCongeEmploye.Creer(employeId);
        ligne.Definir(body.SansPeriodesInterdites, body.SansQuota, body.ValideSesConges, body.Motif, RequireActorId());
        if (ligne.Vide)
        {
            if (!nouvelle) exceptions.Remove(ligne);
        }
        else if (nouvelle)
        {
            await exceptions.AddAsync(ligne, ct);
        }
        await unitOfWork.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpGet("config/periodes-interdites/scopes")]
    public async Task<IActionResult> GetPeriodesInterditesScopes(CancellationToken ct)
        => Ok(await _mediator.Send(new GetPeriodesInterditesScopesQuery(), ct));

    [HttpPut("config/periodes-interdites")]
    [Authorize(Roles = "Admin,RH")]
    public async Task<IActionResult> UpdatePeriodesInterdites(
        [FromBody] UpdatePeriodesInterditesRequest body,
        CancellationToken ct)
    {
        var result = await _mediator.Send(
            new UpdatePeriodesInterditesCommand(
                body.Mois ?? Array.Empty<int>(),
                body.UpdatedBy,
                body.ScopeKind,
                body.ScopeId),
            ct);
        return Ok(result);
    }

    [HttpDelete("config/periodes-interdites")]
    [Authorize(Roles = "Admin,RH")]
    public async Task<IActionResult> DeletePeriodesInterditesScope(
        [FromQuery] string scopeKind,
        [FromQuery] string scopeId,
        CancellationToken ct)
    {
        var ok = await _mediator.Send(new DeletePeriodesInterditesScopeCommand(scopeKind, scopeId), ct);
        return ok ? NoContent() : NotFound();
    }

    /// <summary>
    /// Quotas de congés du périmètre : superviseur = ses cellules ; chef de projet = tout son
    /// département ; RH / Admin = toute l'entreprise. v29 : le périmètre est toujours celui du compte
    /// connecté (le paramètre superviseurId n'est retenu que pour RH / Admin).
    /// </summary>
    [HttpGet("config/quotas-service")]
    public async Task<IActionResult> GetQuotasService([FromQuery] Guid superviseurId, CancellationToken ct)
        => Ok(await _mediator.Send(new GetQuotasServiceQuery(await ActeurQuotasAsync(superviseurId, ct)), ct));

    [HttpPut("config/quotas-service")]
    [Authorize(Roles = "Admin,RH,Superviseur,Manager,RP,Chef de projet")]
    public async Task<IActionResult> UpsertQuotaService(
        [FromBody] UpsertQuotaServiceRequest body,
        CancellationToken ct)
    {
        try
        {
            var result = await _mediator.Send(
                new UpsertQuotaServiceCommand(
                    body.ServiceId,
                    body.MaxAbsentsSimultanes,
                    await ActeurQuotasAsync(body.SuperviseurId, ct),
                    body.ScopeKind), ct);
            return Ok(result);
        }
        catch (InvalidOperationException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
    }

    /// <summary>Compte dont on lit le périmètre : le compte connecté, sauf RH / Admin.</summary>
    private async Task<Guid> ActeurQuotasAsync(Guid demande, CancellationToken ct)
    {
        if (IsPrivilegedHrOrAdmin() && demande != Guid.Empty) return demande;
        var actorId = RequireActorId();
        if (actorId is null) return demande;
        // Identifiant de connexion et fiche peuvent différer : on retient la fiche du compte connecté.
        var moi = await _employeRepo.GetByEmployeIdOrEmailAsync(actorId.Value, User.GetEmail(), ct);
        return moi?.EmployeId ?? actorId.Value;
    }

    [HttpGet("config/quotas-service/{serviceId}")]
    public async Task<IActionResult> GetQuotaService(string serviceId, CancellationToken ct)
        => Ok(await _mediator.Send(new GetQuotaServiceByIdQuery(serviceId), ct));

    /// <summary>GET /api/conges/config/workflow — Circuit de validation en vigueur.</summary>
    [HttpGet("config/workflow")]
    public async Task<IActionResult> GetWorkflow(CancellationToken ct)
        => Ok(await _mediator.Send(new GetCongeWorkflowQuery(), ct));

    /// <summary>
    /// PUT /api/conges/config/workflow — Bascule du circuit (Admin).
    /// Désactiver l'étape RH finalise les demandes déjà validées par un superviseur.
    /// </summary>
    [HttpPut("config/workflow")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> UpdateWorkflow(
        [FromBody] UpdateCongeWorkflowRequest body,
        CancellationToken ct)
        => Ok(await _mediator.Send(
            new UpdateCongeWorkflowCommand(body.EtapeRhRequise, RequireActorId()), ct));

    // ── Validation / Refus ───────────────────────────────────────────────────

    /// <summary>PUT /api/conges/{id}/valider-superviseur</summary>
    [HttpPut("{id:guid}/valider-superviseur")]
    // v118 : plus de liste de rôles figée — « Valider les congés › Valider » (Accès par rôle / par compte)
    // et le périmètre (Organisation RH) décident, comme l'écran.
    public async Task<IActionResult> ValiderSuperviseur(
        Guid id,
        [FromBody] ValiderCongeRequest? request,
        CancellationToken ct)
    {
        var actorId = RequireActorId();
        if (actorId is null)
            return Unauthorized(new { message = "Sujet JWT manquant." });

        // v194 — Collaborateur qui valide lui-même ses congés (exception réglée dans Congés › Paramètres).
        if (await ValiderSaPropreDemandeAsync(id, actorId.Value, request?.Commentaire, ct) is { } auto)
            return auto;

        var iam = await EnsureLeaveValidationIamAsync(ct);
        if (iam is not null)
            return iam;

        var suivi = RhSuiviSeulement(StatutDemande.EnAttente);
        if (suivi is not null)
            return suivi;

        if (!IsAdmin())
        {
            var soi = await RefuserSaPropreDemandeAsync(id, actorId.Value, ct);
            if (soi is not null)
                return soi;
            var forbidden = await EnsureCanActOnDemandeAsync(id, actorId.Value, requireSuperviseurScope: true, ct);
            if (forbidden is not null)
                return forbidden;
        }

        await _mediator.Send(new ValiderCongeSuperviseurCommand(id, actorId.Value, request?.Commentaire), ct);
        return NoContent();
    }

    /// <summary>PUT /api/conges/{id}/valider-rh</summary>
    [HttpPut("{id:guid}/valider-rh")]
    // v191 : plus de liste de rôles figée — Admin, RH ou « Valider les congés › Valider » à « Toute l'entreprise ».
    public async Task<IActionResult> ValiderRh(
        Guid id,
        [FromBody] ValiderCongeRequest? request,
        CancellationToken ct)
    {
        var actorId = RequireActorId();
        if (actorId is null)
            return Unauthorized(new { message = "Sujet JWT manquant." });

        // v194 — Collaborateur qui valide lui-même ses congés (exception réglée dans Congés › Paramètres).
        if (await ValiderSaPropreDemandeAsync(id, actorId.Value, request?.Commentaire, ct) is { } auto)
            return auto;

        var iam = await EnsureLeaveValidationIamAsync(ct);
        if (iam is not null)
            return iam;
        if (!await PeutEtapeRhAsync(ct))
            return Forbid();

        if (!IsAdmin())
        {
            var soi = await RefuserSaPropreDemandeAsync(id, actorId.Value, ct);
            if (soi is not null)
                return soi;
        }

        await _mediator.Send(new ValiderCongeRhCommand(id, actorId.Value, request?.Commentaire), ct);
        return NoContent();
    }

    /// <summary>PUT /api/conges/{id}/valider — Compat (oriente selon statut)</summary>
    [HttpPut("{id:guid}/valider")]
    // v118 : plus de liste de rôles figée — « Valider les congés › Valider » (Accès par rôle / par compte)
    // et le périmètre (Organisation RH) décident, comme l'écran.
    public async Task<IActionResult> Valider(
        Guid id,
        [FromBody] ValiderCongeRequest? request,
        CancellationToken ct)
    {
        var actorId = RequireActorId();
        if (actorId is null)
            return Unauthorized(new { message = "Sujet JWT manquant." });

        // v194 — Collaborateur qui valide lui-même ses congés (exception réglée dans Congés › Paramètres).
        if (await ValiderSaPropreDemandeAsync(id, actorId.Value, request?.Commentaire, ct) is { } auto)
            return auto;

        var iam = await EnsureLeaveValidationIamAsync(ct);
        if (iam is not null)
            return iam;

        var demande = await _demandeRepo.GetByIdAsync(id, ct);
        if (demande is null)
            return NotFound();

        var suivi = RhSuiviSeulement(demande.Statut);
        if (suivi is not null)
            return suivi;

        if (demande.Statut == StatutDemande.EnAttente)
        {
            if (!IsAdmin())
            {
                var forbidden = await EnsureCanActOnDemandeAsync(id, actorId.Value, requireSuperviseurScope: true, ct);
                if (forbidden is not null)
                    return forbidden;
            }
        }
        else if (demande.Statut == StatutDemande.EnAttenteRh && !await PeutEtapeRhAsync(ct))
        {
            return Forbid();
        }

        if (!IsAdmin())
        {
            var soi = await RefuserSaPropreDemandeAsync(id, actorId.Value, ct);
            if (soi is not null)
                return soi;
        }

        await _mediator.Send(new ValiderCongeCommand(id, actorId.Value, request?.Commentaire), ct);
        return NoContent();
    }

    /// <summary>PUT /api/conges/{id}/refuser — Refuser une demande</summary>
    [HttpPut("{id:guid}/refuser")]
    // v118 : plus de liste de rôles figée — « Valider les congés › Valider » (Accès par rôle / par compte)
    // et le périmètre (Organisation RH) décident, comme l'écran.
    public async Task<IActionResult> Refuser(
        Guid id,
        [FromBody] RefuserCongeRequest request,
        CancellationToken ct)
    {
        var actorId = RequireActorId();
        if (actorId is null)
            return Unauthorized(new { message = "Sujet JWT manquant." });

        var iam = await EnsureLeaveValidationIamAsync(ct);
        if (iam is not null)
            return iam;

        var demande = await _demandeRepo.GetByIdAsync(id, ct);
        if (demande is null)
            return NotFound();

        var suivi = RhSuiviSeulement(demande.Statut);
        if (suivi is not null)
            return suivi;

        if (demande.Statut == StatutDemande.EnAttente)
        {
            if (!IsAdmin())
            {
                var forbidden = await EnsureCanActOnDemandeAsync(id, actorId.Value, requireSuperviseurScope: true, ct);
                if (forbidden is not null)
                    return forbidden;
            }
        }
        else if (!IsPrivilegedHrOrAdmin())
        {
            return Forbid();
        }

        await _mediator.Send(new RefuserCongeCommand(id, actorId.Value, request.Commentaire), ct);
        return NoContent();
    }

    /// <summary>
    /// v64.2 — PUT /api/conges/{id}/modifier : modifier les dates d'une demande en attente ou validée.
    /// Droit « Modifier les demandes de congé » (réglable par rôle et par compte ; v67 : plus réservé à
    /// Admin / RH).
    /// Congé validé : solde ajusté, planning mis à jour, employé notifié ; historique conservé.
    /// </summary>
    [HttpPut("{id:guid}/modifier")]
    public async Task<IActionResult> Modifier(
        Guid id,
        [FromBody] ModifierCongeRequest request,
        CancellationToken ct)
    {
        var actorId = RequireActorId();
        if (actorId is null)
            return Unauthorized(new { message = "Sujet JWT manquant." });
        if (request is null || request.DateDebut == default)
            return BadRequest(new { message = "La date de début est obligatoire." });
        if (request.Commentaire is { Length: > 300 })
            return BadRequest(new { message = "Le commentaire ne doit pas dépasser 300 caractères." });

        // v67 — Plus réservé à Admin / RH : le droit « Modifier les demandes de congé » (par rôle ou par
        // compte) suffit, dans le périmètre du compte (toute l'entreprise, ou son équipe).
        var perimetre = await PerimetreCongesAsync("conges.modification.Act", ct);
        if (perimetre.Error is not null)
            return perimetre.Error;

        var demande = await _demandeRepo.GetByIdAsync(id, ct);
        if (demande is null)
            return NotFound();
        if (perimetre.EmployeIds is not null && !perimetre.EmployeIds.Contains(demande.EmployeId))
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Cette demande ne fait pas partie de votre périmètre.",
            });

        // v199 — Nouveau début dans le passé : droit « Modifier un congé à une date passée », dans son périmètre.
        var debutPasse = false;
        if (request.DateDebut.Date < DateTime.UtcNow.Date)
        {
            var passe = await PerimetreCongesAsync("conges.modification-passe.Act", ct);
            debutPasse = passe.Error is null
                && (passe.EmployeIds is null || passe.EmployeIds.Contains(demande.EmployeId));
        }

        var result = await _mediator.Send(new ModifierCongeCommand(
            id,
            request.DateDebut,
            request.DateFin,
            request.Commentaire,
            actorId.Value,
            User.GetAuthRole(),
            User.GetEmail(),
            KyntusAdminClaims.IsSuperAdmin(User),
            debutPasse), ct);
        return Ok(result);
    }

    /// <summary>
    /// PUT /api/conges/{id}/statut — v111 : congé validé ou suspendu → Validé, Suspendu, À confirmer plus tard
    /// (« EnAttente ») ou Annulé. Même droit et même périmètre que la modification des dates.
    /// </summary>
    [HttpPut("{id:guid}/statut")]
    public async Task<IActionResult> ChangerStatut(
        Guid id,
        [FromBody] ChangerStatutCongeRequest request,
        CancellationToken ct)
    {
        var actorId = RequireActorId();
        if (actorId is null)
            return Unauthorized(new { message = "Sujet JWT manquant." });
        if (request is null || request.Statut is not (StatutDemande.Validee or StatutDemande.Suspendue or StatutDemande.EnAttente or StatutDemande.Annulee))
            return BadRequest(new { message = "Statut attendu : Validé, Suspendu, À confirmer plus tard ou Annulé." });
        if (request.Commentaire is { Length: > 300 })
            return BadRequest(new { message = "Le commentaire ne doit pas dépasser 300 caractères." });

        var perimetre = await PerimetreCongesAsync("conges.modification.Act", ct);
        if (perimetre.Error is not null)
            return perimetre.Error;

        var demande = await _demandeRepo.GetByIdAsync(id, ct);
        if (demande is null)
            return NotFound();
        if (perimetre.EmployeIds is not null && !perimetre.EmployeIds.Contains(demande.EmployeId))
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Cette demande ne fait pas partie de votre périmètre.",
            });

        var result = await _mediator.Send(new ChangerStatutCongeCommand(
            id,
            request.Statut,
            request.Commentaire,
            actorId.Value,
            User.GetAuthRole(),
            User.GetEmail(),
            KyntusAdminClaims.IsSuperAdmin(User)), ct);
        return Ok(result);
    }

    /// <summary>PUT /api/conges/{id}/annuler — Annuler une demande (employé)</summary>
    [HttpPut("{id:guid}/annuler")]
    public async Task<IActionResult> Annuler(Guid id, [FromQuery] Guid employeId, CancellationToken ct)
    {
        var actorId = RequireActorId();
        if (actorId is null)
            return Unauthorized(new { message = "Sujet JWT manquant." });

        if (!IsPrivilegedHrOrAdmin())
        {
            var access = await ResolveEmployeAccessAsync(
                employeId == Guid.Empty ? actorId.Value : employeId,
                ct);
            if (access.Error is not null)
                return access.Error;
            employeId = access.CanonicalId;
        }

        // v198 — Exception « valide lui-même ses congés » : il annule aussi son congé déjà validé (non terminé).
        if (await AnnulerSonCongeValideAsync(id, actorId.Value, ct) is { } annule)
            return annule;

        await _mediator.Send(new AnnulerCongeCommand(id, employeId), ct);
        return NoContent();
    }

    /// <summary>
    /// v198 — GET /api/conges/mon-exception : le compte connecté valide-t-il lui-même ses congés ?
    /// (l'écran « Mes congés » propose alors « Annuler » aussi sur ses congés validés).
    /// </summary>
    [HttpGet("mon-exception")]
    public async Task<IActionResult> MonException(CancellationToken ct)
    {
        var actorId = RequireActorId();
        var exceptions = HttpContext.RequestServices.GetService<IExceptionCongeRepository>();
        if (actorId is null || exceptions is null) return Ok(new { valideSesConges = false });
        var snap = await _employeRepo.GetByEmployeIdOrEmailAsync(actorId.Value, User.GetEmail(), ct);
        var e = await exceptions.GetAsync(snap?.EmployeId ?? actorId.Value, ct);
        return Ok(new { valideSesConges = e?.ValideSesConges == true });
    }

    /// <summary>
    /// v198 — Son propre congé validé (ou suspendu), pas encore terminé, avec l'exception « valide lui-même ses
    /// congés » : annulé comme le ferait un responsable (solde rendu, planning mis à jour). Sinon null.
    /// </summary>
    private async Task<IActionResult?> AnnulerSonCongeValideAsync(Guid demandeId, Guid actorId, CancellationToken ct)
    {
        var exceptions = HttpContext.RequestServices.GetService<IExceptionCongeRepository>();
        if (exceptions is null) return null;
        var demande = await _demandeRepo.GetByIdAsync(demandeId, ct);
        if (demande is null || demande.Statut is not (StatutDemande.Validee or StatutDemande.Suspendue)) return null;
        var actorSnap = await _employeRepo.GetByEmployeIdOrEmailAsync(actorId, User.GetEmail(), ct);
        if (!FileValidation.EstSaPropreDemande(demande.EmployeId, actorId, actorSnap?.EmployeId)) return null;
        if ((await exceptions.GetAsync(demande.EmployeId, ct))?.ValideSesConges != true) return null;
        if (demande.DateFin.Date < DateTime.Today)
            return BadRequest(new { message = "Ce congé est terminé : il ne peut plus être annulé." });

        await _mediator.Send(new ChangerStatutCongeCommand(
            demandeId, StatutDemande.Annulee, "Annulé par l'intéressé.", actorSnap?.EmployeId ?? demande.EmployeId,
            User.GetAuthRole(), User.GetEmail(), KyntusAdminClaims.IsSuperAdmin(User)), ct);
        return NoContent();
    }

    // ── Solde ────────────────────────────────────────────────────────────────

    /// <summary>GET /api/conges/employe/{employeId}/solde — Consulter le solde</summary>
    [HttpGet("employe/{employeId:guid}/solde")]
    public async Task<IActionResult> GetSolde(
        Guid employeId,
        [FromQuery] int? annee,
        CancellationToken ct)
    {
        var access = await ResolveEmployeAccessAsync(employeId, ct);
        if (access.Error is not null)
            return access.Error;
        employeId = access.CanonicalId;

        var result = await _mediator.Send(new GetSoldeByEmployeQuery(employeId, annee), ct);
        return Ok(result);
    }

    /// <summary>
    /// v99 — GET /api/conges/employe/{employeId}/decompte?du=aaaa-mm-jj&amp;au=aaaa-mm-jj — jours qui seront
    /// décomptés pour un congé annuel sur cette période : dimanches, samedis non travaillés (selon le
    /// Planning) et jours fériés exclus. Rien n'est enregistré. Mêmes droits que le solde.
    /// </summary>
    [HttpGet("employe/{employeId:guid}/decompte")]
    public async Task<IActionResult> GetDecompte(
        Guid employeId,
        [FromQuery] DateTime? du,
        [FromQuery] DateTime? au,
        [FromServices] DecompteCongeService decompte,
        CancellationToken ct)
    {
        if (du is null || au is null)
            return BadRequest(new { message = "Les dates « du » et « au » sont obligatoires." });
        if (Math.Abs((au.Value.Date - du.Value.Date).TotalDays) > 400)
            return BadRequest(new { message = "Période trop longue (400 jours au plus)." });

        var access = await ResolveEmployeAccessAsync(employeId, ct);
        if (access.Error is not null)
            return access.Error;

        return Ok(await decompte.CalculerAsync(access.CanonicalId, du.Value, au.Value, ct));
    }

    private Guid? RequireActorId() => User.GetSubjectId();

    private async Task<bool> DroitAccordeAsync(string action, CancellationToken ct) =>
        (await _policy.EvaluateAsync(new PolicyRequest(RequireActorId() ?? Guid.Empty, User.GetAuthRole() ?? "", action, "platform"), ct)).Allowed;

    /// <summary>
    /// v191 — Droit accordé au périmètre « Toute l'entreprise » (rôle ou compte) : il vaut pour n'importe quel
    /// collaborateur (un identifiant quelconque n'est couvert que par ce périmètre). Admin et RH l'ont par défaut.
    /// </summary>
    private async Task<bool> PorteeEntrepriseAsync(string action, CancellationToken ct) =>
        (await _policy.EvaluateAsync(new PolicyRequest(
            RequireActorId() ?? Guid.Empty, User.GetAuthRole() ?? "", action, "employee", Guid.NewGuid().ToString()), ct)).Allowed;

    /// <summary>
    /// v191 — Étape RH du circuit (demandes « en attente RH ») : Admin, RH, ou « Valider les congés › Valider » au
    /// périmètre « Toute l'entreprise » (par défaut : Admin et RH seulement, rien ne change à l'installation).
    /// </summary>
    private async Task<bool> PeutEtapeRhAsync(CancellationToken ct) =>
        IsPrivilegedHrOrAdmin() || await ValideToutesLesDemandesAsync(ct);

    /// <summary>
    /// v215 — « Valider les congés » au périmètre « Toute l'entreprise » : jamais pour un chef de projet, un superviseur
    /// ou un référent technique, limités à leur contrat ou à leurs pôles et cellules, même si le droit est réglé plus large.
    /// </summary>
    private async Task<bool> ValideToutesLesDemandesAsync(CancellationToken ct)
    {
        var role = User.GetAuthRole();
        if (KyntusRoleNames.IsChefDeProjet(role) || KyntusRoleNames.IsSuperviseur(role)
            || KyntusRoleNames.IsSupportManager(role) || KyntusRoleNames.IsReferentTechnique(role))
            return false;
        return await PorteeEntrepriseAsync("conges.validation.Validate", ct);
    }

    private async Task<IActionResult?> EnsureLeaveValidationIamAsync(CancellationToken ct)
    {
        var role = User.GetAuthRole() ?? "";
        var subject = RequireActorId() ?? Guid.Empty;
        var decision = await _policy.EvaluateAsync(
            new PolicyRequest(subject, role, "conges.validation.Validate", "platform"), ct);
        if (decision.Allowed)
            return null;
        return StatusCode(
            StatusCodes.Status403Forbidden,
            new { message = "La validation des congés n'est pas autorisée pour ce rôle." });
    }

    private bool IsPrivilegedHrOrAdmin()
    {
        var role = User.GetAuthRole();
        return string.Equals(role, "Admin", StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, "RH", StringComparison.OrdinalIgnoreCase);
    }

    private bool IsAdmin()
        => string.Equals(User.GetAuthRole(), "Admin", StringComparison.OrdinalIgnoreCase);

    private bool IsRh()
        => string.Equals(User.GetAuthRole(), "RH", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// v9 : le service RH suit les congés sans les trancher. Il ne décide que des demandes
    /// qui lui sont adressées (statut « en attente RH ») : congé d'un responsable,
    /// cellule sans superviseur actif, ou deuxième étape du circuit à deux étapes.
    /// </summary>
    private IActionResult? RhSuiviSeulement(StatutDemande statut)
    {
        if (!IsRh() || statut == StatutDemande.EnAttenteRh)
            return null;
        return StatusCode(StatusCodes.Status403Forbidden, new
        {
            message = "Le service RH suit les demandes sans les valider : la décision appartient au superviseur de la cellule.",
        });
    }

    private bool IsSuperviseurRole()
    {
        var role = User.GetAuthRole();
        return KyntusRoleNames.IsSuperviseur(role) || KyntusRoleNames.IsSupportManager(role);
    }

    private readonly record struct EmployeAccessResult(IActionResult? Error, Guid CanonicalId);

    /// <summary>
    /// JWT sub (Auth.SubjectId) peut diverger du Guid Planning/Directory.
    /// Autorise soi-même puis requête le Guid snapshot canonique.
    /// </summary>
    private async Task<EmployeAccessResult> ResolveEmployeAccessAsync(Guid requestedId, CancellationToken ct)
    {
        var actorId = RequireActorId();
        if (actorId is null)
            return new(Unauthorized(new { message = "Sujet JWT manquant." }), requestedId);

        if (requestedId == Guid.Empty)
            requestedId = actorId.Value;

        var email = User.GetEmail();
        var allowJwtStub = requestedId == actorId.Value;
        await _ensure.EnsureAsync(
            new EmployeSnapshotEnsureRequest(
                requestedId,
                email,
                User.GetAuthRole(),
                actorId.Value,
                allowJwtStub),
            ct);

        var requestedSnap = await _employeRepo.GetByEmployeIdAsync(requestedId, ct);
        var actorSnap = await _employeRepo.GetByEmployeIdOrEmailAsync(actorId.Value, email, ct);
        var isSelf = EmployeAccessResolver.IsSelf(requestedId, actorId.Value, email, requestedSnap, actorSnap);

        if (isSelf)
        {
            var canonical = EmployeAccessResolver.CanonicalId(requestedId, requestedSnap, actorSnap);
            return new(null, canonical);
        }

        if (IsPrivilegedHrOrAdmin())
            return new(null, requestedId);

        if (_rebac is null)
            return new(Forbid(), requestedId);

        try
        {
            var allowed = await _rebac.CanActOnAsync(actorId.Value, requestedId, ct);
            if (!allowed)
                return new(Forbid(), requestedId);
        }
        catch
        {
            return new(StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                message = "Contrôle d'autorisation temporairement indisponible.",
            }), requestedId);
        }

        return new(null, requestedId);
    }

    /// <summary>ReBAC obligatoire pour le périmètre superviseur (fail-closed).</summary>
    /// <summary>
    /// v166 — Personne ne valide sa propre demande (l'Annuaire autorise « agir sur soi-même ») ; l'Admin seul le peut.
    /// L'identité du jeton et celle de l'annuaire ne sont pas toujours le même Guid : les deux sont comparées.
    /// </summary>
    /// <summary>
    /// v194 — Si l'acteur valide sa propre demande et qu'il a l'exception « valide lui-même ses congés », la
    /// demande est validée (décision finale, sans étape RH) ; sinon null et le contrôle habituel s'applique.
    /// </summary>
    private async Task<IActionResult?> ValiderSaPropreDemandeAsync(Guid demandeId, Guid actorId, string? commentaire, CancellationToken ct)
    {
        var exceptions = HttpContext.RequestServices.GetService<IExceptionCongeRepository>();
        if (exceptions is null) return null;
        var demande = await _demandeRepo.GetByIdAsync(demandeId, ct);
        if (demande is null) return null;
        var actorSnap = await _employeRepo.GetByEmployeIdOrEmailAsync(actorId, User.GetEmail(), ct);
        if (!FileValidation.EstSaPropreDemande(demande.EmployeId, actorId, actorSnap?.EmployeId)) return null;
        if ((await exceptions.GetAsync(demande.EmployeId, ct))?.ValideSesConges != true) return null;

        var acteur = actorSnap?.EmployeId ?? demande.EmployeId;
        if (demande.Statut == StatutDemande.EnAttente)
            await _mediator.Send(new ValiderCongeSuperviseurCommand(demandeId, acteur, commentaire, SansEtapeRh: true), ct);
        else if (demande.Statut == StatutDemande.EnAttenteRh)
            await _mediator.Send(new ValiderCongeRhCommand(demandeId, acteur, commentaire), ct);
        else
            return null; // déjà décidée : message habituel
        return NoContent();
    }

    private async Task<IActionResult?> RefuserSaPropreDemandeAsync(Guid demandeId, Guid actorId, CancellationToken ct)
    {
        var demande = await _demandeRepo.GetByIdAsync(demandeId, ct);
        if (demande is null)
            return null; // la suite répond « introuvable »
        var actorSnap = await _employeRepo.GetByEmployeIdOrEmailAsync(actorId, User.GetEmail(), ct);
        if (!FileValidation.EstSaPropreDemande(demande.EmployeId, actorId, actorSnap?.EmployeId))
            return null;
        return StatusCode(StatusCodes.Status403Forbidden, new
        {
            message = "Vous ne pouvez pas valider votre propre demande : elle est décidée par votre responsable ou la RH.",
        });
    }

    private async Task<IActionResult?> EnsureCanActOnDemandeAsync(
        Guid demandeId,
        Guid actorId,
        bool requireSuperviseurScope,
        CancellationToken ct)
    {
        if (!requireSuperviseurScope)
            return null;

        var demande = await _demandeRepo.GetByIdAsync(demandeId, ct);
        if (demande is null)
            return NotFound();

        // v191 — Validation accordée au périmètre « Toute l'entreprise » : toute demande.
        if (await ValideToutesLesDemandesAsync(ct))
            return null;

        if (_rebac is null)
            return Forbid();

        try
        {
            // v215 : même périmètre que la file affichée (l'identité du jeton et celle de l'annuaire peuvent différer).
            var actorSnap = await _employeRepo.GetByEmployeIdOrEmailAsync(actorId, User.GetEmail(), ct);
            var employeeId = actorSnap?.EmployeId ?? actorId;
            var perimetre = (await _rebac.GetManagedEmployeeIdsCongesAsync(employeeId, ct)).ToHashSet();
            if (employeeId != actorId && !perimetre.Contains(demande.EmployeId))
                perimetre.UnionWith(await _rebac.GetManagedEmployeeIdsCongesAsync(actorId, ct));
            if (!perimetre.Contains(demande.EmployeId))
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    message = "Cette demande n'est pas dans votre périmètre (votre contrat, ou vos pôles et cellules).",
                });
        }
        catch
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                message = "Contrôle d'autorisation temporairement indisponible.",
            });
        }

        return null;
    }
}

public record ValiderCongeRequest(string? Commentaire);
public record RefuserCongeRequest(string Commentaire);
public record ModifierCongeRequest(DateTime DateDebut, DateTime? DateFin, string? Commentaire);

/// <summary>v111 — nouveau statut d'un congé validé ou suspendu.</summary>
public record ChangerStatutCongeRequest(StatutDemande Statut, string? Commentaire);
/// <summary>v194 — Exception aux règles de congés d'un collaborateur.</summary>
public record ExceptionCongeRequest(bool SansPeriodesInterdites, bool SansQuota, bool ValideSesConges, string? Motif, string? Email = null);

public record ExceptionCongeDto(
    Guid EmployeId, string? Nom, string? Email,
    bool SansPeriodesInterdites, bool SansQuota, bool ValideSesConges, string? Motif, DateTime UpdatedAt);

public record UpdatePeriodesInterditesRequest(
    IReadOnlyList<int>? Mois,
    Guid? UpdatedBy = null,
    string? ScopeKind = null,
    string? ScopeId = null);
public record UpdateCongeWorkflowRequest(bool EtapeRhRequise);
public record UpsertQuotaServiceRequest(
    string ServiceId,
    int MaxAbsentsSimultanes,
    Guid SuperviseurId,
    string? ScopeKind = null);

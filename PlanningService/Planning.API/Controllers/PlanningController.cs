using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Kyntus.Iam;
using Kyntus.Identity.Jwt;
using Planning.Application.DTOs.Planning;
using Planning.Application.Abstractions;
using Planning.Application.Exceptions;
using Planning.Application.PilotPlanning;
using KyntusRoleNames = Kyntus.Messaging.Contracts.KyntusRoleNames;

namespace Planning.API.Controllers;

[ApiController]
[Route("api/planning")]
public class PlanningController(
    IPlanningService planningService,
    IUserService userService,
    IPlanningPendingRequestsAlertService pendingAlerts,
    IPolicyEvaluator policyEvaluator,
    IRebacClient rebacClient,
    IPlanningEmailSender planningEmails,
    ICellulePlanningLookup cellules) : ControllerBase
{
    private readonly ICellulePlanningLookup _cellules = cellules;
    private readonly IPlanningService _planningService = planningService;
    private readonly IUserService _userService = userService;
    private readonly IPlanningPendingRequestsAlertService _pendingAlerts = pendingAlerts;
    private readonly IPolicyEvaluator _policyEvaluator = policyEvaluator;
    private readonly IRebacClient _rebacClient = rebacClient;
    private readonly IPlanningEmailSender _planningEmails = planningEmails;

    private const string CapShiftConfigure = "planning.shift-config.Configure";
    private const string CapGenerate = "planning.generate.Act";
    private const string CapPublish = "planning.publish.Validate";
    /// <summary>Superviseur : valide (et publie) les plannings de son périmètre.</summary>
    private const string CapValidateSuperviseur = "planning.validation.Validate";

    private async Task<int?> ResolvePlanningUserIdAsync()
    {
        var authUserId = User.GetAuthUserId();
        if (authUserId is not > 0) return null;
        var user = await _userService.GetUserByAuthIdAsync(authUserId.Value);
        return user?.Id;
    }

    private async Task<(int Id, Guid Guid)?> ResolvePlanningUserAsync()
    {
        var authUserId = User.GetAuthUserId();
        if (authUserId is not > 0) return null;
        var user = await _userService.GetUserByAuthIdAsync(authUserId.Value);
        return user is null ? null : (user.Id, user.Guid);
    }

    /// <summary>
    /// v52 : libellés des droits tels qu'ils apparaissent dans « Accès par rôle », pour qu'un refus
    /// dise exactement quelle case manque (au lieu d'un « Erreur serveur » muet).
    /// </summary>
    private static readonly Dictionary<string, (string Ecran, string Verbe)> LibellesDroits = new()
    {
        [CapShiftConfigure] = ("Configuration des horaires", "Configurer"),
        [CapGenerate] = ("Générer le planning", "Agir"),
        [CapPublish] = ("Publier un planning (2e validation)", "Valider"),
        [CapValidateSuperviseur] = ("Valider les plannings", "Valider"),
    };

    /// <summary>403 accompagné d'un message lisible (affiché tel quel par l'interface).</summary>
    private ObjectResult Refus(string message) =>
        StatusCode(StatusCodes.Status403Forbidden, new { message });

    /// <summary>
    /// Le rôle détient-il ce droit avec la portée « Toute l'entreprise » ? (ressource fictive :
    /// seule la portée Global l'accepte, comme pour les réaffectations v28).
    /// </summary>
    /// <summary>
    /// v79 — Rubrique « Voir les périmètres des autres encadrants » (Accès par rôle / par compte) :
    /// accordée, elle ouvre toute l'organisation, quel que soit le périmètre choisi dans la matrice.
    /// </summary>
    private async Task<bool> VoitTousLesPerimetresAsync(CancellationToken ct = default)
    {
        var decision = await _policyEvaluator.EvaluateAsync(
            new PolicyRequest(User.GetSubjectId() ?? Guid.Empty, User.GetAuthRole() ?? KyntusRoleNames.Employee,
                "perimetre.global.View", "platform", null), ct);
        return decision.Allowed;
    }

    private async Task<bool> PorteeGlobaleAsync(string action, CancellationToken ct = default)
    {
        var role = User.GetAuthRole() ?? KyntusRoleNames.Employee;
        var decision = await _policyEvaluator.EvaluateAsync(
            new PolicyRequest(User.GetSubjectId() ?? Guid.Empty, role, action, "platform", "toute-l-entreprise"), ct);
        return decision.Allowed;
    }

    private async Task<IActionResult?> ForbidOutsidePerimeterAsync(int subServiceId, string? action = null)
    {
        var viewerId = await ResolvePlanningUserIdAsync();
        if (viewerId is not > 0) return null;

        // v52 : un droit accordé avec la portée « Toute l'entreprise » dans Accès par rôle vaut pour
        // toutes les cellules, même sans responsabilité inscrite dans Organisation RH.
        if (action is not null && await PorteeGlobaleAsync(action))
            return null;

        try
        {
            await _planningService.EnsureViewerCanManageSubServiceAsync(viewerId.Value, subServiceId);
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return Refus(
                "Cette cellule n'est pas dans votre périmètre. Inscrivez la responsabilité dans "
                + "Organisation RH (Responsables : chef de projet du pôle, superviseur de la cellule), "
                + "ou accordez ce droit avec la portée « Toute l'entreprise » dans Accès par rôle.");
        }
    }

    /// <summary>Rôles de l'encadrement du planning (anciens noms compris).</summary>
    private static readonly string[] RolesEncadrement =
        [KyntusRoleNames.Admin, KyntusRoleNames.Rh, KyntusRoleNames.Superviseur, KyntusRoleNames.Manager, KyntusRoleNames.ReferentTechnique, "Referent technique", KyntusRoleNames.Coach, KyntusRoleNames.Rp, KyntusRoleNames.ChefDeProjet, "ChefDeProjet"];

    /// <summary>
    /// v115 — Écritures sur la grille et les réglages du samedi (corrections, commentaires, groupes,
    /// cas particuliers, suppression…) : réservées à l'encadrement (ou à un rôle à qui « Valider les
    /// plannings », « Publier » ou « Configuration des horaires » a été accordé), et limitées à la cellule
    /// de son périmètre. Avant, ces routes ne vérifiaient rien : n'importe quel compte connecté pouvait
    /// modifier un planning en appelant l'API directement.
    /// </summary>
    private async Task<IActionResult?> ForbidEcritureAsync(int? subServiceId, CancellationToken ct = default)
    {
        var role = User.GetAuthRole() ?? string.Empty;
        var encadrant = RolesEncadrement.Any(r => string.Equals(r, role, StringComparison.OrdinalIgnoreCase));
        if (!encadrant)
        {
            var subject = User.GetSubjectId() ?? Guid.Empty;
            foreach (var cap in new[] { CapValidateSuperviseur, CapPublish, CapShiftConfigure })
            {
                if ((await _policyEvaluator.EvaluateAsync(new PolicyRequest(subject, role, cap, "platform"), ct)).Allowed)
                {
                    encadrant = true;
                    break;
                }
            }
        }
        if (!encadrant) return Refus("Action réservée à l'encadrement du planning.");
        if (subServiceId is not int s || s <= 0) return null;
        // v170 : un droit d'écriture du planning accordé avec la portée « Toute l'entreprise » (Générer, Valider,
        // Publier ou Configuration des horaires) vaut pour toutes les cellules ; sinon, le périmètre.
        foreach (var cap in new[] { CapValidateSuperviseur, CapPublish, CapShiftConfigure })
            if (await PorteeGlobaleAsync(cap, ct))
                return null;
        return await ForbidOutsidePerimeterAsync(s, CapGenerate);
    }

    private Task<int?> SousServiceDuPlanningAsync(int planningId) => _cellules.DuPlanningAsync(planningId);

    private Task<int?> SousServiceDeLAffectationAsync(int assignmentId) => _cellules.DeLAffectationAsync(assignmentId);

    private Task<int?> SousServiceDeLAgentAsync(int userId) => _cellules.DeLAgentAsync(userId);

    private async Task<IActionResult?> ForbidUnlessAsync(string action, CancellationToken ct = default)
    {
        var role = User.GetAuthRole() ?? KyntusRoleNames.Employee;
        var subjectId = User.GetSubjectId() ?? Guid.Empty;
        var decision = await _policyEvaluator.EvaluateAsync(
            new PolicyRequest(subjectId, role, action, "platform"), ct);
        if (decision.Allowed) return null;

        var (ecran, verbe) = LibellesDroits.TryGetValue(action, out var libelle)
            ? libelle
            : (action, "");
        return Refus(
            $"Accès refusé : le rôle « {role} » n'a pas le droit « {ecran} »"
            + (verbe.Length > 0 ? $" › « {verbe} »" : "")
            + ". Cochez-le dans Administration › Accès par rôle (ligne de ce rôle), puis reconnectez-vous.");
    }

    // ----------------------------------------------------
    // CRUD PLANNING
    // ----------------------------------------------------

    // GET api/planning/subservice/3
    [HttpGet("subservice/{subServiceId}")]
    public async Task<IActionResult> GetBySubService(int subServiceId)
    {
        if (await ForbidLectureHorsPerimetreAsync(subServiceId) is { } refus) return refus;
        var result = await _planningService.GetPlanningsBySubServiceAsync(subServiceId);
        return Ok(result);
    }

    // GET api/planning/5
    [HttpGet("{id:int}")]  // ? UNIQUEMENT les entiers
    public async Task<IActionResult> GetById(int id)
    {
        var result = await _planningService.GetPlanningByIdAsync(id);
        if (result == null) return NotFound();
        if (await ForbidLectureHorsPerimetreAsync(result.SubServiceId) is { } refus) return refus;
        return Ok(result);
    }

    /// <summary>Rôles qui lisent les plannings de toutes les cellules (agents en formation, contrôle).</summary>
    private static readonly string[] LecteursToutesCellules = [KyntusRoleNames.Admin, KyntusRoleNames.Rh, KyntusRoleNames.Audit, KyntusRoleNames.Formateur, "Equipe_Formation", "Equipe formation"];

    /// <summary>
    /// v115 — Lecture d'un planning de cellule : périmètre du lecteur (responsabilités inscrites dans
    /// Organisation RH), sa propre cellule, ou une vue globale (rôles ci-dessus, « Voir les périmètres
    /// des autres encadrants », droit accordé avec la portée « Toute l'entreprise »). Avant, n'importe
    /// quel compte connecté lisait le planning de n'importe quelle cellule en changeant l'adresse.
    /// </summary>
    private async Task<IActionResult?> ForbidLectureHorsPerimetreAsync(int subServiceId, CancellationToken ct = default)
    {
        var role = User.GetAuthRole() ?? string.Empty;
        if (LecteursToutesCellules.Any(r => string.Equals(r, role, StringComparison.OrdinalIgnoreCase))) return null;
        var authUserId = User.GetAuthUserId();
        if (authUserId is not > 0) return null;
        var moi = await _userService.GetUserByAuthIdAsync(authUserId.Value);
        if (moi is null) return null;
        if (moi.SubServiceId == subServiceId) return null;
        if (await VoitTousLesPerimetresAsync(ct)) return null;
        if (await PorteeGlobaleAsync("planning.equipe.View", ct) || await PorteeGlobaleAsync("planning.validation.View", ct)) return null;
        try
        {
            await _planningService.EnsureViewerCanManageSubServiceAsync(moi.Id, subServiceId);
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return Refus("Ce planning n'est pas dans votre périmètre.");
        }
    }

    // GET api/planning/equipe?authUserId=13
    [HttpGet("equipe")]
    public async Task<IActionResult> GetEquipePlannings([FromQuery] int authUserId)
    {
        // Always 200: empty list = no published plannings / no perimeter (not a missing route).
        var result = await _planningService.GetEquipePlanningsByAuthUserIdAsync(authUserId);
        return Ok(result);
    }

    // POST api/planning
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateWeeklyPlanningDto dto)
    {
        try
        {
            var result = await _planningService.CreatePlanningAsync(dto);
            return CreatedAtAction(nameof(GetById), new { id = result.Id }, result);
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("existe d�j�"))
        {
            return Conflict(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    // DELETE api/planning/5
    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(int id)
    {
        if (await ForbidEcritureAsync(await SousServiceDuPlanningAsync(id)) is { } refusEcriture) return refusEcriture;
        try
        {
            await _planningService.DeletePlanningAsync(id);
            return NoContent();
        }
        catch (Exception ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    // ----------------------------------------------------
    // CONFIG SHIFTS (template + snapshot)
    // ----------------------------------------------------

    // POST api/planning/config — template si WeekCode vide
    [HttpPost("config")]
    public async Task<IActionResult> SaveShiftConfig([FromBody] SaveShiftConfigDto dto)
    {
        if (await ForbidUnlessAsync(CapShiftConfigure) is { } denied) return denied;
        if (await ForbidOutsidePerimeterAsync(dto.SubServiceId, CapShiftConfigure) is { } outside) return outside;
        try
        {
            var result = await _planningService.SaveShiftConfigAsync(dto);
            return Ok(result);
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = FormatClientError(ex) });
        }
    }

    // GET api/planning/config/status — avancement modèles (rouge/vert)
    [HttpGet("config/status")]
    public async Task<IActionResult> GetShiftConfigStatus(CancellationToken ct)
    {
        // v58 : chacun ne configure que son périmètre, comme dans « Valider les plannings ».
        // RH, Admin et un droit accordé « Toute l'entreprise » voient toutes les cellules.
        var role = User.GetAuthRole();
        var voitTout = string.Equals(role, KyntusRoleNames.Admin, StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, KyntusRoleNames.Rh, StringComparison.OrdinalIgnoreCase)
            || await PorteeGlobaleAsync(CapShiftConfigure, ct)
            || await VoitTousLesPerimetresAsync(ct);
        var viewerId = voitTout ? null : await ResolvePlanningUserIdAsync();
        return Ok(await _planningService.GetShiftConfigStatusAsync(viewerId));
    }

    // GET api/planning/config/3 — modèle permanent
    [HttpGet("config/{subServiceId:int}")]
    public async Task<IActionResult> GetShiftTemplate(int subServiceId)
    {
        var result = await _planningService.GetShiftTemplateAsync(subServiceId);
        return result == null ? NotFound() : Ok(result);
    }

    // GET api/planning/config/horaires-fixes/3 — v219 : horaires fixes par agent
    [HttpGet("config/horaires-fixes/{subServiceId:int}")]
    public async Task<IActionResult> GetHorairesFixes(
        int subServiceId, [FromServices] Planning.Infrastructure.Services.HorairesFixesAgentsService horairesFixes, CancellationToken ct)
    {
        if (await ForbidLectureHorsPerimetreAsync(subServiceId, ct) is { } refus) return refus;
        return Ok(await horairesFixes.LireAsync(subServiceId, ct));
    }

    // PUT api/planning/config/horaires-fixes/3 — même droit que l'enregistrement du modèle
    [HttpPut("config/horaires-fixes/{subServiceId:int}")]
    public async Task<IActionResult> SaveHorairesFixes(
        int subServiceId, [FromBody] SaveHorairesFixesDto dto, [FromServices] Planning.Infrastructure.Services.HorairesFixesAgentsService horairesFixes, CancellationToken ct)
    {
        if (await ForbidUnlessAsync(CapShiftConfigure, ct) is { } denied) return denied;
        if (await ForbidOutsidePerimeterAsync(subServiceId, CapShiftConfigure) is { } outside) return outside;
        try
        {
            return Ok(await horairesFixes.EnregistrerAsync(subServiceId, dto, await ResolvePlanningUserIdAsync(), ct));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    // GET api/planning/config/3/2026-W10 — snapshot semaine
    [HttpGet("config/{subServiceId:int}/{weekCode}")]
    public async Task<IActionResult> GetShiftConfig(int subServiceId, string weekCode)
    {
        var result = await _planningService.GetShiftConfigAsync(subServiceId, weekCode);
        return result == null ? NotFound() : Ok(result);
    }

    // GET api/planning/config/weekly-modes/{subServiceId}/{weekCode}?weekStartDate=yyyy-MM-dd
    [HttpGet("config/weekly-modes/{subServiceId:int}/{weekCode}")]
    public async Task<IActionResult> GetWeeklyShiftModes(
        int subServiceId,
        string weekCode,
        [FromQuery] DateOnly weekStartDate)
    {
        try
        {
            var result = await _planningService.GetWeeklyShiftModePlanAsync(
                subServiceId, weekCode, weekStartDate);
            return Ok(result);
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    // PUT api/planning/config/weekly-modes
    [HttpPut("config/weekly-modes")]
    public async Task<IActionResult> SaveWeeklyShiftModes([FromBody] SaveWeeklyShiftModePlanDto dto)
    {
        if (await ForbidEcritureAsync(dto?.SubServiceId) is { } refusEcriture) return refusEcriture;
        try
        {
            if (dto.ActorUserId is null or <= 0)
            {
                var authUserId = User.GetAuthUserId();
                if (authUserId is > 0)
                {
                    var user = await _userService.GetUserByAuthIdAsync(authUserId.Value);
                    if (user != null)
                        dto.ActorUserId = user.Id;
                }
            }

            var result = await _planningService.SaveWeeklyShiftModePlanAsync(dto);
            return Ok(result);
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    // ----------------------------------------------------
    // VALIDATION / AUTO-GÉNÉRATION
    // ----------------------------------------------------

    [HttpGet("week/{weekCode}")]
    public async Task<IActionResult> GetWeekOverview(string weekCode, [FromQuery] int? viewerUserId = null)
    {
        // RH/Admin voient toutes les cellules, indépendamment d'un rôle Planning
        // local éventuellement désynchronisé. Les autres rôles restent filtrés.
        var role = User.GetAuthRole();
        var seesAll = string.Equals(role, KyntusRoleNames.Admin, StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, KyntusRoleNames.Rh, StringComparison.OrdinalIgnoreCase);
        var authenticatedViewer = seesAll ? null : await ResolvePlanningUserAsync();

        PlanningWeekListDto result;
        if (!seesAll
            && authenticatedViewer is { } supervisor
            && (string.Equals(role, KyntusRoleNames.Superviseur, StringComparison.OrdinalIgnoreCase)
                || string.Equals(role, KyntusRoleNames.Manager, StringComparison.OrdinalIgnoreCase)))
        {
            IReadOnlyList<string> cells;
            try
            {
                cells = await _rebacClient.GetManagedNodeIdsAsync(
                    supervisor.Guid,
                    KyntusRoleNames.Superviseur);
            }
            catch
            {
                // En cas d'indisponibilité Directory, ne jamais montrer la cellule
                // d'appartenance ni un ancien périmètre local.
                cells = [];
            }

            result = await _planningService.GetWeekOverviewForManagedCellsAsync(
                weekCode,
                supervisor.Id,
                cells);
        }
        else
        {
            result = await _planningService.GetWeekOverviewAsync(
                weekCode,
                seesAll ? null : authenticatedViewer?.Id ?? viewerUserId);
        }
        return Ok(result);
    }

    [HttpPost("{id:int}/consult")]
    public async Task<IActionResult> Consult(int id, [FromQuery] int userId)
    {
        try
        {
            await _planningService.RecordConsultationAsync(id, userId);
            return Ok(new { consulted = true });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpGet("auto-generate-settings")]
    public async Task<IActionResult> GetAutoGenerateSettings()
    {
        return Ok(await _planningService.GetAutoGenerateSettingsAsync());
    }

    [HttpPut("auto-generate-settings")]
    public async Task<IActionResult> SaveAutoGenerateSettings(
        [FromBody] AutoGenerateSettingsDto dto,
        [FromQuery] int? updatedByUserId = null)
    {
        if (await ForbidUnlessAsync(CapShiftConfigure) is { } denied) return denied;
        try
        {
            var result = await _planningService.SaveAutoGenerateSettingsAsync(dto, updatedByUserId);
            return Ok(result);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("auto-generate-settings/test-email")]
    public async Task<IActionResult> SendTestPlanningEmail(
        [FromBody] TestPlanningEmailRequest? body,
        CancellationToken ct)
    {
        if (await ForbidUnlessAsync(CapShiftConfigure) is { } denied) return denied;
        try
        {
            var settings = await _planningService.GetAutoGenerateSettingsAsync();
            var viewerId = await ResolvePlanningUserIdAsync();
            var user = viewerId is > 0 ? await _userService.GetUserByIdAsync(viewerId.Value) : null;

            var to = PlanningSenderAddress.NormalizeEmailOrNull(body?.To)
                ?? PlanningSenderAddress.NormalizeEmailOrNull(settings.SenderFromEmail)
                ?? PlanningSenderAddress.NormalizeEmailOrNull(user?.Email)
                ?? PlanningSenderAddress.NormalizeEmailOrNull(User.GetEmail());
            if (to is null)
                return BadRequest(new { message = "Indiquez une adresse de test ou renseignez l’adresse RH « De : »." });

            await _planningEmails.SendRequiredHtmlAsync(
                to,
                "Test mail Kyntus Planning",
                "<p>Envoi OK — Kyntus Planning.</p>",
                ct);
            return Ok(new { sent = true, to });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = FormatClientError(ex) });
        }
    }

    [HttpPost("week/{weekCode}/auto-generate")]
    public async Task<IActionResult> AutoGenerateWeek(
        string weekCode,
        [FromServices] IJournalActionsService journal,
        [FromQuery] bool force = false)
    {
        if (await ForbidUnlessAsync(CapGenerate) is { } denied) return denied;
        try
        {
            var actorId = await ResolvePlanningUserIdAsync();
            var result = await _planningService.AutoGenerateWeekAsync(weekCode, force, actorId);
            // v64 : journal d'actions.
            await journal.EnregistrerAsync(new JournalEvenement(
                "Planning", "Génération automatique", $"Plannings de la semaine {weekCode}", "WeeklyPlanning", weekCode,
                Details: force ? "Génération forcée (plannings existants remplacés)." : null));
            try
            {
                await _pendingAlerts.SendValidationRemindersAsync(weekCode);
            }
            catch
            {
                // rappel non bloquant
            }
            return Ok(result);
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = FormatClientError(ex) });
        }
    }

    /// <summary>Synthèse des demandes switch / exceptionnelles non traitées (scoped viewer).</summary>
    [HttpGet("pending-requests-summary")]
    public async Task<IActionResult> GetPendingRequestsSummary([FromQuery] int? authUserId = null)
    {
        int? viewerId = null;
        if (authUserId is > 0)
        {
            var user = await _userService.GetUserByAuthIdAsync(authUserId.Value);
            viewerId = user?.Id;
        }

        var summary = await _pendingAlerts.GetSummaryAsync(viewerId);
        return Ok(summary);
    }

    // ----------------------------------------------------
    // GÉNÉRATION
    // ----------------------------------------------------

    // POST api/planning/generate
    [HttpPost("generate")]
    public async Task<IActionResult> Generate([FromBody] GeneratePlanningDto dto)
    {
        if (await ForbidUnlessAsync(CapGenerate) is { } denied) return denied;
        try
        {
            var result = await _planningService.GeneratePlanningAsync(dto);
            return Ok(result);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = FormatClientError(ex) });
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = FormatClientError(ex) });
        }
    }

    // POST api/planning/generate-from-config
    [HttpPost("generate-from-config")]
    public async Task<IActionResult> GenerateFromConfig(
        [FromBody] GeneratePlanningFromConfigDto dto,
        [FromServices] IJournalActionsService journal)
    {
        if (await ForbidUnlessAsync(CapGenerate) is { } denied) return denied;
        if (await ForbidOutsidePerimeterAsync(dto.SubServiceId, CapGenerate) is { } outside) return outside;
        try
        {
            var result = await _planningService.GeneratePlanningFromConfigAsync(dto);
            // v64 : journal d'actions — génération / régénération tracée en bloc.
            await journal.EnregistrerAsync(new JournalEvenement(
                "Planning",
                dto.RegenerateFromDate is null ? "Génération" : "Régénération",
                $"Planning de la semaine {result.WeekCode} — {result.SubServiceName}",
                "WeeklyPlanning",
                result.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Nouvelles: new Dictionary<string, string?>
                {
                    ["Agents planifiés"] = result.Assignments.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    ["Statut"] = result.Status == "Published" ? "Validé (publié)" : "À valider (brouillon)",
                    ["Régénéré à partir du"] = dto.RegenerateFromDate?.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture),
                },
                Details: string.IsNullOrWhiteSpace(dto.RepublishReason) ? null : "Motif : " + dto.RepublishReason));
            return Ok(result);
        }
        catch (SupervisorModesPendingException ex)
        {
            var authUserId = User.GetAuthUserId();
            if (authUserId is > 0)
            {
                var user = await _userService.GetUserByAuthIdAsync(authUserId.Value);
                if (user != null)
                {
                    await _planningService.NotifyModeConfigPendingAsync(
                        user.Id,
                        authUserId.Value,
                        dto.WeekCode ?? string.Empty,
                        string.Empty,
                        ex.Message);
                }
            }

            // v52 : code stable — l'interface propose alors « Générer avec les modes repris ».
            return BadRequest(new { message = ex.Message, code = "MODES_EN_ATTENTE" });
        }
        catch (PlanningValidationException ex)
        {
            return BadRequest(new { message = ex.Message, anomalies = ex.Anomalies });
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = FormatClientError(ex) });
        }
    }

    // ----------------------------------------------------
    // PUBLICATION + OVERRIDE
    // ----------------------------------------------------

    // POST api/planning/5/publish
    [HttpPost("{id}/publish")]
    [Authorize]
    public async Task<IActionResult> Publish(int id, [FromQuery] int validatorId)
    {
        // Admin / RH (« Publier un planning ») : tous les plannings.
        // Superviseur (« Valider les plannings › Valider ») : uniquement ceux de son périmètre ;
        // sa validation publie le planning et déclenche l'envoi aux agents.
        if (await ForbidUnlessAsync(CapPublish) is not null)
        {
            if (await ForbidUnlessAsync(CapValidateSuperviseur) is { } denied) return denied;
            var viewerId = await ResolvePlanningUserIdAsync();
            if (viewerId is not > 0) return Forbid();
            var planning = await _planningService.GetPlanningByIdAsync(id);
            if (planning is null) return NotFound();
            try
            {
                await _planningService.EnsureViewerCanManageSubServiceAsync(viewerId.Value, planning.SubServiceId);
            }
            catch (UnauthorizedAccessException)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "Ce planning n'est pas dans votre périmètre." });
            }
            validatorId = viewerId.Value;
        }
        try
        {
            var result = await _planningService.PublishPlanningAsync(id, validatorId);
            return Ok(result);
        }
        catch (PlanningValidationException ex)
        {
            return BadRequest(new { message = ex.Message, anomalies = ex.Anomalies });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    // POST api/planning/5/enregistrer
    // v125 : « Enregistrer » — enregistre et valide le planning, sans prévenir les équipes.
    [HttpPost("{id:int}/enregistrer")]
    [Authorize]
    public async Task<IActionResult> Enregistrer(int id)
    {
        var (refus, userId) = await AutoriserValidationAsync(id);
        if (refus is not null) return refus;
        try
        {
            return Ok(await _planningService.EnregistrerPlanningAsync(id, userId));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    // POST api/planning/5/envoyer
    // v125 : « Envoyer les plannings » — prévient seulement les équipes d'un planning validé.
    [HttpPost("{id:int}/envoyer")]
    [Authorize]
    public async Task<IActionResult> Envoyer(int id)
    {
        var (refus, userId) = await AutoriserValidationAsync(id);
        if (refus is not null) return refus;
        try
        {
            return Ok(await _planningService.EnvoyerPlanningAsync(id, userId));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// v125 — Mêmes droits que la publication : Admin / RH (« Publier un planning ») partout,
    /// superviseur (« Valider les plannings ») sur son périmètre.
    /// </summary>
    private async Task<(IActionResult? Refus, int UserId)> AutoriserValidationAsync(int planningId)
    {
        var sousService = await SousServiceDuPlanningAsync(planningId);
        if (sousService is null) return (NotFound(new { message = "Planning introuvable." }), 0);
        var viewerId = await ResolvePlanningUserIdAsync();
        if (viewerId is not > 0) return (Forbid(), 0);
        if (await ForbidUnlessAsync(CapPublish) is null) return (null, viewerId.Value);
        if (await ForbidUnlessAsync(CapValidateSuperviseur) is { } denied) return (denied, 0);
        try
        {
            await _planningService.EnsureViewerCanManageSubServiceAsync(viewerId.Value, sousService.Value);
        }
        catch (UnauthorizedAccessException)
        {
            return (StatusCode(StatusCodes.Status403Forbidden, new { message = "Ce planning n'est pas dans votre périmètre." }), 0);
        }
        return (null, viewerId.Value);
    }

    // PUT api/planning/override
    [HttpPut("override")]
    public async Task<IActionResult> OverrideShift([FromBody] OverrideShiftDto dto)
    {
        if (await ForbidEcritureAsync(await SousServiceDeLAffectationAsync(dto?.ShiftAssignmentId ?? 0)) is { } refusEcriture) return refusEcriture;
        try
        {
            var result = await _planningService.OverrideShiftAsync(dto);
            return Ok(result);
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    // ----------------------------------------------------
    // GROUPES SAMEDI
    // ----------------------------------------------------

    // POST api/planning/saturday-groups/auto/3
    [HttpPost("saturday-groups/auto/{subServiceId}")]
    public async Task<IActionResult> AutoAssignGroups(int subServiceId)
    {
        if (await ForbidEcritureAsync(subServiceId) is { } refusEcriture) return refusEcriture;
        await _planningService.AutoAssignSaturdayGroupsAsync(subServiceId);
        return Ok(new { message = "Groupes samedi assign�s automatiquement." });
    }

    // POST api/planning/saturday-group
    [HttpPost("saturday-group")]
    public async Task<IActionResult> SetSaturdayGroup([FromBody] SetSaturdayGroupDto dto)
    {
        if (await ForbidEcritureAsync(await SousServiceDeLAgentAsync(dto?.UserId ?? 0)) is { } refusEcriture) return refusEcriture;
        await _planningService.SetSaturdayGroupAsync(dto);
        return Ok(new { message = "Groupe samedi configuré." });
    }

    // PUT api/planning/saturday-mode
    [HttpPut("saturday-mode")]
    public async Task<IActionResult> SetSaturdayWorkMode([FromBody] SetSaturdayWorkModeDto dto)
    {
        if (await ForbidEcritureAsync(await SousServiceDeLAgentAsync(dto?.UserId ?? 0)) is { } refusEcriture) return refusEcriture;
        try
        {
            await _planningService.SetSaturdayWorkModeAsync(dto);
            return Ok(new { message = "Mode samedi configuré." });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    // PUT api/planning/special-case
    [HttpPut("special-case")]
    public async Task<IActionResult> SetEmployeeSpecialCase([FromBody] SetEmployeeSpecialCaseDto dto)
    {
        if (await ForbidEcritureAsync(await SousServiceDeLAgentAsync(dto?.UserId ?? 0)) is { } refusEcriture) return refusEcriture;
        try
        {
            await _planningService.SetEmployeeSpecialCaseAsync(dto);
            return Ok(new { message = "Cas particulier enregistré." });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    // PUT api/planning/plateau-training
    [HttpPut("plateau-training")]
    public async Task<IActionResult> SetEmployeePlateauTraining([FromBody] SetEmployeePlateauTrainingDto dto)
    {
        if (await ForbidEcritureAsync(await SousServiceDeLAgentAsync(dto?.UserId ?? 0)) is { } refusEcriture) return refusEcriture;
        try
        {
            await _planningService.SetEmployeePlateauTrainingAsync(dto);
            return Ok(new { message = "Ticket formation plateau enregistré." });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    // GET api/planning/saturday-balance/3
    [HttpGet("saturday-balance/{subServiceId:int}")]
    public async Task<IActionResult> GetSaturdayBalance(int subServiceId)
    {
        var result = await _planningService.GetSaturdayBalanceAsync(subServiceId);
        return Ok(result);
    }

    // POST api/planning/saturday-balance/3/notify?authUserId=12
    [HttpPost("saturday-balance/{subServiceId:int}/notify")]
    public async Task<IActionResult> NotifySaturdayImbalance(
        int subServiceId,
        [FromQuery] int authUserId)
    {
        if (await ForbidEcritureAsync(subServiceId) is { } refusEcriture) return refusEcriture;
        if (authUserId <= 0)
            return BadRequest(new { message = "authUserId requis." });
        var count = await _planningService.NotifySaturdayImbalanceAsync(subServiceId, authUserId);
        return Ok(new { notified = count });
    }

    // GET api/planning/saturday-groups/3
    [HttpGet("saturday-groups/{subServiceId}")]
    public async Task<IActionResult> GetSaturdayGroups(int subServiceId)
    {
        var result = await _planningService.GetSaturdayGroupsAsync(subServiceId);
        return Ok(result);
    }

    // ----------------------------------------------------
    // VUE EMPLOY�
    // ----------------------------------------------------
    // VUE EMPLOY�
    // ----------------------------------------------------

    // ? DOIT �tre AVANT my/{weekCode}
    [HttpGet("my/current")]
    public async Task<IActionResult> GetMyCurrentPlanning([FromQuery] int userId)
    {
        var user = await _userService.GetUserByAuthIdAsync(userId);
        if (user is null)
            return NotFound(new { message = "Utilisateur introuvable." });

        // Pas de planning publié cette semaine ≠ erreur : 204 pour éviter un 404 bruyant côté UI.
        var result = await _planningService.GetMyCurrentPlanningAsync(user.Id);
        return result == null ? NoContent() : Ok(result);
    }

    [HttpGet("my/history")]
    public async Task<IActionResult> GetMyHistory([FromQuery] int userId)
    {
        var user = await _userService.GetUserByAuthIdAsync(userId);
        if (user is null)
            return Ok(new List<object>());

        var result = await _planningService.GetMyPlanningHistoryAsync(user.Id);
        return Ok(result);
    }

    /// <summary>Historique des plannings d'un agent (id planning interne) — superviseur / RH.</summary>
    [HttpGet("agent/{planningUserId:int}/history")]
    public async Task<IActionResult> GetAgentPlanningHistory(
        int planningUserId,
        [FromQuery] string? period = null,
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null)
    {
        var (rangeFrom, rangeTo) = Planning.Application.Common.PeriodRange.Resolve(
            period ?? "thisMonth", from, to);
        var result = await _planningService.GetAgentPlanningHistoryAsync(
            planningUserId, rangeFrom, rangeTo);
        return Ok(result);
    }

    [HttpGet("my/{weekCode}")]
    public async Task<IActionResult> GetMyPlanning(string weekCode, [FromQuery] int userId)
    {
        var user = await _userService.GetUserByAuthIdAsync(userId);
        if (user is null)
            return NotFound();

        var result = await _planningService.GetMyPlanningAsync(user.Id, weekCode);
        return result == null ? NotFound() : Ok(result);
    }
    // ----------------------------------------------------
    // NOTIFICATIONS DE PUBLICATION (persistées)
    // ----------------------------------------------------

    // GET api/planning/notifications?userId={authUserId}
    [HttpGet("notifications")]
    public async Task<IActionResult> GetMyNotifications([FromQuery] int userId)
    {
        var result = await _planningService.GetMyNotificationsAsync(userId);
        return Ok(result);
    }

    // POST api/planning/notifications/{id}/read?userId={authUserId}
    [HttpPost("notifications/{id:int}/read")]
    public async Task<IActionResult> MarkNotificationRead(int id, [FromQuery] int userId)
    {
        await _planningService.MarkNotificationReadAsync(id, userId);
        return NoContent();
    }

    // DELETE api/planning/notifications/{id}?userId={authUserId}
    // v109 — « Supprimer » : seulement sa propre notification (compte connecté = destinataire).
    [HttpDelete("notifications/{id:int}")]
    public async Task<IActionResult> DeleteNotification(int id, [FromQuery] int userId)
    {
        var connecte = User.GetAuthUserId();
        if (connecte is int c && c != userId) return Forbid();
        return await _planningService.DeleteNotificationAsync(id, userId) ? NoContent() : NotFound();
    }

    // POST api/planning/notifications/read-all?userId={authUserId}
    [HttpPost("notifications/read-all")]
    public async Task<IActionResult> MarkAllNotificationsRead([FromQuery] int userId)
    {
        await _planningService.MarkAllNotificationsReadAsync(userId);
        return NoContent();
    }

    // POST api/planning/comment
    [HttpPost("comment")]
    public async Task<IActionResult> SaveComment([FromBody] SavePlanningCommentDto dto)
    {
        if (await ForbidEcritureAsync(await SousServiceDuPlanningAsync(dto?.WeeklyPlanningId ?? 0)) is { } refusEcriture) return refusEcriture;
        try
        {
            var result = await _planningService.SaveCommentAsync(dto);
            return Ok(result);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    // DELETE api/planning/5/comment/3
    [HttpDelete("{planningId}/comment/{userId}")]
    public async Task<IActionResult> DeleteComment(int planningId, int userId)
    {
        if (await ForbidEcritureAsync(await SousServiceDuPlanningAsync(planningId)) is { } refusEcriture) return refusEcriture;
        await _planningService.DeleteCommentAsync(planningId, userId);
        return NoContent();
    }

    // GET api/planning/5/comments
    [HttpGet("{planningId}/comments")]
    public async Task<IActionResult> GetComments(int planningId)
    {
        var result = await _planningService.GetCommentsAsync(planningId);
        return Ok(result);
    }

    [HttpPut("override-break")]
    public async Task<IActionResult> OverrideBreak(
    [FromBody] OverrideBreakDto dto)
    {
        if (await ForbidEcritureAsync(dto is null ? null : await SousServiceDeLAffectationAsync(dto.ShiftAssignmentId)) is { } refusEcriture) return refusEcriture;
        try
        {
            var result = await _planningService.OverrideBreakAsync(dto);
            return Ok(result);
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
    // GET /api/planning/saturday-history/{subServiceId}/ytd?year=2026
    // (déclaré avant {weekCode} pour éviter que "ytd" soit capturé comme code semaine)
    [HttpGet("saturday-history/{subServiceId}/ytd")]
    public async Task<IActionResult> GetSaturdayYtd(int subServiceId, [FromQuery] int? year)
        => Ok(await _planningService.GetSaturdayYtdAsync(
            subServiceId,
            year ?? DateTime.UtcNow.Year));

    // GET /api/planning/saturday-history/{subServiceId}/{weekCode}
    [HttpGet("saturday-history/{subServiceId}/{weekCode}")]
    public async Task<IActionResult> GetSaturdayHistory(
        int subServiceId, string weekCode)
        => Ok(await _planningService.GetSaturdayHistoryAsync(subServiceId, weekCode));

    // POST /api/planning/saturday-history
    [HttpPost("saturday-history")]
    public async Task<IActionResult> SaveSaturdayHistory(
        [FromBody] SetSaturdayHistoryDto dto)
    {
        if (await ForbidEcritureAsync(dto?.SubServiceId) is { } refusEcriture) return refusEcriture;
        await _planningService.SaveSaturdayHistoryAsync(dto, true);
        return Ok(new { message = "Historique samedi sauvegardé." });
    }
    // PUT api/planning/override-saturday
    [HttpPut("override-saturday")]
    public async Task<IActionResult> OverrideSaturdayShift(
        [FromBody] OverrideSaturdayDto dto)
    {
        if (await ForbidEcritureAsync(dto is null ? null : dto.ShiftAssignmentId > 0 ? await SousServiceDeLAffectationAsync(dto.ShiftAssignmentId) : await SousServiceDuPlanningAsync(dto.WeeklyPlanningId)) is { } refusEcriture) return refusEcriture;
        try
        {
            var result = await _planningService.OverrideSaturdayShiftAsync(dto);
            return Ok(result);
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
    [HttpDelete("{planningId}/saturday/{userId}/off")]
    public async Task<IActionResult> SetSaturdayOff(int planningId, int userId)
    {
        if (await ForbidEcritureAsync(await SousServiceDuPlanningAsync(planningId)) is { } refusEcriture) return refusEcriture;
        try
        {
            await _planningService.SetSaturdayOffAsync(planningId, userId);
            return Ok(new { message = "Samedi mis � OFF." });
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = FormatClientError(ex) });
        }
    }

    /// <summary>
    /// EF/Npgsql wraps the real Postgres error. Surface the innermost message
    /// so the UI is not stuck on « See the inner exception for details ».
    /// </summary>
    internal static string FormatClientError(Exception ex)
    {
        var current = ex;
        while (current.InnerException is not null)
            current = current.InnerException;

        var leaf = current.Message ?? string.Empty;
        if (string.IsNullOrWhiteSpace(leaf) || ReferenceEquals(current, ex))
            return ex.Message;

        if (ex.Message.Contains("See the inner exception", StringComparison.OrdinalIgnoreCase))
            return leaf;

        if (ex.Message.Contains(leaf, StringComparison.Ordinal))
            return ex.Message;

        return $"{ex.Message} ({leaf})";
    }
}
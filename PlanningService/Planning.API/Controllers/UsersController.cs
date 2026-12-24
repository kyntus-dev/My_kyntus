using Kyntus.Iam;
using Kyntus.Identity.Jwt;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Planning.Application.Abstractions;
using Planning.Application.Abstractions.EmployeeImport;
using Planning.Application.DTOs;
using Planning.Application.Users;
using KyntusRoleNames = Kyntus.Messaging.Contracts.KyntusRoleNames;

namespace Planning.API.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class UsersController(
    IMediator mediator,
    IUserService userService,
    IEmployeeDocumentFieldQueryService documentFieldQuery,
    IPolicyEvaluator policyEvaluator,
    IAgentReaffectation reaffectation) : ControllerBase
{
    private const string MessageReaffectation =
        "Le changement de service est réservé aux rôles autorisés (« Réaffecter les agents » dans Accès par rôle).";

    /// <summary>Droit « rh.affectations » (Accès par rôle / par compte) ; l'Admin l'a toujours.</summary>
    private async Task<bool> PeutReaffecterAsync(string verbe, CancellationToken ct)
    {
        var role = User.GetAuthRole() ?? KyntusRoleNames.Employee;
        if (string.Equals(role, KyntusRoleNames.Admin, StringComparison.OrdinalIgnoreCase)) return true;
        var decision = await policyEvaluator.EvaluateAsync(
            new PolicyRequest(User.GetSubjectId() ?? Guid.Empty, role, $"rh.affectations.{verbe}", "platform"), ct);
        return decision.Allowed;
    }

    /// <summary>
    /// Auteur d'une réaffectation / activation. Admin et RH : toute l'entreprise. Autres rôles : selon
    /// le périmètre réglé dans « Accès par rôle » — « Toute l'entreprise » (Global) = n'importe quel agent
    /// vers n'importe quel service ; Pôle / Cellule / Service = son périmètre d'Organisation RH (v28).
    /// </summary>
    private async Task<ReaffectationAuteur> AuteurReaffectationAsync(CancellationToken ct, string droit = "rh.affectations")
    {
        var role = User.GetAuthRole() ?? KyntusRoleNames.Employee;
        var admin = string.Equals(role, KyntusRoleNames.Admin, StringComparison.OrdinalIgnoreCase);
        var rh = IsHrOrAdmin(role);
        // v29 : la réaffectation est ouverte à toute l'entreprise (tous les agents, tous les périmètres)
        // pour qui a le droit ; l'activation des comptes suit le périmètre d'« Accès par rôle ».
        var global = rh || droit == "rh.affectations" || await PorteeGlobaleAsync(role, droit, ct);
        return await reaffectation.ResoudreAsync(User.GetAuthUserId(), User.GetEmail(), global, ct, admin, rh);
    }

    /// <summary>Le droit est accordé au rôle avec le périmètre « Toute l'entreprise ».</summary>
    private async Task<bool> PorteeGlobaleAsync(string role, string droit, CancellationToken ct)
    {
        // Ressource fictive : seul le périmètre Global l'accepte (Pôle / Cellule / Service / Soi-même la refusent).
        foreach (var verbe in new[] { "Act", "View" })
        {
            var decision = await policyEvaluator.EvaluateAsync(
                new PolicyRequest(User.GetSubjectId() ?? Guid.Empty, role, $"{droit}.{verbe}", "platform", "toute-l-entreprise"), ct);
            if (decision.Allowed) return true;
        }
        return false;
    }

    /// <summary>Droit « rh.activation » (v26) : désactiver / réactiver les comptes de son périmètre.</summary>
    private async Task<bool> PeutActiverAsync(string verbe, CancellationToken ct)
    {
        var role = User.GetAuthRole() ?? KyntusRoleNames.Employee;
        if (string.Equals(role, KyntusRoleNames.Admin, StringComparison.OrdinalIgnoreCase)) return true;
        var decision = await policyEvaluator.EvaluateAsync(
            new PolicyRequest(User.GetSubjectId() ?? Guid.Empty, role, $"rh.activation.{verbe}", "platform"), ct);
        return decision.Allowed;
    }

    /// <summary>Comptes des agents du périmètre, actifs et désactivés.</summary>
    [HttpGet("reaffectations/comptes")]
    public async Task<ActionResult<IReadOnlyList<CompteAgentDto>>> ComptesPerimetre(CancellationToken ct)
    {
        if (!await PeutActiverAsync("View", ct) && !await PeutActiverAsync("Act", ct)) return Forbid();
        return Ok(await reaffectation.ComptesAsync(await AuteurReaffectationAsync(ct, "rh.activation"), ct));
    }

    /// <summary>Désactive (avec date de sortie) ou réactive le compte d'un agent du périmètre.</summary>
    [HttpPost("{id:int}/activation")]
    public async Task<ActionResult<CompteAgentDto>> ActiverCompte(int id, [FromBody] ActivationCompteRequest body, CancellationToken ct)
    {
        if (!await PeutActiverAsync("Act", ct))
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "L'activation des comptes est réservée aux rôles autorisés (« Activer / désactiver les comptes » dans Accès par rôle).",
            });
        try
        {
            return Ok(await reaffectation.ActiverCompteAsync(await AuteurReaffectationAsync(ct, "rh.activation"), id, body, ct));
        }
        catch (ReaffectationRefusException ex) when (ex.HorsPerimetre)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
        catch (ReaffectationRefusException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>Agents et services entre lesquels le demandeur peut réaffecter (son périmètre).</summary>
    [HttpGet("reaffectations/options")]
    public async Task<ActionResult<ReaffectationOptionsDto>> ReaffectationOptions(CancellationToken ct)
    {
        if (!await PeutReaffecterAsync("View", ct) && !await PeutReaffecterAsync("Act", ct)) return Forbid();
        return Ok(await reaffectation.OptionsAsync(await AuteurReaffectationAsync(ct), ct));
    }

    /// <summary>Responsabilités actuelles d'un responsable (pôles, cellules ou services) — v29.</summary>
    [HttpGet("{id:int}/reaffectation/responsabilites")]
    public async Task<ActionResult<ResponsabilitesDto>> Responsabilites(int id, CancellationToken ct)
    {
        if (!await PeutReaffecterAsync("View", ct) && !await PeutReaffecterAsync("Act", ct)) return Forbid();
        return Ok(await reaffectation.ResponsabilitesAsync(id, ct));
    }

    /// <summary>Historique des changements de service (périmètre du demandeur).</summary>
    [HttpGet("reaffectations")]
    public async Task<ActionResult<IReadOnlyList<ReaffectationDto>>> Reaffectations(
        [FromQuery] int? userId, [FromQuery] int? max, CancellationToken ct)
    {
        if (!await PeutReaffecterAsync("View", ct) && !await PeutReaffecterAsync("Act", ct)) return Forbid();
        return Ok(await reaffectation.HistoriqueAsync(await AuteurReaffectationAsync(ct), userId, max ?? 200, ct));
    }

    /// <summary>Réaffecte un agent dans un autre service (de A vers B), avec un motif.</summary>
    [HttpPost("{id:int}/reaffectation")]
    public async Task<ActionResult<ReaffectationDto>> Reaffecter(int id, [FromBody] ReaffectationRequest body, CancellationToken ct)
    {
        if (!await PeutReaffecterAsync("Act", ct))
            return StatusCode(StatusCodes.Status403Forbidden, new { message = MessageReaffectation });
        try
        {
            return Ok(await reaffectation.ReaffecterAsync(await AuteurReaffectationAsync(ct), id, body, ct));
        }
        catch (ReaffectationRefusException ex) when (ex.HorsPerimetre)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
        catch (ReaffectationRefusException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    private async Task<ActionResult?> DenyUnlessCanManageUsersAsync()
    {
        var role = User.GetAuthRole() ?? KyntusRoleNames.Employee;
        if (IsHrOrAdmin(role))
            return null;

        var subjectId = User.GetSubjectId() ?? Guid.Empty;
        var decision = await policyEvaluator.EvaluateAsync(
            new PolicyRequest(subjectId, role, "users:manage", "users", null));
        if (!decision.Allowed)
            return Forbid();
        return null;
    }

    /// <summary>
    /// v60 — Un administrateur restreint par le Super Admin ne peut ni créer un administrateur, ni donner
    /// le rôle Admin, ni modifier, réinitialiser ou désactiver le compte d'un administrateur : il ne
    /// pourrait sinon s'attribuer les droits qui lui ont été retirés. Sans restriction : inchangé.
    /// </summary>
    private async Task<ActionResult?> DenyAdminEscalationAsync(int? cibleId, int? nouveauRoleId, CancellationToken ct, bool toujours = false)
    {
        if (!KyntusAdminClaims.IsAdmin(User) || KyntusAdminClaims.IsSuperAdmin(User))
            return null;
        var subjectId = KyntusAdminClaims.SubjectId(User);
        var restrictions = HttpContext.RequestServices.GetService<IAdminRestrictionProvider>();
        if (subjectId is null || restrictions is null || !(await restrictions.GetAsync(subjectId.Value, ct)).Restricted)
            return null;

        var cibleAdmin = toujours;
        if (!cibleAdmin && cibleId is int id)
        {
            var cible = await userService.GetUserByIdAsync(id);
            cibleAdmin = cible is not null && EstRoleAdmin(cible.RoleName);
        }
        if (!cibleAdmin && nouveauRoleId is int roleId)
        {
            var roles = await HttpContext.RequestServices.GetRequiredService<IRoleService>().GetActiveRolesAsync(ct);
            cibleAdmin = roles.Any(r => r.Id == roleId && EstRoleAdmin(r.Name));
        }
        if (!cibleAdmin)
            return null;
        const string message = "Les comptes administrateurs ne sont pas modifiables avec votre compte.";
        return StatusCode(StatusCodes.Status403Forbidden, new { code = "ADMIN_RESTRICTED", error = message, message });
    }

    /// <summary>
    /// v60 — Le compte Super Admin n'est modifié, réinitialisé ou désactivé que par lui-même
    /// (AuthService le refuse aussi). Ne concerne que ce compte : rien ne change pour les autres.
    /// </summary>
    private async Task<ActionResult?> DenySuperAdminTargetAsync(int cibleId, CancellationToken ct)
    {
        if (KyntusAdminClaims.IsSuperAdmin(User))
            return null;
        var cible = await userService.GetUserByIdAsync(cibleId);
        if (cible is null || !EstRoleAdmin(cible.RoleName) || cible.AuthUserId is not int authUserId || authUserId <= 0)
            return null;
        try
        {
            var client = HttpContext.RequestServices.GetRequiredService<IHttpClientFactory>()
                .CreateClient("kyntus-auth-internal"); // = RoleService.AuthClient (clé interne Auth)
            var reponse = await client.GetFromJsonAsync<EstSuperAdminReponse>($"api/auth/users/from-planning/{authUserId}/super-admin", ct);
            if (reponse?.SuperAdmin != true)
                return null;
        }
        catch
        {
            // AuthService indisponible : il refusera de toute façon de modifier le compte Super Admin.
            return null;
        }
        // v191 — Super Admin invisible : pour les autres comptes, ce compte n'existe pas.
        return NotFound(new { message = $"Utilisateur {cibleId} introuvable." });
    }

    /// <summary>v191 — Le Super Admin n'apparaît dans les listes que pour lui-même.</summary>
    private async Task<List<UserDto>> SansSuperAdminAsync(IEnumerable<UserDto> users, CancellationToken ct)
    {
        var liste = users.ToList();
        if (KyntusAdminClaims.IsSuperAdmin(User) || liste.Count == 0)
            return liste;
        var connus = HttpContext.RequestServices.GetService<ISuperAdminsConnus>();
        if (connus is null)
            return liste;
        var (ids, _) = await connus.GetAsync(ct);
        return ids.Count == 0 ? liste : liste.Where(u => !ids.Contains(u.Id)).ToList();
    }

    private sealed record EstSuperAdminReponse(bool SuperAdmin);

    private static bool EstRoleAdmin(string? role) =>
        string.Equals(role?.Trim(), KyntusAdminClaims.AdminRole, StringComparison.OrdinalIgnoreCase);

    private static bool IsHrOrAdmin(string role) =>
        string.Equals(role, KyntusRoleNames.Admin, StringComparison.OrdinalIgnoreCase)
        || string.Equals(role, KyntusRoleNames.Rh, StringComparison.OrdinalIgnoreCase);

    private static bool IsScopedManager(string role) =>
        string.Equals(role, KyntusRoleNames.Superviseur, StringComparison.OrdinalIgnoreCase)
        || string.Equals(role, KyntusRoleNames.Manager, StringComparison.OrdinalIgnoreCase)
        || string.Equals(role, KyntusRoleNames.Coach, StringComparison.OrdinalIgnoreCase)
        || string.Equals(role, KyntusRoleNames.Rp, StringComparison.OrdinalIgnoreCase)
        || string.Equals(role, KyntusRoleNames.ChefDeProjet, StringComparison.OrdinalIgnoreCase)
        || string.Equals(role, KyntusRoleNames.ReferentTechnique, StringComparison.OrdinalIgnoreCase);

    private bool IsHrOrAdminConnected() =>
        IsHrOrAdmin(User.GetAuthRole() ?? string.Empty);

    /// <summary>v130 — Lecture de la fiche : périmètre habituel, ou responsable ajouté sur la fiche (v126).</summary>
    private async Task<bool> CanReadUserAsync(int targetUserId, CancellationToken ct)
    {
        if (await CanAccessUserAsync(targetUserId, ct)) return true;
        var authUserId = User.GetAuthUserId();
        return IsScopedManager(User.GetAuthRole() ?? string.Empty)
               && authUserId is > 0
               && await userService.EstResponsableAjouteAsync(authUserId.Value, targetUserId, ct);
    }

    private async Task<bool> CanAccessUserAsync(int targetUserId, CancellationToken ct)
    {
        if (IsHrOrAdminConnected())
            return true;

        if (!IsScopedManager(User.GetAuthRole() ?? string.Empty))
            return false;

        var authUserId = User.GetAuthUserId();
        return authUserId is > 0
            && await userService.CanSupervisorAccessUserAsync(
                authUserId.Value,
                targetUserId,
                ct);
    }

    [HttpGet]
    public async Task<ActionResult<List<UserDto>>> GetAllUsers(CancellationToken ct)
    {
        if (!IsHrOrAdminConnected())
        {
            if (!IsScopedManager(User.GetAuthRole() ?? string.Empty))
                return Forbid();

            var authUserId = User.GetAuthUserId();
            if (authUserId is not > 0)
                return Unauthorized();

            return Ok(await SansSuperAdminAsync(await userService.GetUsersForSupervisorAsync(
                authUserId.Value,
                ct), ct));
        }

        var users = await userService.GetAllUsersAsync();
        return Ok(await SansSuperAdminAsync(users, ct));
    }

    [HttpGet("by-subservice/{subServiceId}")]
    public async Task<ActionResult<List<UserDto>>> GetBySubService(
        int subServiceId,
        CancellationToken ct)
    {
        if (!IsHrOrAdminConnected())
        {
            if (!IsScopedManager(User.GetAuthRole() ?? string.Empty))
                return Forbid();

            var authUserId = User.GetAuthUserId();
            if (authUserId is not > 0)
                return Unauthorized();

            var allowed = await userService.CanSupervisorAccessSubServiceAsync(
                authUserId.Value,
                subServiceId,
                ct);

            if (!allowed)
                return Forbid();
        }

        var users = await userService.GetUsersBySubServiceAsync(subServiceId);
        return Ok(await SansSuperAdminAsync(users, ct));
    }

    [HttpGet("managers-by-subservice/{subServiceId}")]
    [RolesKyntus(KyntusRoleNames.Admin, KyntusRoleNames.Rh, KyntusRoleNames.Manager)]
    public async Task<ActionResult<List<UserDto>>> GetManagersBySubService(int subServiceId, CancellationToken ct)
    {
        var users = await mediator.Send(new GetManagersBySubServiceQuery(subServiceId), ct);
        return Ok(await SansSuperAdminAsync(users, ct));
    }

    [HttpPost("sync-to-conge")]
    [Authorize(Roles = "Admin,RH")]
    public async Task<IActionResult> SyncAllToConge()
    {
        await userService.SyncAllEmployesToCongeAsync();
        return Ok(new { message = "Synchronisation envoyée via RabbitMQ." });
    }

    [HttpPut("{id}/new-employee")]
    [RolesKyntus(KyntusRoleNames.Admin, KyntusRoleNames.Rh, KyntusRoleNames.Manager)]
    public async Task<IActionResult> SetNewEmployeeStatus(int id, [FromBody] SetNewEmployeeDto dto, CancellationToken ct)
    {
        var result = await mediator.Send(new SetNewEmployeeStatusCommand(id, dto), ct);
        if (result is null)
            return NotFound(new { message = "Employé introuvable." });
        return Ok(result);
    }

    [HttpGet("me")]
    public async Task<ActionResult<UserDto>> GetMe(CancellationToken ct)
    {
        var authUserId = User.GetAuthUserId();
        var email = User.GetEmail()?.Trim();
        if (authUserId is null or <= 0 && string.IsNullOrWhiteSpace(email))
            return Unauthorized(new { message = "Authentification requise." });

        var subjectId = User.GetSubjectId();
        var user = await userService.GetOrEnsureUserForAuthAsync(
            authUserId ?? 0,
            email,
            User.GetAuthRole(),
            subjectId,
            ct);

        if (user is null)
            return NotFound(new { message = "Utilisateur introuvable." });
        return Ok(user);
    }

    [HttpGet("by-auth/{authUserId:int}")]
    public async Task<ActionResult<UserDto>> GetByAuthId(int authUserId, CancellationToken ct)
    {
        var email = User.GetEmail()?.Trim();
        var user = await userService.GetOrEnsureUserForAuthAsync(
            authUserId,
            email,
            User.GetAuthRole(),
            User.GetSubjectId(),
            ct);
        if (user == null)
            return NotFound(new { message = "Utilisateur introuvable." });
        return Ok(user);
    }

    [HttpGet("by-guid/{guid:guid}/document-field-values")]
    [Authorize(Roles = "Admin,RH")]
    public async Task<ActionResult<EmployeeDocumentFieldValuesDto>> GetDocumentFieldValues(
        Guid guid,
        [FromQuery] string[]? includeKeys,
        CancellationToken ct)
    {
        var result = await documentFieldQuery.GetFieldValuesAsync(guid, includeKeys, ct);
        if (result is null)
            return NotFound(new { message = "Employé introuvable." });
        return Ok(result);
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<UserDto>> GetById(int id, CancellationToken ct)
    {
        if (!await CanReadUserAsync(id, ct))
            return Forbid();

        var user = await userService.GetUserByIdAsync(id);
        if (user == null || (await SansSuperAdminAsync([user], ct)).Count == 0)
            return NotFound(new { message = $"Utilisateur {id} introuvable." });
        return Ok(user);
    }

    [HttpPost]
    [Authorize(Roles = "Admin,RH")]
    public async Task<ActionResult<UserDto>> Create([FromBody] CreateUserDto dto)
    {
        if (await DenyUnlessCanManageUsersAsync() is { } denied) return denied;
        if (await DenyAdminEscalationAsync(null, dto.RoleId, HttpContext.RequestAborted) is { } escalade) return escalade;
        if (!ModelState.IsValid) return BadRequest(ModelState);
        try
        {
            var user = await userService.CreateUserAsync(dto);
            return CreatedAtAction(nameof(GetById), new { id = user.Id }, user);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { message = ex.Message });
        }
    }

    [HttpPut("{id}")]
    public async Task<ActionResult<UserDto>> Update(
        int id,
        [FromBody] UpdateUserDto dto,
        CancellationToken ct)
    {
        if (await DenyUnlessCanManageUsersAsync() is { } denied) return denied;
        if (!await CanAccessUserAsync(id, ct)) return Forbid();
        if (await DenyAdminEscalationAsync(id, dto.RoleId, ct) is { } escalade) return escalade;
        if (await DenySuperAdminTargetAsync(id, ct) is { } protege) return protege;
        if (!ModelState.IsValid) return BadRequest(ModelState);
        // Changer le service depuis la fiche demande le même droit que l'écran « Réaffectations ».
        var actuel = await userService.GetUserByIdAsync(id);
        if (actuel is not null && actuel.SubServiceId != dto.SubServiceId && !await PeutReaffecterAsync("Act", ct))
            return StatusCode(StatusCodes.Status403Forbidden, new { message = MessageReaffectation });
        try
        {
            var user = await userService.UpdateUserAsync(id, dto);
            if (user == null)
                return NotFound(new { message = $"Utilisateur {id} introuvable." });
            return Ok(user);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Ancienne « suppression » : désormais une désactivation (sortie). Rien n'est supprimé,
    /// pour garder plannings, congés, primes et historique.
    /// </summary>
    [HttpDelete("{id}")]
    public Task<IActionResult> Delete(int id, CancellationToken ct) =>
        SetActive(id, isActive: false, dateSortie: null, ct);

    /// <summary>Sortie d'un collaborateur : compte bloqué, données conservées.</summary>
    [HttpPost("{id}/deactivate")]
    public Task<IActionResult> Deactivate(int id, [FromBody] DeactivateUserRequest? body, CancellationToken ct) =>
        SetActive(id, isActive: false, body?.DateSortie, ct);

    /// <summary>Réintégration d'un collaborateur désactivé.</summary>
    [HttpPost("{id}/reactivate")]
    public Task<IActionResult> Reactivate(int id, CancellationToken ct) =>
        SetActive(id, isActive: true, dateSortie: null, ct);

    /// <summary>
    /// v67 — Suppression définitive d'un compte, distincte de la désactivation. Réservée à l'Admin et
    /// au RH (droit « Utilisateurs › Supprimer » ; un administrateur restreint ne supprime pas un
    /// administrateur ; le compte Super Admin et son propre compte ne se suppriment pas).
    /// Confirmation obligatoire : l'adresse e-mail du compte, recopiée. Règles de conservation : un
    /// compte auquel des données à garder sont rattachées est refusé (409) — rien n'est effacé, il
    /// reste à le désactiver. Traçabilité : l'identité du compte supprimé est inscrite au journal.
    /// </summary>
    [HttpPost("{id:int}/suppression-definitive")]
    [Authorize(Roles = "Admin,RH")]
    public async Task<IActionResult> SupprimerDefinitivement(
        int id,
        [FromBody] SuppressionDefinitiveRequest? body,
        [FromServices] IUtilisateurSuppressionDefinitive suppression,
        [FromServices] IJournalActionsService journal,
        CancellationToken ct)
    {
        if (!IsHrOrAdminConnected()) return Forbid();
        if (await DenyAdminEscalationAsync(id, null, ct) is { } escalade) return escalade;
        if (await DenySuperAdminTargetAsync(id, ct) is { } protege) return protege;
        var cible = await userService.GetUserByIdAsync(id);
        if (cible is null)
            return NotFound(new { message = $"Utilisateur {id} introuvable." });
        if (cible.AuthUserId is int cibleAuth && cibleAuth == User.GetAuthUserId())
            return BadRequest(new { message = "Vous ne pouvez pas supprimer votre propre compte." });
        // Le RH ne supprime pas un compte administrateur (géré par l'Admin / le Super Admin).
        if (!KyntusAdminClaims.IsAdmin(User) && EstRoleAdmin(cible.RoleName))
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "Un compte administrateur ne peut être supprimé que par un administrateur." });
        if (!SuppressionDefinitiveRegles.ConfirmationValide(body?.Confirmation, cible.Email))
            return BadRequest(new { message = "Confirmation incorrecte : recopiez l'adresse e-mail du compte pour le supprimer définitivement." });

        var resultat = await suppression.SupprimerDefinitivementAsync(id, ct);
        switch (resultat.Issue)
        {
            case SuppressionDefinitiveIssue.Introuvable:
                return NotFound(new { message = $"Utilisateur {id} introuvable." });
            case SuppressionDefinitiveIssue.DonneesAConserver:
                return Conflict(new
                {
                    code = "DONNEES_A_CONSERVER",
                    message = $"Suppression impossible : des données à conserver sont rattachées à ce compte ({string.Join(", ", resultat.Bloquants)}). "
                              + "Rien n'a été supprimé ; utilisez « Désactiver » pour bloquer le compte en gardant l'historique.",
                    bloquants = resultat.Bloquants,
                });
        }

        // Traçabilité : identité du compte supprimé (le journal n'est pas lié au compte et reste consultable).
        await journal.EnregistrerAsync(new JournalEvenement(
            "Employés",
            "Suppression définitive du compte",
            $"Compte supprimé — {resultat.Collaborateur}",
            "User",
            id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            null,
            resultat.Identite,
            null,
            "Compte, accès et réglages personnels supprimés définitivement (confirmation saisie)."), null, ct);
        return NoContent();
    }

    /// <summary>Annule une création incomplète (étape suivante en échec). Refusé après 30 minutes.</summary>
    [HttpPost("{id}/rollback-creation")]
    public async Task<IActionResult> RollbackCreation(int id, CancellationToken ct)
    {
        if (await DenyUnlessCanManageUsersAsync() is { } denied) return denied;
        try
        {
            return await userService.RollbackFailedCreationAsync(id, ct)
                ? NoContent()
                : NotFound(new { message = $"Utilisateur {id} introuvable." });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    private async Task<IActionResult> SetActive(int id, bool isActive, DateOnly? dateSortie, CancellationToken ct)
    {
        if (await DenyUnlessCanManageUsersAsync() is { } denied) return denied;
        if (!await CanAccessUserAsync(id, ct)) return Forbid();
        if (await DenyAdminEscalationAsync(id, null, ct) is { } escalade) return escalade;
        if (!isActive && await DenySuperAdminTargetAsync(id, ct) is { } protege) return protege;
        if (!isActive)
        {
            var target = await userService.GetUserByIdAsync(id);
            if (target is null)
                return NotFound(new { message = $"Utilisateur {id} introuvable." });
            if (target.AuthUserId is int targetAuth && targetAuth == User.GetAuthUserId())
                return BadRequest(new { message = "Vous ne pouvez pas désactiver votre propre compte." });
        }
        // v64 : la date de sortie effective n'est jamais un dimanche.
        if (!isActive && dateSortie is DateOnly sortieDemandee && sortieDemandee.DayOfWeek == DayOfWeek.Sunday)
            return BadRequest(new { message = $"La date de sortie ne peut pas être un dimanche ({sortieDemandee:dd/MM/yyyy})." });
        var found = await userService.SetUserActiveAsync(id, isActive, dateSortie, ct);
        if (!found)
            return NotFound(new { message = $"Utilisateur {id} introuvable." });
        return NoContent();
    }

    [HttpPost("reset-passwords/by-group")]
    [Authorize(Roles = "Admin,RH")]
    public async Task<ActionResult<ResetPasswordsByGroupResultDto>> ResetPasswordsByGroup(
        [FromBody] ResetPasswordsByGroupRequest request,
        CancellationToken ct)
    {
        if (await DenyUnlessCanManageUsersAsync() is { } denied) return denied;
        // v60 — Un groupe peut contenir des administrateurs : réservé aux administrateurs sans restriction.
        if (await DenyAdminEscalationAsync(null, null, ct, toujours: true) is { } escalade) return escalade;
        try
        {
            var result = await userService.ResetPasswordsByGroupAsync(request, ct);
            return Ok(result);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { message = ex.Message });
        }
    }

    [HttpPost("{id}/reset-password")]
    [Authorize(Roles = "Admin,RH")]
    public async Task<ActionResult<ResetPasswordResultDto>> ResetPassword(int id, CancellationToken ct)
    {
        if (await DenyUnlessCanManageUsersAsync() is { } denied) return denied;
        if (await DenyAdminEscalationAsync(id, null, ct) is { } escalade) return escalade;
        if (await DenySuperAdminTargetAsync(id, ct) is { } protege) return protege;
        try
        {
            var result = await userService.ResetPasswordAsync(id, ct);
            if (result is null)
                return NotFound(new { message = $"Utilisateur {id} introuvable." });
            return Ok(result);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { message = ex.Message });
        }
    }

    [HttpGet("check-email/{email}")]
    public async Task<ActionResult<bool>> CheckEmail(string email, [FromQuery] int? excludeId = null)
    {
        var isUnique = await userService.IsEmailUniqueAsync(email, excludeId);
        return Ok(new { isUnique });
    }

    [HttpPatch("{id}/contractual-level")]
    public async Task<ActionResult<UserDto>> UpdateContractualLevel(
        int id,
        [FromBody] UpdateContractualLevelDto dto,
        CancellationToken ct)
    {
        if (dto.Level is < 1 or > 3)
            return BadRequest(new { message = "Niveau contractuel invalide (1-3)." });

        var role = User.GetAuthRole() ?? KyntusRoleNames.Employee;
        var subjectId = User.GetSubjectId() ?? Guid.Empty;
        var hasIdentity = subjectId != Guid.Empty
            || User.GetAuthUserId() is > 0
            || !string.IsNullOrWhiteSpace(User.GetEmail());
        if (!hasIdentity && !IsHrOrAdmin(role))
            return Unauthorized();

        try
        {
            var user = await userService.UpdateContractualLevelAsync(id, dto.Level, subjectId, role, ct);
            if (user is null)
                return NotFound(new { message = $"Utilisateur {id} introuvable." });
            return Ok(user);
        }
        catch (UnauthorizedAccessException ex)
        {
            var message = string.IsNullOrWhiteSpace(ex.Message)
                ? "Modification du niveau non autorisée."
                : ex.Message;
            return StatusCode(StatusCodes.Status403Forbidden, new { message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
}

public sealed record DeactivateUserRequest(DateOnly? DateSortie);

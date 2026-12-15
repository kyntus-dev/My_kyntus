using System;
using System.Threading.Tasks;
using Kyntus.Iam;
using Kyntus.Identity.Jwt;
using Microsoft.AspNetCore.Mvc;
using Planning.Application.DTOs;
using Planning.Application.Abstractions;
using KyntusRoleNames = Kyntus.Messaging.Contracts.KyntusRoleNames;

namespace Planning.API.Controllers
{
    /// <summary>
    /// Contrats de travail. v117 : chacun ne voit que les contrats des agents de son périmètre
    /// (responsabilités inscrites dans Organisation RH) et les siens ; Admin, RH et « Voir les périmètres
    /// des autres encadrants » voient tout. Créer, modifier, supprimer, confirmer la période d'essai :
    /// « Contrats › Modifier » (Admin, RH, Superviseur par défaut), dans le même périmètre. Avant, ces routes
    /// ne vérifiaient rien : tout compte connecté lisait et modifiait tous les contrats.
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    public class ContractController : ControllerBase
    {
        private readonly IContractService _contractService;
        private readonly IPolicyEvaluator _policy;
        private readonly ICellulePlanningLookup _cellules;

        public ContractController(IContractService contractService, IPolicyEvaluator policy, ICellulePlanningLookup cellules)
        {
            _contractService = contractService;
            _policy = policy;
            _cellules = cellules;
        }

        private sealed record Lecteur(bool Global, int? Id, HashSet<int> Perimetre);

        private Lecteur? _lecteur;

        private async Task<bool> AutoriseAsync(string action, CancellationToken ct) =>
            (await _policy.EvaluateAsync(new PolicyRequest(User.GetSubjectId() ?? Guid.Empty, User.GetAuthRole() ?? KyntusRoleNames.Employee, action, "platform"), ct)).Allowed;

        private static bool EstAdminRh(string? role) =>
            string.Equals(role, KyntusRoleNames.Admin, StringComparison.OrdinalIgnoreCase) || string.Equals(role, KyntusRoleNames.Rh, StringComparison.OrdinalIgnoreCase);

        private async Task<Lecteur> LecteurAsync(CancellationToken ct)
        {
            if (_lecteur is not null) return _lecteur;
            // Appel d'un autre service (ex. Parrainage : situation d'emploi d'un candidat) : l'action
            // d'origine a déjà été autorisée par ce service.
            if (KyntusInternalHop.IsInternal(Request))
                return _lecteur = new Lecteur(true, null, new HashSet<int>());
            if (EstAdminRh(User.GetAuthRole()) || await AutoriseAsync("perimetre.global.View", ct))
                return _lecteur = new Lecteur(true, null, new HashSet<int>());
            var p = User.GetAuthUserId() is int a ? await _cellules.PerimetreDuCompteAsync(a, ct) : null;
            return _lecteur = new Lecteur(false, p?.Id, p?.Perimetre ?? new HashSet<int>());
        }

        /// <summary>Agents que le lecteur peut voir : lui-même et ceux des cellules de son périmètre.</summary>
        private async Task<HashSet<int>> AgentsVisiblesAsync(Lecteur l, IEnumerable<int> userIds, CancellationToken ct)
        {
            var cellules = await _cellules.DesAgentsAsync(userIds.Distinct().ToList(), ct);
            return cellules
                .Where(kv => kv.Key == l.Id || (kv.Value is int ss && l.Perimetre.Contains(ss)))
                .Select(kv => kv.Key)
                .ToHashSet();
        }

        private async Task<bool> VoitAgentAsync(int userId, CancellationToken ct)
        {
            var l = await LecteurAsync(ct);
            return l.Global || (await AgentsVisiblesAsync(l, [userId], ct)).Contains(userId);
        }

        /// <summary>Écriture : « Contrats › Modifier » (ou Admin / RH) et agent du périmètre ; sinon 403.</summary>
        private async Task<IActionResult?> RefusEcritureAsync(int userId, CancellationToken ct)
        {
            if (!EstAdminRh(User.GetAuthRole()) && !await AutoriseAsync("rh.contrats.Act", ct))
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "Droit « Contrats › Modifier » requis (Accès par rôle)." });
            if (!await VoitAgentAsync(userId, ct))
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "Cet agent n'est pas dans votre périmètre." });
            return null;
        }

        private ObjectResult HorsPerimetre() =>
            StatusCode(StatusCodes.Status403Forbidden, new { message = "Ce contrat n'est pas dans votre périmètre." });

        // ------------------------------------------------
        // CONTRATS
        // ------------------------------------------------

        // GET api/contract
        [HttpGet]
        public async Task<IActionResult> GetAll(CancellationToken ct)
        {
            var result = (await _contractService.GetAllContractsAsync()).ToList();
            var l = await LecteurAsync(ct);
            if (l.Global) return Ok(result);
            var visibles = await AgentsVisiblesAsync(l, result.Select(c => c.UserId), ct);
            return Ok(result.Where(c => visibles.Contains(c.UserId)).ToList());
        }

        // GET api/contract/{id}
        [HttpGet("{id}")]
        public async Task<IActionResult> GetById(int id, CancellationToken ct)
        {
            var result = await _contractService.GetContractByIdAsync(id);
            if (result == null) return NotFound();
            return await VoitAgentAsync(result.UserId, ct) ? Ok(result) : HorsPerimetre();
        }

        // GET api/contract/user/{userId}
        [HttpGet("user/{userId}")]
        public async Task<IActionResult> GetByUser(int userId, CancellationToken ct)
        {
            if (!await VoitAgentAsync(userId, ct)) return HorsPerimetre();
            var result = await _contractService.GetContractsByUserIdAsync(userId);
            return Ok(result);
        }

        // GET api/contract/employee/{employeeGuid}/employment-summary
        [HttpGet("employee/{employeeGuid:guid}/employment-summary")]
        public async Task<IActionResult> GetEmploymentSummary(Guid employeeGuid, CancellationToken ct)
        {
            var result = await _contractService.GetEmploymentSummaryByEmployeeGuidAsync(employeeGuid);
            if (result is null) return NotFound();
            return await VoitAgentAsync(result.UserId, ct) ? Ok(result) : HorsPerimetre();
        }

        // POST api/contract
        [HttpPost]
        public async Task<IActionResult> Create([FromBody] CreateContractDto dto, CancellationToken ct)
        {
            if (!ModelState.IsValid) return BadRequest(ModelState);
            if (await RefusEcritureAsync(dto.UserId, ct) is { } refus) return refus;

            var result = await _contractService.CreateContractAsync(dto);
            return CreatedAtAction(nameof(GetById), new { id = result.Id }, result);
        }

        // PUT api/contract/{id}
        [HttpPut("{id}")]
        public async Task<IActionResult> Update(int id, [FromBody] UpdateContractDto dto, CancellationToken ct)
        {
            var existant = await _contractService.GetContractByIdAsync(id);
            if (existant is null) return NotFound();
            if (await RefusEcritureAsync(existant.UserId, ct) is { } refus) return refus;
            var result = await _contractService.UpdateContractAsync(id, dto);
            return result == null ? NotFound() : Ok(result);
        }

        // DELETE api/contract/{id}
        [HttpDelete("{id}")]
        public async Task<IActionResult> Delete(int id, CancellationToken ct)
        {
            var existant = await _contractService.GetContractByIdAsync(id);
            if (existant is null) return NotFound();
            if (await RefusEcritureAsync(existant.UserId, ct) is { } refus) return refus;
            var success = await _contractService.DeleteContractAsync(id);
            return success ? NoContent() : NotFound();
        }

        // POST api/contract/{id}/confirm-probation — confirmation RH fin période d'essai
        [HttpPost("{id}/confirm-probation")]
        public async Task<IActionResult> ConfirmProbation(int id, CancellationToken ct)
        {
            var existant = await _contractService.GetContractByIdAsync(id);
            if (existant is null) return NotFound();
            if (await RefusEcritureAsync(existant.UserId, ct) is { } refus) return refus;
            try
            {
                var result = await _contractService.ConfirmProbationPeriodAsync(id);
                return result is null ? NotFound() : Ok(result);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        // ------------------------------------------------
        // NOTIFICATIONS
        // ------------------------------------------------

        // GET api/contract/notifications
        [HttpGet("notifications")]
        public async Task<IActionResult> GetNotifications()
        {
            var result = await _contractService.GetUnreadNotificationsAsync();
            return Ok(result);
        }

        // GET api/contract/notifications/count
        [HttpGet("notifications/count")]
        public async Task<IActionResult> GetNotificationsCount()
        {
            var count = await _contractService.GetUnreadNotificationsCountAsync();
            return Ok(new { count });
        }

        // PUT api/contract/notifications/{id}/read
        [HttpPut("notifications/{id}/read")]
        public async Task<IActionResult> MarkAsRead(int id)
        {
            await _contractService.MarkNotificationAsReadAsync(id);
            return NoContent();
        }

        // PUT api/contract/notifications/read-all
        [HttpPut("notifications/read-all")]
        public async Task<IActionResult> MarkAllAsRead()
        {
            await _contractService.MarkAllNotificationsAsReadAsync();
            return NoContent();
        }
    }
}
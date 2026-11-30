using EmployeeDirectory.Application.Abstractions;
using EmployeeDirectory.Application.Dtos;
using EmployeeDirectory.Domain.Entities;
using EmployeeDirectory.Infrastructure.Persistence;
using EmployeeDirectory.Infrastructure.Services;
using Kyntus.Messaging.Contracts;
using Kyntus.Messaging.Outbox;
using Microsoft.EntityFrameworkCore;
using DomainAssignmentKind = EmployeeDirectory.Domain.Enums.OrgAssignmentKind;
using DomainNodeLevel = EmployeeDirectory.Domain.Enums.OrgNodeLevel;

namespace EmployeeDirectory.UnitTests;

/// <summary>
/// v94 — « Lancer la réconciliation » ne retire plus de co-responsable, et les retraits passés se
/// réinscrivent à l'identique, sans rien retirer à personne.
/// </summary>
public class RestaurationReconciliationV94Tests : IDisposable
{
    private readonly DirectoryDbContext _db;
    private readonly DirectoryWriteService _write;
    private readonly CapturingOutbox _outbox = new();

    public RestaurationReconciliationV94Tests()
    {
        _db = new DirectoryDbContext(new DbContextOptionsBuilder<DirectoryDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _write = new DirectoryWriteService(
            _db, _outbox, new DirectoryHierarchyService(_db),
            new OrgStructuralRoleExclusivityService(_db, _outbox),
            new NoopPilotRotation(), new NoopHtelFusion());
    }

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task Deux_RP_sur_un_pole_le_RP_retire_est_reinscrit_et_l_autre_reste()
    {
        var ancien = Guid.NewGuid();
        var recent = Guid.NewGuid();
        Personne(ancien, KyntusRoleNames.ChefDeProjet, pole: "pole-client");
        Personne(recent, KyntusRoleNames.ChefDeProjet, pole: "pole-client");
        _db.OrgPoles.Add(new OrgPole { Id = "pole-client", Name = "Pôle client" });
        Inscrire(ancien, DomainAssignmentKind.ChefDeProjet, "pole-client", DomainNodeLevel.Pole, jours: -10);
        Inscrire(recent, DomainAssignmentKind.ChefDeProjet, "pole-client", DomainNodeLevel.Pole, jours: -1);
        _db.SaveChanges();

        // Ce que faisait le bouton jusqu'à la v93.
        Assert.Equal(1, await _write.DeduplicateActiveNodeIncumbentsAsync());
        Assert.False(await Actif(ancien, "pole-client"));

        var retraits = await _write.ListerRetraitsReconciliationAsync();
        var ligne = Assert.Single(retraits);
        Assert.Equal("a-reinscrire", ligne.Etat);
        Assert.Equal("Pôle client", ligne.Noeud);

        _outbox.Messages.Clear();
        var r = await _write.RestaurerRetraitsReconciliationAsync([Guid.Parse(ligne.HistoriqueId)], null);

        Assert.Equal(1, r.Reinscrits);
        Assert.True(await Actif(ancien, "pole-client"));
        Assert.True(await Actif(recent, "pole-client"));
        var msg = Assert.Single(_outbox.Messages.OfType<DirectoryAssignmentChangedMessage>());
        Assert.False(msg.Removed);
        Assert.Equal(ancien, msg.EmployeeId);

        // Une seconde fois : rien ne change.
        Assert.Equal("deja-reinscrit", Assert.Single(await _write.ListerRetraitsReconciliationAsync()).Etat);
        Assert.Equal(0, (await _write.RestaurerRetraitsReconciliationAsync([Guid.Parse(ligne.HistoriqueId)], null)).Reinscrits);
        Assert.Equal(2, await _db.OrgAssignments.CountAsync(a => a.NodeId == "pole-client" && a.EffectiveTo == null));
    }

    [Fact]
    public async Task Pilote_vide_par_la_reconciliation_retrouve_son_service()
    {
        Organisation();
        var ancien = Guid.NewGuid();
        var recent = Guid.NewGuid();
        Personne(ancien, KyntusRoleNames.Pilote, service: "svc-st");
        Personne(recent, KyntusRoleNames.Pilote, service: "svc-st");
        Inscrire(ancien, DomainAssignmentKind.Pilote, "svc-st", DomainNodeLevel.Service, jours: -10);
        Inscrire(recent, DomainAssignmentKind.Pilote, "svc-st", DomainNodeLevel.Service, jours: -1);
        _db.SaveChanges();

        await _write.DeduplicateActiveNodeIncumbentsAsync();
        var vide = await _db.Employees.AsNoTracking().FirstAsync(e => e.Id == ancien);
        Assert.Equal(KyntusRoleNames.Employee, vide.Role);
        Assert.Null(vide.ServiceId);

        var ligne = Assert.Single(await _write.ListerRetraitsReconciliationAsync());
        await _write.RestaurerRetraitsReconciliationAsync([Guid.Parse(ligne.HistoriqueId)], null);

        var remis = await _db.Employees.AsNoTracking().FirstAsync(e => e.Id == ancien);
        Assert.Equal(KyntusRoleNames.Pilote, remis.Role);
        Assert.Equal("svc-st", remis.ServiceId);
        Assert.Equal("cel-support", remis.CelluleId);
        Assert.Equal("pole-tech", remis.PoleId);
        Assert.True(await Actif(ancien, "svc-st"));
        Assert.True(await Actif(recent, "svc-st"));
    }

    [Fact]
    public async Task Pilote_place_ailleurs_depuis_ou_agent_inactif_ne_sont_pas_reinscrits()
    {
        Organisation();
        _db.OrgServices.Add(new OrgService { Id = "svc-bo", Name = "Back office", CelluleId = "cel-support" });
        var deplace = Guid.NewGuid();
        var parti = Guid.NewGuid();
        var titulaire = Guid.NewGuid();
        Personne(deplace, KyntusRoleNames.Pilote, service: "svc-st");
        Personne(parti, KyntusRoleNames.Pilote, service: "svc-st");
        Personne(titulaire, KyntusRoleNames.Pilote, service: "svc-st");
        Inscrire(deplace, DomainAssignmentKind.Pilote, "svc-st", DomainNodeLevel.Service, jours: -10);
        Inscrire(parti, DomainAssignmentKind.Pilote, "svc-st", DomainNodeLevel.Service, jours: -9);
        Inscrire(titulaire, DomainAssignmentKind.Pilote, "svc-st", DomainNodeLevel.Service, jours: -1);
        _db.SaveChanges();
        await _write.DeduplicateActiveNodeIncumbentsAsync();

        // Depuis : l'un est placé sur un autre service, l'autre a quitté l'entreprise.
        Inscrire(deplace, DomainAssignmentKind.Pilote, "svc-bo", DomainNodeLevel.Service, jours: 0);
        (await _db.Employees.FirstAsync(e => e.Id == parti)).IsActive = false;
        _db.SaveChanges();

        var retraits = await _write.ListerRetraitsReconciliationAsync();
        Assert.Equal("pilote-ailleurs", retraits.Single(r => r.PersonneId == deplace.ToString()).Etat);
        Assert.Equal("agent-inactif", retraits.Single(r => r.PersonneId == parti.ToString()).Etat);

        var r = await _write.RestaurerRetraitsReconciliationAsync(retraits.Select(x => Guid.Parse(x.HistoriqueId)).ToList(), null);
        Assert.Equal(0, r.Reinscrits);
        Assert.False(await Actif(deplace, "svc-st"));
        Assert.True(await Actif(deplace, "svc-bo"));
        Assert.False(await Actif(parti, "svc-st"));
    }

    private Task<bool> Actif(Guid employe, string noeud) =>
        _db.OrgAssignments.AnyAsync(a => a.EmployeeId == employe && a.NodeId == noeud && a.EffectiveTo == null);

    private void Organisation()
    {
        _db.OrgPoles.Add(new OrgPole { Id = "pole-tech", Name = "Pôle technique" });
        _db.OrgCellules.Add(new OrgCellule { Id = "cel-support", Name = "Support", PoleId = "pole-tech" });
        _db.OrgServices.Add(new OrgService { Id = "svc-st", Name = "Support technicien", CelluleId = "cel-support" });
        _db.SaveChanges();
    }

    private void Personne(Guid id, string role, string? pole = null, string? service = null)
    {
        _db.Employees.Add(new Employee
        {
            Id = id, Email = $"{id:N}@test.local", FirstName = "Test", LastName = id.ToString("N")[..6],
            Role = role, PoleId = pole, ServiceId = service, IsActive = true,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        });
        _db.SaveChanges();
    }

    private void Inscrire(Guid employe, DomainAssignmentKind kind, string noeud, DomainNodeLevel niveau, int jours) =>
        _db.OrgAssignments.Add(new OrgAssignment
        {
            Id = Guid.NewGuid(), Kind = kind, NodeId = noeud, NodeLevel = niveau, EmployeeId = employe,
            EffectiveFrom = DateTime.UtcNow.AddDays(jours),
        });

    private sealed class CapturingOutbox : IOutboxWriter
    {
        public List<object> Messages { get; } = [];

        public Task EnqueueAsync<T>(T message, string? aggregateId = null, string? correlationId = null, CancellationToken ct = default)
            where T : class
        {
            Messages.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class NoopPilotRotation : IPilotRotationTenureService
    {
        public Task BootstrapProjectedPilotsAsync(CancellationToken ct = default) => Task.CompletedTask;

        public Task<PilotRotationEligibilityDto> GetEligibilityAsync(Guid employeeId, string targetServiceId, CancellationToken ct = default) =>
            Task.FromResult(new PilotRotationEligibilityDto(true, true, null, null, null, null, 0));

        public Task ValidateRotationAsync(Guid employeeId, string targetServiceId, bool forceTenureOverride, string? reason, CancellationToken ct = default) =>
            Task.CompletedTask;

        public Task<IReadOnlyList<PilotRotationHistoryEntryDto>> GetRotationHistoryAsync(Guid employeeId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<PilotRotationHistoryEntryDto>>([]);

        public Task<IReadOnlyList<PilotRotationSummaryDto>> ListRotationSummariesAsync(
            string? serviceId,
            DateTime? from,
            DateTime? to,
            int? minRotations,
            int? maxRotations,
            string? sort,
            CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<PilotRotationSummaryDto>>([]);

        public Task ApplyRotationHrProfileAsync(Guid employeeId, string previousServiceId, CancellationToken ct = default) =>
            Task.CompletedTask;
    }

    private sealed class NoopHtelFusion : IHtelFusionService
    {
        public Task<IReadOnlyList<HtelTechnicienDto>> ListTechniciensAsync(bool? actifOnly = null, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<HtelTechnicienDto>>([]);

        public Task<HtelLiaisonsReportDto> GetLiaisonsAsync(CancellationToken ct = default) =>
            Task.FromResult(new HtelLiaisonsReportDto([], [], [], []));

        public Task<HtelSyncReportDto> SyncAsync(CancellationToken ct = default) =>
            Task.FromResult(new HtelSyncReportDto(0, 0, 0, 0, 0, 0));

        public Task<bool> LinkAsync(Guid employeeId, int idTechnicien, CancellationToken ct = default) =>
            Task.FromResult(true);

        public Task<bool> UnlinkAsync(Guid employeeId, CancellationToken ct = default) =>
            Task.FromResult(true);

        public Task ApplyLinkOnEmployeeAsync(Employee employee, int? explicitIdTechnicien, CancellationToken ct = default) =>
            Task.CompletedTask;
    }
}

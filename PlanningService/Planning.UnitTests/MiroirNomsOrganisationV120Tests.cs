using System.Reflection;
using Kyntus.Messaging.Contracts;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Planning.Application.DTOs;
using Planning.Application.Abstractions;
using Planning.Domain.Entities;
using Planning.Infrastructure.Messaging.Consumers;
using Planning.Infrastructure.Persistence;
using Planning.Infrastructure.Services;
using Xunit;

namespace Planning.UnitTests;

/// <summary>
/// v120 — Le miroir Planning (Réaffectations, plannings…) reprend les noms d'Organisation RH : un service
/// renommé « Support technicien » ne reste plus affiché « BTB », un pôle créé sans nom (« Pôle pole-… »)
/// prend le sien. La reprise depuis Prime ne touche pas aux noms.
/// </summary>
public class MiroirNomsOrganisationV120Tests
{
    private static async Task<AppDbContext> BaseAsync()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var floor = new Floor { Id = 1, Name = "Pôle pole-0c69151ee5a6", FloorNumber = 1, PrimePoleId = "p1" };
        var service = new Service { Id = 1, FloorId = 1, Floor = floor, Name = "BTB", Code = "C1", PrimeCelluleId = "c1" };
        db.Floors.Add(floor);
        db.Services.Add(service);
        db.SubServices.Add(new SubService { Id = 72, ServiceId = 1, Service = service, Name = "BTB", Code = "S1", PrimeServiceId = "s1" });
        await db.SaveChangesAsync();
        return db;
    }

    private static List<PrimeOrgPoleMirrorDto> Organisation() =>
    [
        new PrimeOrgPoleMirrorDto
        {
            Id = "p1", Name = "Pôle BTB",
            Cellules = [new PrimeOrgCelluleMirrorDto { Id = "c1", Name = "BtB", Services = [new PrimeOrgLeafServiceMirrorDto { Id = "s1", Name = " Support technicien " }] }],
        },
    ];

    private static PlanningOrgMirrorService Service(AppDbContext db) =>
        new(db, new ConfigurationBuilder().Build(), NullLogger<PlanningOrgMirrorService>.Instance);

    [Fact]
    public async Task Organisation_RH_fait_foi_pour_les_noms()
    {
        await using var db = await BaseAsync();
        var actions = await Service(db).SyncFromPrimeTreeAsync(Organisation(), CancellationToken.None, alignerNoms: true);

        Assert.Equal(3, actions);
        Assert.Equal("Pôle BTB", (await db.Floors.SingleAsync()).Name);
        Assert.Equal("BtB", (await db.Services.SingleAsync()).Name);
        var sub = await db.SubServices.SingleAsync();
        Assert.Equal("Support technicien", sub.Name);
        Assert.Equal(72, sub.Id); // même service : affectations et plannings conservés
        Assert.Equal(0, await Service(db).SyncFromPrimeTreeAsync(Organisation(), CancellationToken.None, alignerNoms: true));
    }

    [Fact]
    public async Task Reprise_Prime_inchangee_noms_conserves()
    {
        await using var db = await BaseAsync();
        await Service(db).SyncFromPrimeTreeAsync(Organisation());
        Assert.Equal("BTB", (await db.SubServices.SingleAsync()).Name);
    }

    [Fact]
    public void Nom_vide_jamais_applique()
    {
        Assert.Null(PlanningOrgMirrorService.NomOrganisation("  "));
        Assert.Equal("Back office", PlanningOrgMirrorService.NomOrganisation(" Back office "));
        Assert.Equal(100, PlanningOrgMirrorService.NomOrganisation(new string('x', 150))!.Length);
    }

    // ── Enregistrement dans Organisation RH → Planning suit tout seul (message de renommage) ──────────

    private static PlanningDirectoryOrgProjectionConsumer Consommateur(AppDbContext db) =>
        new(db, DispatchProxy.Create<IUserService, Neutre>(), NullLogger<PlanningDirectoryOrgProjectionConsumer>.Instance);

    private static ConsumeContext<DirectoryOrgNodeChangedMessage> Contexte(DirectoryOrgNodeChangedMessage m)
    {
        var ctx = DispatchProxy.Create<ConsumeContext<DirectoryOrgNodeChangedMessage>, Neutre>();
        ((Neutre)(object)ctx).Message = m;
        return ctx;
    }

    [Fact]
    public async Task Renommage_avec_parent_applique_tout_de_suite()
    {
        await using var db = await BaseAsync();
        await Consommateur(db).Consume(Contexte(new DirectoryOrgNodeChangedMessage
        {
            NodeId = "s1", Name = "Support technicien", Level = OrgNodeLevel.Service, ParentNodeId = "c1",
        }));
        Assert.Equal("Support technicien", (await db.SubServices.SingleAsync()).Name);
    }

    [Fact]
    public async Task Renommage_sans_parent_applique_quand_meme_rattachement_inchange()
    {
        await using var db = await BaseAsync();
        var c = Consommateur(db);
        await c.Consume(Contexte(new DirectoryOrgNodeChangedMessage { NodeId = "c1", Name = "BtB", Level = OrgNodeLevel.Cellule }));
        await c.Consume(Contexte(new DirectoryOrgNodeChangedMessage { NodeId = "s1", Name = "Support technicien", Level = OrgNodeLevel.Service }));
        Assert.Equal("BtB", (await db.Services.SingleAsync()).Name);
        var sub = await db.SubServices.SingleAsync();
        Assert.Equal("Support technicien", sub.Name);
        Assert.Equal(1, sub.ServiceId);
    }

    /// <summary>Proxy neutre : message et jeton d'annulation pour MassTransit, valeurs par défaut sinon.</summary>
    public class Neutre : DispatchProxy
    {
        public object? Message { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod is null) return null;
            if (targetMethod.Name == "get_Message") return Message;
            if (targetMethod.Name == "get_CancellationToken") return CancellationToken.None;
            var type = targetMethod.ReturnType;
            if (type == typeof(Task)) return Task.CompletedTask;
            return type.IsValueType && type != typeof(void) ? Activator.CreateInstance(type) : null;
        }
    }
}

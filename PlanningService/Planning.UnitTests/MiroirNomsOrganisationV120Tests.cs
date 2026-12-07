using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Planning.Application.DTOs;
using Planning.Domain.Entities;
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
}

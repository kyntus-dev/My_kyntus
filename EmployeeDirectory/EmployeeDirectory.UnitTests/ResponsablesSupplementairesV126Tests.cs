using EmployeeDirectory.Domain.Entities;
using EmployeeDirectory.Infrastructure.Persistence;
using EmployeeDirectory.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace EmployeeDirectory.UnitTests;

/// <summary>
/// v126 — Plusieurs chefs de projet / superviseurs / référents sur une fiche : le principal est inchangé (N+1,
/// primes), les ajoutés voient l'agent et agissent sur lui (ReBAC : congés, présences…).
/// </summary>
public class ResponsablesSupplementairesV126Tests
{
    private static readonly Guid Principal = Guid.NewGuid();
    private static readonly Guid Ajoute = Guid.NewGuid();
    private static readonly Guid Autre = Guid.NewGuid();

    [Fact]
    public void Principal_jamais_dans_les_ajoutes_et_doublons_retires()
    {
        var r = ResponsablesSupplementaires.Depuis([Principal, Ajoute, Ajoute, Guid.Empty], null, null, chefDeProjetPrincipal: Principal);
        Assert.Equal(new[] { Ajoute }, r.ChefsDeProjet);
        Assert.True(r.Contient(Ajoute));
        Assert.False(r.Contient(Principal));
    }

    [Fact]
    public void Json_aller_retour_et_lecture_tolerante()
    {
        var json = ResponsablesSupplementaires.Depuis(null, [Ajoute], [Autre]).EnJson();
        var r = ResponsablesSupplementaires.Lire(json);
        Assert.Equal(new[] { Ajoute }, r.Superviseurs);
        Assert.Equal(new[] { Autre }, r.ReferentsTechniques);
        Assert.Null(ResponsablesSupplementaires.Depuis(null, null, null).EnJson());
        Assert.True(ResponsablesSupplementaires.Lire("pas du json").EstVide);
        Assert.True(ResponsablesSupplementaires.Lire(null).EstVide);
    }

    [Fact]
    public async Task Responsable_ajoute_voit_et_agit_sans_affectation_le_principal_inchange()
    {
        var db = new DirectoryDbContext(new DbContextOptionsBuilder<DirectoryDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var agent = new Employee
        {
            Id = Guid.NewGuid(), Email = "agent@x.ma", FirstName = "A", LastName = "Agent", Role = "Pilote", IsActive = true,
            SuperviseurId = Principal, ParentId = Principal,
            ResponsablesSupplementaires = ResponsablesSupplementaires.Depuis(null, [Ajoute], null, superviseurPrincipal: Principal).EnJson(),
        };
        db.Employees.Add(agent);
        await db.SaveChangesAsync();
        var rebac = new OrgResponsibilityResolver(db);

        Assert.Contains(agent.Id, await rebac.GetManagedEmployeeIdsAsync(Ajoute));
        Assert.True(await rebac.CanActOnAsync(Ajoute, agent.Id));
        Assert.False(await rebac.CanActOnAsync(Autre, agent.Id));
        Assert.Equal(Principal, agent.ParentId); // N+1 inchangé
    }
}

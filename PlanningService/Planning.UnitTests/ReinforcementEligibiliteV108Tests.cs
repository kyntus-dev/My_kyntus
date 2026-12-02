using System.Globalization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Planning.Application.DTOs.Planning;
using Planning.Domain.Entities;
using Planning.Domain.Enums;
using Planning.Infrastructure.Hubs;
using Planning.Infrastructure.Persistence;
using Planning.Infrastructure.Services;

namespace Planning.UnitTests;

/// <summary>
/// v108 — Renfort du samedi publié aux pilotes concernés : mêmes règles que la génération du planning
/// (samedi OFF sans ligne dans la grille, période sous contrat, congés, postes de production, G1/G2).
/// </summary>
public class ReinforcementEligibiliteV108Tests
{
    private static AppDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static PlanningReinforcementRequestService CreateService(AppDbContext db) =>
        new(db, new FakePlanningHubContext(), NullLogger<PlanningReinforcementRequestService>.Instance,
            new PlanningPerimeterResolver(db));

    private static DateOnly ProchainSamedi()
    {
        var d = DateOnly.FromDateTime(DateTime.Today);
        return d.AddDays(((int)DayOfWeek.Saturday - (int)d.DayOfWeek + 7) % 7);
    }

    private static string CodeSemaine(DateOnly samedi)
    {
        var dt = samedi.AddDays(-5).ToDateTime(TimeOnly.MinValue);
        return $"{ISOWeek.GetYear(dt)}-W{ISOWeek.GetWeekOfYear(dt):D2}";
    }

    private static async Task BaseAsync(AppDbContext db)
    {
        db.Roles.AddRange(new Role { Id = 1, Name = "Admin" }, new Role { Id = 2, Name = "Pilote" }, new Role { Id = 3, Name = "Superviseur" });
        db.Floors.Add(new Floor { Id = 1, Name = "Floor 1", FloorNumber = 1 });
        db.Services.Add(new Service { Id = 1, FloorId = 1, Name = "Svc", Code = "S1" });
        db.SubServices.Add(new SubService { Id = 1, ServiceId = 1, Name = "Support technicien", Code = "ST" });
        db.Users.Add(Agent(1, roleId: 1, level: 3));
        db.SubServiceShiftConfigs.Add(new SubServiceShiftConfig
        {
            Id = 1, SubServiceId = 1, Label = "8h", StartTime = new TimeOnly(8, 0), WorkHours = 8,
            RequiredCount = 2, DisplayOrder = 1, IsTemplate = true,
        });
        await db.SaveChangesAsync();
    }

    private static User Agent(int id, int roleId = 2, int level = 2, int? mode = (int)SaturdayWorkMode.AlternatingFullDay) => new()
    {
        Id = id, FirstName = $"A{id}", LastName = "Test", Email = $"a{id}@test.ma", RoleId = roleId, IsActive = true,
        SubServiceId = 1, Level = level, SaturdayWorkMode = mode, PasswordHash = "x", HireDate = DateTime.UtcNow.AddYears(-1),
    };

    /// <summary>Planning généré : lundi pour tous, samedi seulement pour ceux qui travaillent (comme la génération).</summary>
    private static void Grille(AppDbContext db, DateOnly samedi, int[] tous, int[] travaillentSamedi)
    {
        var lundi = samedi.AddDays(-5);
        db.WeeklyPlannings.Add(new WeeklyPlanning { Id = 1, SubServiceId = 1, WeekCode = CodeSemaine(samedi), WeekStartDate = lundi, Status = PlanningStatus.Draft });
        foreach (var u in tous)
            db.ShiftAssignments.Add(new ShiftAssignment
            {
                WeeklyPlanningId = 1, UserId = u, AssignedDate = lundi, DayOfWeek = DayOfWeekEnum.Monday, SubServiceShiftConfigId = 1,
            });
        foreach (var u in travaillentSamedi)
            db.ShiftAssignments.Add(new ShiftAssignment
            {
                WeeklyPlanningId = 1, UserId = u, AssignedDate = samedi, DayOfWeek = DayOfWeekEnum.Saturday, IsSaturday = true, SubServiceShiftConfigId = 1,
            });
    }

    private static Task<PlanningReinforcementRequestDto> CreerAsync(AppDbContext db, DateOnly samedi) =>
        CreateService(db).CreateAsync(1, new CreatePlanningReinforcementRequestDto
        {
            SubServiceId = 1, SaturdayDate = samedi, SlotsNeeded = 4, Reason = "Pour le renfort du samedi",
        });

    [Fact]
    public async Task Planning_genere_les_pilotes_OFF_sans_ligne_samedi_sont_appeles()
    {
        await using var db = CreateDb();
        await BaseAsync(db);
        var samedi = ProchainSamedi();
        db.Users.AddRange(Agent(10), Agent(11), Agent(12), Agent(13));
        Grille(db, samedi, tous: [10, 11, 12, 13], travaillentSamedi: [11, 13]);
        await db.SaveChangesAsync();

        var d = await CreerAsync(db, samedi);

        Assert.Equal(new[] { 10, 12 }, d.Volunteers.Select(v => v.UserId).OrderBy(x => x));
    }

    [Fact]
    public async Task Hors_contrat_conge_demi_journee_et_hors_production_ne_sont_pas_appeles()
    {
        await using var db = CreateDb();
        await BaseAsync(db);
        var samedi = ProchainSamedi();
        db.Users.AddRange(
            Agent(20),                                                    // OFF → appelé
            Agent(21),                                                    // sorti la veille
            Agent(22),                                                    // entre après ce samedi
            Agent(23),                                                    // en congé validé
            Agent(24, level: 1, mode: (int)SaturdayWorkMode.EveryHalfDay), // tous les samedis en demi-journée
            Agent(25, roleId: 3));                                        // superviseur : pas dans le planning
        db.UserHrProfiles.AddRange(
            new UserHrProfile { UserId = 21, DateEntree = samedi.AddYears(-1), DateSortie = samedi.AddDays(-1) },
            new UserHrProfile { UserId = 22, DateEntree = samedi.AddDays(2) });
        db.Conges.Add(new Conge { UserId = 23, StartDate = samedi.AddDays(-1), EndDate = samedi.AddDays(1), Status = CongeStatus.Approved, Reason = "CP" });
        Grille(db, samedi, tous: [20, 21, 23, 24], travaillentSamedi: [24]);
        await db.SaveChangesAsync();

        var d = await CreerAsync(db, samedi);

        Assert.Equal(new[] { 20 }, d.Volunteers.Select(v => v.UserId));
    }

    [Fact]
    public async Task Sans_grille_le_groupe_G1_G2_prime_sur_l_historique_comme_la_generation()
    {
        await using var db = CreateDb();
        await BaseAsync(db);
        var samedi = ProchainSamedi();
        var groupe = AlternanceSamedi.GroupePourSemaine(samedi.AddDays(-5));
        var autre = groupe == 1 ? 2 : 1;
        db.Users.AddRange(Agent(30), Agent(31));
        // 30 : groupe du samedi (travaille), bien que l'historique (a travaillé samedi dernier) le dise OFF ; 31 : autre groupe (OFF).
        db.SaturdayGroups.AddRange(new SaturdayGroup { UserId = 30, GroupNumber = groupe }, new SaturdayGroup { UserId = 31, GroupNumber = autre });
        db.SaturdayHistories.Add(new SaturdayHistory { UserId = 30, SubServiceId = 1, WeekCode = AlternanceSamedi.SemainePrecedente(CodeSemaine(samedi)), WorkedSaturday = true });
        await db.SaveChangesAsync();

        var d = await CreerAsync(db, samedi);

        Assert.Equal(new[] { 31 }, d.Volunteers.Select(v => v.UserId));
    }

    [Fact]
    public async Task Personne_a_appeler_le_message_dit_pourquoi()
    {
        await using var db = CreateDb();
        await BaseAsync(db);
        var samedi = ProchainSamedi();
        db.Users.AddRange(Agent(40), Agent(41), Agent(42, level: 1, mode: (int)SaturdayWorkMode.EveryHalfDay));
        Grille(db, samedi, tous: [40, 41, 42], travaillentSamedi: [40, 41, 42]);
        await db.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => CreerAsync(db, samedi));

        Assert.Contains("3 pilotes", ex.Message);
        Assert.Contains("2 travaillent déjà ce samedi", ex.Message);
        Assert.Contains("1 travaille tous les samedis en demi-journée", ex.Message);
    }

    [Theory]
    [InlineData(true, false, false, EligibiliteRenfort.Grille.Off, false, EligibiliteRenfort.Motif.Eligible)]
    [InlineData(true, false, false, EligibiliteRenfort.Grille.Travaille, false, EligibiliteRenfort.Motif.TravailleCeSamedi)]
    [InlineData(true, false, false, EligibiliteRenfort.Grille.PasDeGrille, true, EligibiliteRenfort.Motif.TravailleCeSamedi)]
    [InlineData(true, false, false, EligibiliteRenfort.Grille.PasDeGrille, false, EligibiliteRenfort.Motif.Eligible)]
    [InlineData(false, false, false, EligibiliteRenfort.Grille.Off, false, EligibiliteRenfort.Motif.HorsContrat)]
    [InlineData(true, true, false, EligibiliteRenfort.Grille.Off, false, EligibiliteRenfort.Motif.ChaqueSamediDemiJournee)]
    [InlineData(true, false, true, EligibiliteRenfort.Grille.Off, false, EligibiliteRenfort.Motif.Conge)]
    [InlineData(true, false, false, EligibiliteRenfort.Grille.Ferie, false, EligibiliteRenfort.Motif.Ferie)]
    public void Regles(bool contrat, bool demiJournee, bool conge, EligibiliteRenfort.Grille grille, bool rotation, EligibiliteRenfort.Motif attendu) =>
        Assert.Equal(attendu, EligibiliteRenfort.Evaluer(contrat, demiJournee, conge, grille, rotation));

    [Fact]
    public void Lecture_de_la_grille()
    {
        var aucune = Enumerable.Empty<(bool, bool, bool)>();
        Assert.Equal(EligibiliteRenfort.Grille.PasDeGrille, EligibiliteRenfort.LireGrille(false, true, aucune));
        Assert.Equal(EligibiliteRenfort.Grille.Off, EligibiliteRenfort.LireGrille(true, true, aucune));
        Assert.Equal(EligibiliteRenfort.Grille.PasDeGrille, EligibiliteRenfort.LireGrille(true, false, aucune));
        Assert.Equal(EligibiliteRenfort.Grille.Travaille, EligibiliteRenfort.LireGrille(true, true, [(true, false, false)]));
        Assert.Equal(EligibiliteRenfort.Grille.Off, EligibiliteRenfort.LireGrille(true, true, [(false, false, false)]));
        Assert.Equal(EligibiliteRenfort.Grille.Conge, EligibiliteRenfort.LireGrille(true, true, [(false, true, false)]));
    }

    private sealed class FakePlanningHubContext : IHubContext<PlanningHub>
    {
        public IHubClients Clients { get; } = new FakeClients();
        public IGroupManager Groups { get; } = new FakeGroups();

        private sealed class FakeClients : IHubClients
        {
            public IClientProxy All => new FakeProxy();
            public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => new FakeProxy();
            public IClientProxy Client(string connectionId) => new FakeProxy();
            public IClientProxy Clients(IReadOnlyList<string> connectionIds) => new FakeProxy();
            public IClientProxy Group(string groupName) => new FakeProxy();
            public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => new FakeProxy();
            public IClientProxy Groups(IReadOnlyList<string> groupNames) => new FakeProxy();
            public IClientProxy User(string userId) => new FakeProxy();
            public IClientProxy Users(IReadOnlyList<string> userIds) => new FakeProxy();
        }

        private sealed class FakeGroups : IGroupManager
        {
            public Task AddToGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default)
                => Task.CompletedTask;
            public Task RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default)
                => Task.CompletedTask;
        }

        private sealed class FakeProxy : IClientProxy
        {
            public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
                => Task.CompletedTask;
        }
    }
}

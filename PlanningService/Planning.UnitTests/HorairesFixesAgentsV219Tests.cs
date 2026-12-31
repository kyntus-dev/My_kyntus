using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Planning.Application.DTOs.Planning;
using Planning.Domain.Entities;
using Planning.Domain.Enums;
using Planning.Infrastructure.Hubs;
using Planning.Infrastructure.Persistence;
using Planning.Infrastructure.Services;
using Xunit;

namespace Planning.UnitTests;

/// <summary>v219 — Horaire fixe par agent : toujours appliqué, sans arrêter la rotation des autres.</summary>
public class HorairesFixesAgentsV219Tests
{
    private static readonly DateOnly Lundi = new(2027, 1, 11);
    private static TimeOnly H(int h, int m = 0) => new(h, m);

    private static async Task<(AppDbContext Db, PlanningService Svc)> CelluleAsync()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Roles.Add(new Role { Id = 1, Name = "Pilote" });
        db.Floors.Add(new Floor { Id = 1, Name = "Floor 1", FloorNumber = 1 });
        db.Services.Add(new Service { Id = 1, FloorId = 1, Name = "Svc", Code = "S1" });
        db.SubServices.Add(new SubService { Id = 1, ServiceId = 1, Name = "Support technicien", Code = "ST" });
        for (var i = 1; i <= 8; i++)
            db.Users.Add(new User { Id = i, FirstName = $"P{i}", LastName = "Test", Email = $"p{i}@test.ma", RoleId = 1, IsActive = true, SubServiceId = 1, Level = 2, PasswordHash = "x", HireDate = DateTime.UtcNow.AddYears(-2) });
        await db.SaveChangesAsync();
        var svc = new PlanningService(db, new Hub(), new PlanningPerimeterResolver(db));
        await svc.SaveShiftTemplateAsync(new SaveShiftConfigDto
        {
            SubServiceId = 1,
            Shifts = new[] { 8, 9, 10, 11 }.Select((h, i) => new ShiftConfigItemDto
            { Label = $"Shift {i + 1}", StartTime = $"{h:00}:00", WorkHours = 8, BreakDurationMinutes = 60, RequiredCount = 2, DisplayOrder = i + 1 }).ToList(),
        });
        return (db, svc);
    }

    private static async Task<List<ShiftAssignment>> GenererAsync(AppDbContext db, PlanningService svc, int semaine)
    {
        var lundi = Lundi.AddDays(7 * semaine);
        var code = $"2027-W{2 + semaine:00}";
        var planning = await db.WeeklyPlannings.FirstOrDefaultAsync(p => p.WeekCode == code);
        var id = planning?.Id ?? (await svc.CreatePlanningAsync(new CreateWeeklyPlanningDto { SubServiceId = 1, WeekCode = code, WeekStartDate = lundi, TotalEffectif = 8 })).Id;
        await svc.GeneratePlanningFromConfigAsync(new GeneratePlanningFromConfigDto { SubServiceId = 1, WeekCode = code, WeeklyPlanningId = id });
        return await db.ShiftAssignments.Include(a => a.SubServiceShiftConfig).Where(a => a.WeeklyPlanningId == id).ToListAsync();
    }

    private static Task FixerAsync(AppDbContext db, params HoraireFixeAgentDto[] horaires) =>
        new HorairesFixesAgentsService(db).EnregistrerAsync(1, new SaveHorairesFixesDto { Horaires = [.. horaires] }, 99);

    private static TimeOnly Debut(ShiftAssignment a) => a.HeureDebutManuelle ?? a.SubServiceShiftConfig!.StartTime;

    [Fact]
    public async Task Agent_fixe_toujours_a_son_horaire_les_autres_tournent_et_chaque_place_est_tenue()
    {
        var (db, svc) = await CelluleAsync();
        await FixerAsync(db, new HoraireFixeAgentDto { UserId = 3, HeureDebut = "08:00", HeureFin = "17:00" });

        var vus = Enumerable.Range(1, 8).ToDictionary(i => i, _ => new HashSet<TimeOnly>());
        for (var s = 0; s < 4; s++)
        {
            var semaine = (await GenererAsync(db, svc, s)).Where(a => !a.IsSaturday).ToList();
            Assert.Equal(40, semaine.Count);
            foreach (var a in semaine) vus[a.UserId].Add(Debut(a));
            foreach (var jour in semaine.GroupBy(a => a.AssignedDate))
                foreach (var h in new[] { 8, 9, 10, 11 })
                    Assert.Equal(2, jour.Count(a => Debut(a) == H(h)));
            // Ce n'est pas une correction manuelle : rien à signaler dans la grille, et la régénération peut la refaire.
            Assert.False(semaine.Any(a => a.IsManagerOverride));
        }
        Assert.Equal(new[] { H(8) }, vus[3]);
        foreach (var i in new[] { 1, 2, 4, 5, 6, 7, 8 }) Assert.True(vus[i].Count >= 3, $"agent {i} : {vus[i].Count} horaire(s)");
    }

    [Fact]
    public async Task Heure_absente_de_la_cellule_agent_en_plus_pause_decalee()
    {
        var (db, svc) = await CelluleAsync();
        await FixerAsync(db, new HoraireFixeAgentDto { UserId = 3, HeureDebut = "07:00", HeureFin = "16:00" });
        var semaine = (await GenererAsync(db, svc, 0)).Where(a => !a.IsSaturday).ToList();
        var fixe = semaine.Where(a => a.UserId == 3).ToList();
        Assert.Equal(5, fixe.Count);
        foreach (var a in fixe)
        {
            Assert.Equal(H(7), a.HeureDebutManuelle);
            Assert.Equal(H(16), a.HeureFinManuelle);
            Assert.True(a.BreakTime is { } p && p >= H(10) && p <= H(12), $"pause {a.BreakTime}");
        }
        // Les 7 autres se partagent les 4 horaires, sans trou.
        foreach (var jour in semaine.Where(a => a.UserId != 3).GroupBy(a => a.AssignedDate))
        {
            Assert.Equal(7, jour.Count());
            foreach (var h in new[] { 8, 9, 10, 11 }) Assert.True(jour.Any(a => Debut(a) == H(h)));
        }
        Assert.True(semaine.Where(a => a.UserId != 3).All(a => a.HeureDebutManuelle == null));
    }

    [Fact]
    public async Task Modifie_puis_retire_la_generation_suivante_suit()
    {
        var (db, svc) = await CelluleAsync();
        await FixerAsync(db, new HoraireFixeAgentDto { UserId = 3, HeureDebut = "08:00", HeureFin = "17:00" }, new HoraireFixeAgentDto { UserId = 5, HeureDebut = "11:00", HeureFin = "20:00" });
        var avant = (await GenererAsync(db, svc, 0)).Where(a => !a.IsSaturday).ToList();
        Assert.True(avant.Where(a => a.UserId == 5).All(a => Debut(a) == H(11)));

        await FixerAsync(db, new HoraireFixeAgentDto { UserId = 3, HeureDebut = "10:00", HeureFin = "19:00" });
        var apres = (await GenererAsync(db, svc, 0)).Where(a => !a.IsSaturday).ToList();
        Assert.True(apres.Where(a => a.UserId == 3).All(a => Debut(a) == H(10)));
        var vus5 = new HashSet<TimeOnly>();
        for (var s = 0; s < 4; s++)
            vus5.UnionWith((await GenererAsync(db, svc, s)).Where(a => a.UserId == 5 && !a.IsSaturday).Select(Debut));
        Assert.True(vus5.Count >= 3);
    }

    [Fact]
    public async Task Samedi_memes_samedis_travailles_a_son_horaire()
    {
        var (db, svc) = await CelluleAsync();
        var (dbTemoin, svcTemoin) = await CelluleAsync();
        await FixerAsync(db, new HoraireFixeAgentDto { UserId = 3, HeureDebut = "08:00", HeureFin = "17:00", SamediDebut = "09:30", SamediFin = "14:30" });
        var travailles = 0;
        for (var s = 0; s < 4; s++)
        {
            var samedi = (await GenererAsync(db, svc, s)).Where(a => a.IsSaturday).ToList();
            var temoin = (await GenererAsync(dbTemoin, svcTemoin, s)).Where(a => a.IsSaturday).ToList();
            Assert.Equal(temoin.Select(a => a.UserId).OrderBy(x => x).ToArray(), samedi.Select(a => a.UserId).OrderBy(x => x).ToArray());
            if (samedi.FirstOrDefault(a => a.UserId == 3) is not { } moi) continue;
            travailles++;
            Assert.Equal(H(9, 30), moi.HeureDebutManuelle);
            Assert.Equal(H(14, 30), moi.HeureFinManuelle);
        }
        Assert.Equal(2, travailles);
    }

    [Fact]
    public async Task Conge_et_demande_exceptionnelle_passent_avant()
    {
        var (db, svc) = await CelluleAsync();
        await FixerAsync(db, new HoraireFixeAgentDto { UserId = 3, HeureDebut = "07:00", HeureFin = "16:00" });
        db.Conges.Add(new Conge { UserId = 3, StartDate = Lundi.AddDays(1), EndDate = Lundi.AddDays(1), Status = CongeStatus.Approved });
        db.PlanningExceptionalRequests.Add(new PlanningExceptionalRequest
        { WeekCode = "2027-W02", RequestedDate = Lundi, RequesterUserId = 3, SubServiceId = 1, HeureDemandee = H(11), LibelleDemande = "Shift 4", Reason = "x", Status = PlanningExceptionalRequestStatus.Approved });
        await db.SaveChangesAsync();
        var moi = (await GenererAsync(db, svc, 0)).Where(a => a.UserId == 3).ToDictionary(a => a.AssignedDate);
        Assert.Equal(H(11), Debut(moi[Lundi]));
        Assert.True(moi[Lundi].IsExceptionalRequest);
        Assert.True(moi[Lundi.AddDays(1)].IsOnLeave);
        Assert.Null(moi[Lundi.AddDays(1)].HeureDebutManuelle);
        Assert.Equal(H(7), Debut(moi[Lundi.AddDays(2)]));
    }

    [Theory]
    [InlineData("08:00", "17:00")]
    [InlineData("07:00", "16:00")]
    public async Task Toute_la_cellule_a_horaire_fixe(string debut, string fin)
    {
        var (db, svc) = await CelluleAsync();
        await FixerAsync(db, Enumerable.Range(1, 8).Select(i => new HoraireFixeAgentDto { UserId = i, HeureDebut = debut, HeureFin = fin }).ToArray());
        var semaine = (await GenererAsync(db, svc, 0)).Where(a => !a.IsSaturday).ToList();
        Assert.Equal(40, semaine.Count);
        Assert.True(semaine.All(a => Debut(a) == TimeOnly.Parse(debut)));
    }

    [Fact]
    public async Task Saisie_controlee()
    {
        var (db, _) = await CelluleAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => FixerAsync(db, new HoraireFixeAgentDto { UserId = 77, HeureDebut = "08:00", HeureFin = "17:00" }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => FixerAsync(db, new HoraireFixeAgentDto { UserId = 3 }));
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => FixerAsync(db, new HoraireFixeAgentDto { UserId = 3, HeureDebut = "17:00", HeureFin = "08:00" }));
        Assert.Contains("Test P3", ex.Message);
        Assert.Equal(0, await db.AgentsHorairesFixes.CountAsync());
        await FixerAsync(db, new HoraireFixeAgentDto { UserId = 3, HeureDebut = "08:00", HeureFin = "17:00" });
        var lu = await new HorairesFixesAgentsService(db).LireAsync(1);
        Assert.Equal(8, lu.Agents.Count);
        Assert.Equal(4, lu.Creneaux.Count);
        Assert.Equal("17:00", Assert.Single(lu.Horaires).HeureFin);
    }

    [Fact]
    public void Pause_au_meme_moment_de_la_journee()
    {
        Assert.Equal(H(11), HoraireFixeAgent.Pause(H(12), H(8), H(7), H(16))!.Value);
        Assert.Null(HoraireFixeAgent.Pause(H(12), H(8), H(8), H(12)));
        Assert.Null(HoraireFixeAgent.Pause(null, H(8), H(7), H(16)));
    }

    private sealed class Hub : IHubContext<PlanningHub>, IHubClients, IGroupManager, IClientProxy
    {
        public IHubClients Clients => this;
        public IGroupManager Groups => this;
        public IClientProxy All => this;
        public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => this;
        public IClientProxy Client(string connectionId) => this;
        IClientProxy IHubClients<IClientProxy>.Clients(IReadOnlyList<string> connectionIds) => this;
        public IClientProxy Group(string groupName) => this;
        public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => this;
        IClientProxy IHubClients<IClientProxy>.Groups(IReadOnlyList<string> groupNames) => this;
        public IClientProxy User(string userId) => this;
        public IClientProxy Users(IReadOnlyList<string> userIds) => this;
        public Task AddToGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Planning.Application.PlanningImport;
using Planning.Application.Pointage;
using Planning.Domain.Entities;
using Planning.Domain.Enums;
using Planning.Infrastructure.Persistence;
using Planning.Infrastructure.Services;
using Planning.Infrastructure.Services.PlanningImport;
using Planning.Infrastructure.Services.Pointage;
using Xunit;
using R = Planning.Application.PlanningImport.PlanningImportRegles;

namespace Planning.UnitTests;

/// <summary>v167 — Lecture des cases du fichier Excel de l'équipe.</summary>
public class PlanningImportReglesV167Tests
{
    [Theory]
    [InlineData("10h00", 10, 0)]
    [InlineData("10H", 10, 0)]
    [InlineData("9h30", 9, 30)]
    [InlineData("08:00", 8, 0)]
    [InlineData("08:00:00", 8, 0)]
    [InlineData(" 11h00 ", 11, 0)]
    public void Heure_d_arrivee(string brut, int h, int m)
    {
        var v = R.Lire(brut);
        Assert.Equal(R.Travail, v!.Type);
        Assert.Equal(new TimeOnly(h, m), v.Heure);
    }

    [Theory]
    [InlineData("F", "Ferie")]
    [InlineData("Férié", "Ferie")]
    [InlineData("OFF", "Repos")]
    [InlineData("Repos", "Repos")]
    [InlineData("", "Vide")]
    [InlineData(null, "Vide")]
    [InlineData("CP", "Absence")]
    [InlineData("AM", "Absence")]
    [InlineData("ABS 2", "Absence")]
    public void Codes(string? brut, string type) => Assert.Equal(type, R.Lire(brut)!.Type);

    [Theory]
    [InlineData("10h0")]
    [InlineData("25:00")]
    [InlineData("bonjour")]
    [InlineData("1000")]
    public void Illisible(string brut) => Assert.Null(R.Lire(brut));

    [Fact]
    public void Jours_a_venir_et_dimanche_refuses()
    {
        var aujourdhui = new DateOnly(2026, 12, 16);
        Assert.NotNull(R.Controler(new DateOnly(2026, 12, 17), aujourdhui, R.Lire("08:00")));
        Assert.Null(R.Controler(new DateOnly(2026, 12, 16), aujourdhui, R.Lire("08:00")));
        Assert.NotNull(R.Controler(new DateOnly(2026, 11, 15), aujourdhui, R.Lire("08:00")));
        // Une case vide ou un congé à venir ne bloque rien : la journée n'est pas touchée.
        Assert.Null(R.Controler(new DateOnly(2026, 12, 18), aujourdhui, R.Lire("")));
    }

    [Fact]
    public void Nom_dans_n_importe_quel_ordre_sans_accents()
    {
        Assert.Equal(R.Cle("BENSAAD Amal"), R.Cle("Amal Bensaad"));
        Assert.Equal(R.Cle("EL KOUB Manel"), R.Cle("manel el-koub"));
        Assert.Equal(R.Cle("Hélène DURAND"), R.Cle("DURAND HELENE"));
    }
}

/// <summary>
/// v167 — Import du planning réellement diffusé (cas Support technicien, semaine du 09/11/2026) et règle du planning
/// envoyé après coup.
/// </summary>
public class PlanningImportServiceV167Tests
{
    private static readonly DateOnly Lundi = new(2026, 11, 9);

    private static async Task<AppDbContext> SeedAsync()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Roles.Add(new Role { Id = 1, Name = "Pilote" });
        db.Floors.Add(new Floor { Id = 1, Name = "Pôle 1", PrimePoleId = "pole-1" });
        db.Services.Add(new Service { Id = 1, FloorId = 1, Name = "Cellule", Code = "C", PrimeCelluleId = "cel" });
        db.SubServices.AddRange(
            new SubService { Id = 30, ServiceId = 1, Name = "Support technicien", Code = "ST" },
            new SubService { Id = 31, ServiceId = 1, Name = "Autre", Code = "AU" });
        db.Users.AddRange(
            new User { Id = 1, RoleId = 1, FirstName = "Sup", LastName = "ERVISEUR", Email = "sup@kyntus.com", IsActive = true },
            new User { Id = 88, RoleId = 1, FirstName = "Amal", LastName = "BENSAAD", Email = "amal@kyntus.com", SubServiceId = 30, IsActive = true, AuthUserId = 700 },
            new User { Id = 89, RoleId = 1, FirstName = "Hors", LastName = "PERIMETRE", Email = "hp@kyntus.com", SubServiceId = 31, IsActive = true });
        var planning = new WeeklyPlanning
        {
            Id = 386, SubServiceId = 30, WeekCode = "2026-W46", WeekStartDate = Lundi, Status = PlanningStatus.Published,
            EnregistreLe = new DateTime(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc), EnvoyeLe = new DateTime(2026, 11, 25, 12, 56, 0, DateTimeKind.Utc),
        };
        db.WeeklyPlannings.Add(planning);
        db.SubServiceShiftConfigs.AddRange(
            Horaire(1, "Shift 1", 8), Horaire(2, "Shift 2", 9), Horaire(3, "Shift 3", 10), Horaire(4, "Shift 4", 11));
        // Planning de l'application (jamais suivi) : lundi 9h, jeudi 11h.
        db.ShiftAssignments.AddRange(
            new ShiftAssignment { Id = 33942, WeeklyPlanningId = 386, UserId = 88, AssignedDate = Lundi, SubServiceShiftConfigId = 2, BreakTime = new TimeOnly(14, 0) },
            new ShiftAssignment { Id = 34071, WeeklyPlanningId = 386, UserId = 88, AssignedDate = Lundi.AddDays(3), SubServiceShiftConfigId = 4, BreakTime = new TimeOnly(16, 0) });
        // Envoyé à l'agent le 25/11, après la semaine.
        db.PlanningNotifications.Add(new PlanningNotification
        {
            UserId = 88, AuthUserId = 700, WeeklyPlanningId = 386, WeekCode = "2026-W46", SubServiceName = "Support technicien",
            Message = "Votre planning 2026-W46 est disponible !", CreatedAt = new DateTime(2026, 11, 25, 12, 56, 0, DateTimeKind.Utc),
        });
        db.PointageCorrespondances.Add(new PointageCorrespondance { EmpCode = "184", UserId = 88, Statut = PointageCorrespondanceStatuts.Valide });
        foreach (var (jour, heures) in new[]
                 {
                     (Lundi, new[] { (10, 7), (13, 0), (14, 20), (19, 0) }),
                     (Lundi.AddDays(3), new[] { (7, 55), (12, 0), (13, 20), (17, 1) }),
                 })
            foreach (var (h, m) in heures)
                db.PointagesBruts.Add(new PointageBrut { EmpCode = "184", PunchTime = jour.ToDateTime(new TimeOnly(h, m)) });
        await db.SaveChangesAsync();
        return db;

        static SubServiceShiftConfig Horaire(int id, string libelle, int heure) => new()
        {
            Id = id, SubServiceId = 30, WeekCode = "2026-W46", WeekStartDate = Lundi, Label = libelle, StartTime = new TimeOnly(heure, 0),
            WorkHours = 8, BreakDurationMinutes = 80, BreakRangeStart = new TimeOnly(heure + 4, 0), BreakRangeEnd = new TimeOnly(heure + 5, 20),
        };
    }

    private static PlanningImportService Service(AppDbContext db, params int[] perimetre) =>
        new(db, new FakePerimetre(perimetre), new Monitor(new PointageOptions { FuseauHoraire = "UTC" }));

    private static PointageQueryService Pointages(AppDbContext db) =>
        new(db, new FakePerimetre([30]), new RegimeHoraireService(db), new Monitor(new PointageOptions { FuseauHoraire = "UTC" }));

    private static PlanningImportRequest Fichier(bool appliquer, string nom = "BENSAAD Amal") => new(
    [
        new PlanningImportLigneRequest(nom,
        [
            new("2026-11-09", "10h00", "15:00"), new("2026-11-10", "08h00", "12:00"), new("2026-11-11", "F", null),
            new("2026-11-12", "08h00", "12:00"), new("2026-11-13", "11h00", "16:00"), new("2026-11-14", "08h00", "11:00"),
        ]),
    ], appliquer);

    [Fact]
    public async Task Planning_envoye_apres_coup_aucun_retard_d_arrivee()
    {
        await using var db = await SeedAsync();
        var suivi = (await Pointages(db).CalculerPourAsync([88], Lundi, Lundi.AddDays(3))).Single();
        var lundi = suivi.Jours.Single(j => j.Jour == Lundi);
        Assert.Equal("09:00", lundi.Planning);
        Assert.Equal(0, lundi.RetardEntreeMinutes);
        Assert.True(lundi.RetardArriveeNonCompte);
        Assert.Equal(new DateTime(2026, 11, 25, 12, 56, 0), lundi.PlanningEnvoyeLe);
        Assert.Equal(0, suivi.Totaux.RetardTotalMinutes);
    }

    [Fact]
    public async Task Planning_envoye_avant_le_jour_le_retard_compte()
    {
        await using var db = await SeedAsync();
        db.PlanningNotifications.Single().CreatedAt = new DateTime(2026, 11, 6, 15, 0, 0, DateTimeKind.Utc);
        await db.SaveChangesAsync();
        var lundi = (await Pointages(db).CalculerPourAsync([88], Lundi, Lundi)).Single().Jours.Single();
        Assert.Equal(67, lundi.RetardEntreeMinutes);
        Assert.False(lundi.RetardArriveeNonCompte);
    }

    [Fact]
    public async Task Apercu_n_ecrit_rien()
    {
        await using var db = await SeedAsync();
        var r = await Service(db, 30).ImporterAsync(1, false, Fichier(appliquer: false));
        Assert.False(r.Applique);
        Assert.Equal(1, r.Personnes);
        var lundi = r.Lignes.Single().Jours.Single(j => j.Jour == Lundi);
        Assert.Equal("09:00 · pause 14:00", lundi.Avant);
        Assert.Equal("10:00 · pause 15:00", lundi.Apres);
        Assert.Equal("modifiee", lundi.Statut);
        Assert.Equal(2, db.ShiftAssignments.Count());
        Assert.Equal(new TimeOnly(9, 0), db.ShiftAssignments.Include(a => a.SubServiceShiftConfig).Single(a => a.Id == 33942).SubServiceShiftConfig!.StartTime);
    }

    [Fact]
    public async Task Import_remplace_la_semaine_et_les_retards_se_calculent_contre_le_vrai_planning()
    {
        await using var db = await SeedAsync();
        var r = await Service(db, 30).ImporterAsync(1, false, Fichier(appliquer: true));
        Assert.True(r.Applique);
        Assert.Equal(0, r.Erreurs);

        var lignes = db.ShiftAssignments.Include(a => a.SubServiceShiftConfig).Where(a => a.UserId == 88).OrderBy(a => a.AssignedDate).ToList();
        Assert.Equal(6, lignes.Count);
        Assert.All(lignes, a => Assert.True(a.CommuniqueHorsApplication));
        var lundi = lignes[0];
        Assert.Equal(33942, lundi.Id); // modifiée sur place (déclarations éventuelles gardées)
        Assert.Equal(3, lundi.SubServiceShiftConfigId); // « Shift 3 » = 10:00, horaire existant de la semaine
        Assert.Equal(new TimeOnly(15, 0), lundi.BreakTime);
        Assert.True(lignes[2].IsHoliday);
        Assert.Equal(new TimeOnly(11, 0), lignes[4].SubServiceShiftConfig!.StartTime);
        Assert.Equal(DayOfWeekEnum.Saturday, lignes[5].DayOfWeek);
        Assert.All(lignes, a => Assert.Equal(386, a.WeeklyPlanningId));

        var suivi = (await Pointages(db).CalculerPourAsync([88], Lundi, Lundi.AddDays(3))).Single();
        var l = suivi.Jours.Single(j => j.Jour == Lundi);
        Assert.Equal("10:00", l.Planning);
        Assert.Equal(7, l.RetardEntreeMinutes); // 10:07 pour 10:00 : vrai retard, compté
        Assert.False(l.RetardArriveeNonCompte);
        var jeudi = suivi.Jours.Single(j => j.Jour == Lundi.AddDays(3));
        Assert.Equal(0, jeudi.RetardEntreeMinutes); // 07:55 pour 08:00
        Assert.Equal(PointageJourStatuts.AHeure, jeudi.Statut);
    }

    [Fact]
    public async Task Reimport_identique_ne_change_rien()
    {
        await using var db = await SeedAsync();
        await Service(db, 30).ImporterAsync(1, false, Fichier(appliquer: true));
        var r = await Service(db, 30).ImporterAsync(1, false, Fichier(appliquer: true));
        Assert.Equal(0, r.Modifiees);
        Assert.Equal(6, r.Identiques);
        Assert.False(r.Applique);
    }

    [Fact]
    public async Task Hors_perimetre_et_inconnu_refuses()
    {
        await using var db = await SeedAsync();
        var r = await Service(db, 30).ImporterAsync(1, false, new PlanningImportRequest(
        [
            new PlanningImportLigneRequest("PERIMETRE Hors", [new("2026-11-09", "08h00", null)]),
            new PlanningImportLigneRequest("INCONNU Personne", [new("2026-11-09", "08h00", null)]),
        ], true));
        Assert.Equal(0, r.Personnes);
        Assert.Equal(2, r.Erreurs);
        Assert.Contains("périmètre", r.Lignes[0].Erreur);
        Assert.Contains("introuvable", r.Lignes[1].Erreur);
        Assert.False(r.Applique);
    }

    [Fact]
    public async Task Admin_importe_partout_et_cree_l_horaire_manquant()
    {
        await using var db = await SeedAsync();
        var r = await Service(db).ImporterAsync(1, true, new PlanningImportRequest(
        [
            new PlanningImportLigneRequest("Hors Perimetre", [new("2026-11-09", "9h30", "13:00"), new("2026-11-10", "CP", null), new("2026-11-11", "", null)]),
        ], true));
        Assert.Equal(1, r.Modifiees);
        Assert.Equal(2, r.Ignorees);
        var a = db.ShiftAssignments.Include(x => x.SubServiceShiftConfig).Include(x => x.WeeklyPlanning).Single(x => x.UserId == 89);
        Assert.Equal(new TimeOnly(9, 30), a.SubServiceShiftConfig!.StartTime);
        Assert.Equal(31, a.WeeklyPlanning.SubServiceId);
        Assert.Equal("2026-W46", a.WeeklyPlanning.WeekCode);
        Assert.Equal(PlanningStatus.Published, a.WeeklyPlanning.Status);
        Assert.Equal(8, a.SubServiceShiftConfig.WorkHours);
        Assert.Equal(80, a.SubServiceShiftConfig.BreakDurationMinutes);
    }

    [Fact]
    public async Task Repos_supprime_la_journee_de_l_application()
    {
        await using var db = await SeedAsync();
        var r = await Service(db, 30).ImporterAsync(1, false, new PlanningImportRequest(
            [new PlanningImportLigneRequest("Amal BENSAAD", [new("2026-11-12", "OFF", null)])], true));
        Assert.Equal(1, r.Modifiees);
        Assert.False(db.ShiftAssignments.Any(a => a.UserId == 88 && a.AssignedDate == Lundi.AddDays(3)));
    }

    [Fact]
    public async Task Jour_a_venir_refuse()
    {
        await using var db = await SeedAsync();
        var r = await Service(db, 30).ImporterAsync(1, false, new PlanningImportRequest(
            [new PlanningImportLigneRequest("BENSAAD Amal", [new("2099-01-05", "08h00", null)])], true));
        Assert.Equal(1, r.Erreurs);
        Assert.Contains("à venir", r.Lignes.Single().Jours.Single().Motif);
    }

    private sealed class FakePerimetre(int[] subServices) : IPlanningPerimeterResolver
    {
        public Task<HashSet<int>> GetManagedSubServiceIdsAsync(User manager, CancellationToken ct = default) => Task.FromResult(subServices.ToHashSet());
        public Task<HashSet<int>> GetManagedSubServiceIdsAsync(int userId, CancellationToken ct = default) => Task.FromResult(subServices.ToHashSet());
    }

    private sealed class Monitor(PointageOptions value) : IOptionsMonitor<PointageOptions>
    {
        public PointageOptions CurrentValue => value;
        public PointageOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<PointageOptions, string?> listener) => null;
    }
}

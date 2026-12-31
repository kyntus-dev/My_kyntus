using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Planning.Application.Pointage;
using Planning.Domain.Entities;
using Planning.Infrastructure.Persistence;
using Planning.Infrastructure.Services.Pointage;
using Xunit;

namespace Planning.UnitTests;

/// <summary>v216 — Un pointage supprimé dans ZKBio Time disparaît de My Kyntus ; dans le doute, il est gardé.</summary>
public class PointageRetraitsV216Tests
{
    private static readonly DateTime Base = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(-1).AddHours(9), DateTimeKind.Unspecified);

    [Fact]
    public async Task Pointage_supprime_dans_ZKBio_Time_retire_puis_remis_s_il_revient()
    {
        var zk = new FauxBioTime().Avec(1, "210", Base).Avec(2, "210", Base.AddHours(3)).Avec(3, "102", Base);
        var db = Db();
        await Synchro(db, zk).SynchroniserAsync();
        Assert.Equal(3, await db.PointagesBruts.CountAsync());

        zk.Pointages.Remove(2);
        await Synchro(db, zk).SynchroniserAsync();
        Assert.Equal(new long[] { 1, 3 }, await Ids(db));
        // La trace reste, avec la date du retrait.
        Assert.NotNull((await db.PointagesBruts.IgnoreQueryFilters().FirstAsync(p => p.Id == 2)).RetireLe);

        await Synchro(db, zk).SynchroniserAsync();
        Assert.Equal(new long[] { 1, 3 }, await Ids(db));

        zk.Avec(2, "210", Base.AddHours(4));
        await Synchro(db, zk).SynchroniserAsync();
        Assert.Equal(new long[] { 1, 2, 3 }, await Ids(db));
        Assert.Equal(Base.AddHours(4), (await db.PointagesBruts.FirstAsync(p => p.Id == 2)).PunchTime);
    }

    [Fact]
    public async Task Reponse_vide_ou_incomplete_ne_retire_rien()
    {
        var zk = new FauxBioTime().Avec(1, "210", Base).Avec(2, "210", Base.AddHours(3));
        var db = Db();
        await Synchro(db, zk).SynchroniserAsync();

        var sauvegarde = zk.Pointages.ToDictionary(p => p.Key, p => p.Value);
        zk.Pointages.Clear();
        await Synchro(db, zk).SynchroniserAsync();
        Assert.Equal(2, await db.PointagesBruts.CountAsync());

        zk.Pointages[1] = sauvegarde[1];
        zk.EnTrop = 1; // ZKBio Time annonce une ligne de plus que celles reçues
        await Synchro(db, zk).SynchroniserAsync();
        Assert.Equal(2, await db.PointagesBruts.CountAsync());

        zk.EnTrop = null; // « count » absent
        await Synchro(db, zk).SynchroniserAsync();
        Assert.Equal(2, await db.PointagesBruts.CountAsync());
    }

    [Fact]
    public async Task Ligne_manquee_par_la_premiere_lecture_gardee_par_la_verification()
    {
        var zk = new FauxBioTime().Avec(1, "210", Base).Avec(2, "210", Base.AddHours(3));
        var db = Db();
        await Synchro(db, zk).SynchroniserAsync();
        zk.CacheDansLaLectureLongue = 2;
        await Synchro(db, zk).SynchroniserAsync();
        Assert.Equal(2, await db.PointagesBruts.CountAsync());
    }

    [Fact]
    public async Task Personne_retiree_de_ZKBio_Time_garde_ses_pointages()
    {
        var zk = new FauxBioTime().Avec(1, "210", Base).Avec(2, "999", Base);
        var db = Db();
        await Synchro(db, zk).SynchroniserAsync();
        zk.Pointages.Remove(2);
        zk.Personnes.Remove("999");
        await Synchro(db, zk).SynchroniserAsync();
        Assert.Equal(2, await db.PointagesBruts.CountAsync());
    }

    [Fact]
    public async Task Disparition_massive_rien_n_est_retire_et_c_est_signale()
    {
        var zk = new FauxBioTime().Avec(1, "210", Base);
        for (var i = 2; i <= 30; i++) zk.Avec(i, "210", Base.AddMinutes(i));
        var db = Db();
        await Synchro(db, zk).SynchroniserAsync();
        for (var i = 2; i <= 30; i++) zk.Pointages.Remove(i);
        await Synchro(db, zk).SynchroniserAsync();
        Assert.Equal(30, await db.PointagesBruts.CountAsync());
        Assert.Contains("29 pointages", (await db.PointageSyncStates.FirstAsync()).DerniereErreur);
    }

    [Fact]
    public async Task Verification_en_panne_rien_n_est_retire_la_synchro_continue()
    {
        var zk = new FauxBioTime().Avec(1, "210", Base).Avec(2, "210", Base.AddHours(3));
        var db = Db();
        await Synchro(db, zk).SynchroniserAsync();
        zk.Pointages.Remove(2);
        zk.Avec(5, "102", Base.AddHours(5));
        zk.PanneVerification = true;
        Assert.Equal(1, await Synchro(db, zk).SynchroniserAsync());
        Assert.Equal(new long[] { 1, 2, 5 }, await Ids(db));
    }

    [Fact]
    public async Task Plus_ancien_que_la_periode_relue_garde()
    {
        var zk = new FauxBioTime().Avec(1, "210", Base);
        var db = Db();
        await Synchro(db, zk).SynchroniserAsync();
        db.PointagesBruts.Add(new PointageBrut { Id = 50, EmpCode = "210", PunchTime = Base.AddDays(-30) });
        await db.SaveChangesAsync();
        await Synchro(db, zk).SynchroniserAsync();
        Assert.Equal(2, await db.PointagesBruts.CountAsync());
    }

    private static async Task<long[]> Ids(AppDbContext db) =>
        (await db.PointagesBruts.Select(p => p.Id).ToListAsync()).OrderBy(x => x).ToArray();

    private static AppDbContext Db() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static PointageSyncService Synchro(AppDbContext db, FauxBioTime zk)
    {
        var o = new Options216();
        return new PointageSyncService(db, new BioTimeClient(zk, o, NullLogger<BioTimeClient>.Instance), o, NullLogger<PointageSyncService>.Instance);
    }

    private sealed class Options216 : IOptionsMonitor<PointageOptions>
    {
        public PointageOptions CurrentValue { get; } = new() { Enabled = true, BaseUrl = "https://zk.test", Username = "api", Password = "x" };
        public PointageOptions Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<PointageOptions, string?> listener) => null;
    }

    /// <summary>ZKBio Time simulé : filtre par heure, pagination de 500, « count ».</summary>
    private sealed class FauxBioTime : HttpMessageHandler, IHttpClientFactory
    {
        public Dictionary<long, (string Code, DateTime Heure)> Pointages { get; } = [];
        public HashSet<string> Personnes { get; } = [];
        public int? EnTrop { get; set; } = 0;
        public long? CacheDansLaLectureLongue { get; set; }
        public bool PanneVerification { get; set; }

        public FauxBioTime Avec(long id, string code, DateTime heure)
        {
            Pointages[id] = (code, heure);
            Personnes.Add(code);
            return this;
        }

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var chemin = request.RequestUri!.AbsolutePath;
            if (chemin == "/api-token-auth/") return Reponse(new { token = "t" });
            if (chemin.StartsWith("/personnel/"))
                return Reponse(new { count = Personnes.Count, next = (string?)null, data = Personnes.Select(c => new { emp_code = c, first_name = "A", last_name = c }) });

            var q = request.RequestUri.Query.TrimStart('?').Split('&').Select(x => x.Split('=')).ToDictionary(x => x[0], x => Uri.UnescapeDataString(x[1]));
            var debut = DateTime.Parse(q["start_time"]);
            var fin = DateTime.Parse(q["end_time"]);
            var longue = fin - debut > TimeSpan.FromHours(1);
            if (!longue && PanneVerification) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
            var lignes = Pointages
                .Where(p => p.Value.Heure >= debut && p.Value.Heure <= fin && !(longue && p.Key == CacheDansLaLectureLongue))
                .Select(p => new { id = p.Key, emp_code = p.Value.Code, punch_time = p.Value.Heure.ToString("yyyy-MM-dd HH:mm:ss"), first_name = "A", last_name = p.Value.Code })
                .ToList();
            return EnTrop is { } trop
                ? Reponse(new { count = lignes.Count + trop, next = (string?)null, data = lignes })
                : Reponse(new { next = (string?)null, data = lignes });
        }

        private static Task<HttpResponseMessage> Reponse(object o) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(o), Encoding.UTF8, "application/json") });
    }
}

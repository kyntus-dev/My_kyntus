using Planning.Domain.Entities;
using Planning.Domain.Enums;
using Planning.Infrastructure.Services;
using Xunit;

namespace Planning.UnitTests;

/// <summary>
/// v120 — Samedi des pilotes : la fin de service est toujours tenue, et une case du samedi peut recevoir
/// des horaires saisis à la main.
/// </summary>
public class SamediFinDeServiceV120Tests
{
    private static readonly DateOnly Lundi = new(2026, 12, 7);
    private static readonly DateOnly Samedi = Lundi.AddDays(5);

    private static SubServiceShiftConfig Horaire(int id, int heure, int heures = 4, int requis = 2, ShiftKind kind = ShiftKind.Standard) =>
        new()
        {
            Id = id, Label = $"S{id}", StartTime = new TimeOnly(heure, 0), WorkHours = heures, BreakDurationMinutes = 0,
            AppliesToSaturday = true, RequiredCount = requis, ShiftKind = kind,
        };

    // Samedi : ouverture 08h-12h, milieu 10h-14h, fin de service 12h-16h.
    private static Dictionary<int, SubServiceShiftConfig> Configs(ShiftKind finKind = ShiftKind.Standard) =>
        new[] { Horaire(1, 8), Horaire(2, 10), Horaire(3, 12, kind: finKind) }.ToDictionary(c => c.Id);

    private static ShiftAssignment S(int user, int config, bool main = false) =>
        new() { UserId = user, AssignedDate = Samedi, SubServiceShiftConfigId = config, IsSaturday = true, IsManagerOverride = main };

    private static Dictionary<int, User> Agents(int n, bool plateau = false) =>
        Enumerable.Range(1, n).ToDictionary(i => i, i => new User { Id = i, Level = 2, IsPlateauTraining = plateau });

    [Fact]
    public void Personne_en_fin_de_service_un_agent_y_est_place()
    {
        var samedi = new List<ShiftAssignment> { S(1, 1), S(2, 1), S(3, 2) };
        var n = RotationSamedi.GarantirFinDeService(samedi, samedi, Configs(), Agents(3), new Dictionary<int, double>());
        Assert.Equal(1, n);
        Assert.Single(samedi, a => a.SubServiceShiftConfigId == 3);
        // Pris sur l'ouverture, qui garde une personne (2 → 1), le milieu reste tenu.
        Assert.Single(samedi, a => a.SubServiceShiftConfigId == 1);
        Assert.Single(samedi, a => a.SubServiceShiftConfigId == 2);
    }

    [Fact]
    public void Fin_de_service_deja_tenue_rien_ne_change()
    {
        var samedi = new List<ShiftAssignment> { S(1, 1), S(2, 3) };
        Assert.Equal(0, RotationSamedi.GarantirFinDeService(samedi, samedi, Configs(), Agents(2), new Dictionary<int, double>()));
        Assert.Equal(1, samedi[0].SubServiceShiftConfigId);
    }

    [Fact]
    public void Une_case_corrigee_a_la_main_compte_et_n_est_jamais_deplacee()
    {
        var tenue = new List<ShiftAssignment> { S(1, 1), S(2, 3, main: true) };
        Assert.Equal(0, RotationSamedi.GarantirFinDeService(tenue, tenue, Configs(), Agents(2), new Dictionary<int, double>()));

        var figees = new List<ShiftAssignment> { S(1, 1, main: true), S(2, 1, main: true) };
        Assert.Equal(0, RotationSamedi.GarantirFinDeService(figees, figees, Configs(), Agents(2), new Dictionary<int, double>()));
        Assert.All(figees, a => Assert.Equal(1, a.SubServiceShiftConfigId));
    }

    [Fact]
    public void A_choix_egal_celui_qui_a_le_moins_ferme_le_samedi()
    {
        var samedi = new List<ShiftAssignment> { S(1, 1), S(2, 1), S(3, 1) };
        var historique = new Dictionary<int, double> { [1] = 3, [2] = -2, [3] = 1 };
        RotationSamedi.GarantirFinDeService(samedi, samedi, Configs(), Agents(3), historique);
        Assert.Equal(3, samedi.Single(a => a.UserId == 2).SubServiceShiftConfigId);
    }

    [Fact]
    public void Ouverture_videe_en_dernier_recours()
    {
        // Un sur l'ouverture, un sur le milieu : le milieu passe en fin de service, l'ouverture reste tenue.
        var samedi = new List<ShiftAssignment> { S(1, 1), S(2, 2) };
        RotationSamedi.GarantirFinDeService(samedi, samedi, Configs(), Agents(2), new Dictionary<int, double>());
        Assert.Equal(1, samedi[0].SubServiceShiftConfigId);
        Assert.Equal(3, samedi[1].SubServiceShiftConfigId);
    }

    [Fact]
    public void Formation_plateau_jamais_sur_une_fermeture()
    {
        var samedi = new List<ShiftAssignment> { S(1, 1), S(2, 1) };
        Assert.Equal(0, RotationSamedi.GarantirFinDeService(samedi, samedi, Configs(ShiftKind.Closing), Agents(2, plateau: true), new Dictionary<int, double>()));
    }

    [Fact]
    public void Conges_feries_et_demi_journees_ne_comptent_pas()
    {
        var conge = S(1, 3); conge.IsOnLeave = true;
        var samedi = new List<ShiftAssignment> { conge, S(2, 1), S(3, 1) };
        Assert.Equal(1, RotationSamedi.GarantirFinDeService(samedi, samedi, Configs(), Agents(3), new Dictionary<int, double>()));
        Assert.Single(samedi, a => !a.IsOnLeave && a.SubServiceShiftConfigId == 3);
    }

    [Fact]
    public void Horaires_tous_identiques_aucune_fin_de_service_a_garantir()
    {
        var configs = new[] { Horaire(1, 8), Horaire(2, 8) }.ToDictionary(c => c.Id);
        var samedi = new List<ShiftAssignment> { S(1, 1), S(2, 1) };
        Assert.Equal(0, RotationSamedi.GarantirFinDeService(samedi, samedi, configs, Agents(2), new Dictionary<int, double>()));
    }

    // ── Horaires saisis à la main ─────────────────────────────────────────────────────────────

    [Fact]
    public void Saisie_valide_et_vide()
    {
        Assert.Null(HorairesSamediManuels.Lire(null, " "));
        var h = HorairesSamediManuels.Lire("8:30", "13:15");
        Assert.Equal((new TimeOnly(8, 30), new TimeOnly(13, 15)), h);
    }

    [Theory]
    [InlineData("08:00", "")]
    [InlineData("13:00", "09:00")]
    [InlineData("09:00", "09:15")]
    [InlineData("06:00", "19:30")]
    [InlineData("8h", "12h")]
    public void Saisie_refusee_avec_un_message(string debut, string fin) =>
        Assert.Throws<InvalidOperationException>(() => HorairesSamediManuels.Lire(debut, fin));

    [Fact]
    public void Horaire_le_plus_proche_et_minutes_travaillees()
    {
        var c = HorairesSamediManuels.PlusProche(Configs().Values, new TimeOnly(11, 30), new TimeOnly(16, 30));
        Assert.Equal(3, c!.Id);
        Assert.Equal(270, HorairesSamediManuels.MinutesTravaillees(new TimeOnly(9, 0), new TimeOnly(14, 0), 30));
        Assert.True(HorairesSamediManuels.PauseDansLaJournee(new TimeOnly(11, 0), new TimeOnly(9, 0), new TimeOnly(14, 0)));
        Assert.False(HorairesSamediManuels.PauseDansLaJournee(new TimeOnly(15, 0), new TimeOnly(9, 0), new TimeOnly(14, 0)));
        Assert.False(HorairesSamediManuels.PauseDansLaJournee(null, new TimeOnly(9, 0), new TimeOnly(14, 0)));
    }

    [Fact]
    public void Case_avec_horaires_saisis()
    {
        var a = new ShiftAssignment { HeureDebutManuelle = new TimeOnly(9, 0) };
        Assert.False(a.HorairesManuels);
        a.HeureFinManuelle = new TimeOnly(13, 0);
        Assert.True(a.HorairesManuels);
    }
}

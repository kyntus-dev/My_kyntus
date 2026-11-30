using Planning.Domain.Entities;
using Planning.Domain.Enums;
using Planning.Infrastructure.Services;
using Xunit;

namespace Planning.UnitTests;

/// <summary>
/// v92 — Rotation des plannings : fins de service du samedi qui tournent vraiment, samedi compté dans la
/// semaine, et pas de cumul de fins de service pour un agent quand un échange permis peut l'éviter.
/// Cas réel : S49 (30/11 → 05/12/2026), Support technicien, un agent avec deux fermetures en semaine et
/// la fermeture du samedi.
/// </summary>
public class PlanningV92Tests
{
    private static readonly DateOnly Lundi = new(2026, 11, 30);
    private static DateOnly Jour(int i) => Lundi.AddDays(i);

    private static SubServiceShiftConfig Horaire(int id, int heure, bool samedi = false, ShiftKind kind = ShiftKind.Standard) =>
        new()
        {
            Id = id, Label = $"H{id}", StartTime = new TimeOnly(heure, 0), WorkHours = 8, BreakDurationMinutes = 60,
            AppliesToSaturday = samedi, ShiftKind = kind,
        };

    private static ShiftAssignment J(int user, int jour, int config, bool samedi = false) =>
        new() { UserId = user, AssignedDate = Jour(jour), SubServiceShiftConfigId = config, IsSaturday = samedi };

    private static Dictionary<int, User> Agents(int n, int niveau = 2) =>
        Enumerable.Range(1, n).ToDictionary(i => i, i => new User { Id = i, Level = niveau });

    // ── Horaires de fin de service ──────────────────────────────────────────────────────────

    [Fact]
    public void Fin_de_service_horaire_type_fermeture_sinon_celui_qui_finit_le_plus_tard()
    {
        Assert.Equal(new[] { 3 }, RotationFinJournee.HorairesDeFin([Horaire(1, 8), Horaire(2, 9), Horaire(3, 11)]).ToArray());
        Assert.Equal(new[] { 1 }, RotationFinJournee.HorairesDeFin([Horaire(1, 8, kind: ShiftKind.Closing), Horaire(2, 11)]).ToArray());
        Assert.Empty(RotationFinJournee.HorairesDeFin([Horaire(1, 9), Horaire(2, 9)]));
        Assert.Empty(RotationFinJournee.HorairesDeFin([Horaire(1, 9)]));
    }

    // ── Samedi : la fin de service tourne ───────────────────────────────────────────────────

    [Fact]
    public void La_fermeture_du_samedi_tourne_entre_les_agents_au_lieu_de_revenir_toujours_au_meme()
    {
        // Deux horaires le samedi (08h / 11h), deux places chacun, quatre agents du même niveau.
        var configs = new[] { Horaire(10, 8, samedi: true), Horaire(11, 11, samedi: true) }.ToDictionary(c => c.Id);
        var agents = Agents(4);
        var passes = new List<RotationSamedi.SamediPasse>();
        var fermetures = new Dictionary<int, int>();
        for (var k = 0; k < 8; k++)
        {
            // Avant la v92, le calcul donnait toujours le même résultat : agents 1 et 2 à 11h.
            var samedi = Lundi.AddDays(5 + 14 * k);
            var jour = new List<ShiftAssignment>
            {
                new() { UserId = 1, AssignedDate = samedi, SubServiceShiftConfigId = 11, IsSaturday = true },
                new() { UserId = 2, AssignedDate = samedi, SubServiceShiftConfigId = 11, IsSaturday = true },
                new() { UserId = 3, AssignedDate = samedi, SubServiceShiftConfigId = 10, IsSaturday = true },
                new() { UserId = 4, AssignedDate = samedi, SubServiceShiftConfigId = 10, IsSaturday = true },
            };
            var (historique, dernier) = RotationSamedi.Charges(passes);
            RotationSamedi.Equilibrer(jour, jour, configs, agents, historique, dernier);

            Assert.Equal(2, jour.Count(a => a.SubServiceShiftConfigId == 11)); // quotas inchangés
            foreach (var a in jour)
            {
                if (a.SubServiceShiftConfigId == 11) fermetures[a.UserId] = fermetures.GetValueOrDefault(a.UserId) + 1;
                passes.Add(new RotationSamedi.SamediPasse(a.UserId, k + 1, samedi, RotationFinJournee.FinMinutes(configs[a.SubServiceShiftConfigId!.Value])));
            }
        }
        // 8 samedis × 2 fermetures = 16, soit 4 chacun.
        Assert.Equal(new[] { 4, 4, 4, 4 }, Enumerable.Range(1, 4).Select(u => fermetures.GetValueOrDefault(u)).ToArray());
    }

    [Fact]
    public void Samedi_a_egalite_celui_qui_a_ferme_la_derniere_fois_passe_sur_l_horaire_plus_tot()
    {
        var configs = new[] { Horaire(10, 8, samedi: true), Horaire(11, 11, samedi: true) }.ToDictionary(c => c.Id);
        var samedi = new List<ShiftAssignment> { J(1, 5, 11, samedi: true), J(2, 5, 10, samedi: true) };
        // Même total passé, mais l'agent 1 a fermé le dernier samedi.
        var historique = new Dictionary<int, double> { [1] = 0, [2] = 0 };
        var dernier = new Dictionary<int, double> { [1] = 1.5, [2] = -1.5 };
        RotationSamedi.Equilibrer(samedi, samedi, configs, Agents(2), historique, dernier);
        Assert.Equal(10, samedi.Single(a => a.UserId == 1).SubServiceShiftConfigId);
        Assert.Equal(11, samedi.Single(a => a.UserId == 2).SubServiceShiftConfigId);
    }

    [Fact]
    public void Samedi_aucun_echange_entre_niveaux_ni_sur_une_journee_figee()
    {
        var configs = new[] { Horaire(10, 8, samedi: true), Horaire(11, 11, samedi: true) }.ToDictionary(c => c.Id);
        var agents = new Dictionary<int, User>
        {
            [1] = new() { Id = 1, Level = 2 }, [2] = new() { Id = 2, Level = 3 },
            [3] = new() { Id = 3, Level = 2 }, [4] = new() { Id = 4, Level = 2 },
        };
        var samedi = new List<ShiftAssignment>
        {
            J(1, 5, 11, samedi: true),                                                   // niveau 2, a beaucoup fermé
            J(2, 5, 10, samedi: true),                                                   // niveau 3 : pas d'échange
            new() { UserId = 3, AssignedDate = Jour(5), SubServiceShiftConfigId = 10, IsSaturday = true, IsManagerOverride = true },
            new() { UserId = 4, AssignedDate = Jour(5), SubServiceShiftConfigId = 10, IsSaturday = true, IsHalfDaySaturday = true },
        };
        var echanges = RotationSamedi.Equilibrer(samedi, samedi, configs, agents, new Dictionary<int, double> { [1] = 20 });
        Assert.Equal(0, echanges);
        Assert.Equal(11, samedi[0].SubServiceShiftConfigId);
    }

    [Fact]
    public void Samedi_sur_les_horaires_de_la_semaine_pas_le_meme_horaire_que_le_vendredi()
    {
        // Pas d'horaire dédié au samedi : le samedi reprend 1 (08h) et 3 (11h).
        var configs = new[] { Horaire(1, 8), Horaire(3, 11) }.ToDictionary(c => c.Id);
        var semaine = new List<ShiftAssignment>
        {
            J(1, 4, 1), J(2, 4, 3),                       // vendredi : agent 1 à 08h
            J(1, 5, 3, samedi: true), J(2, 5, 1, samedi: true),
        };
        var samedi = semaine.Where(a => a.IsSaturday).ToList();
        RotationSamedi.Equilibrer(samedi, semaine, configs, Agents(2), new Dictionary<int, double> { [1] = 20 });
        // L'échange mettrait l'agent 1 à 08h le samedi comme le vendredi : refusé.
        Assert.Equal(3, samedi.Single(a => a.UserId == 1).SubServiceShiftConfigId);
    }

    [Fact]
    public void Samedi_jamais_d_ouverture_ou_fermeture_pour_un_agent_en_formation_plateau()
    {
        var configs = new[] { Horaire(10, 8, samedi: true), Horaire(11, 11, samedi: true, kind: ShiftKind.Closing) }.ToDictionary(c => c.Id);
        var agents = Agents(2);
        agents[2].IsPlateauTraining = true;
        var samedi = new List<ShiftAssignment> { J(1, 5, 11, samedi: true), J(2, 5, 10, samedi: true) };
        RotationSamedi.Equilibrer(samedi, samedi, configs, agents, new Dictionary<int, double> { [1] = 20 });
        Assert.Equal(10, samedi.Single(a => a.UserId == 2).SubServiceShiftConfigId);
    }

    // ── Semaine : le samedi compte, et les fins de service sont réparties ───────────────────

    [Fact]
    public void Qui_ferme_le_samedi_cede_une_fin_tardive_de_la_semaine()
    {
        var configs = new[] { Horaire(1, 8), Horaire(3, 11) }.ToDictionary(c => c.Id);
        // Même charge passée ; seul l'agent 1 fermera le samedi.
        var semaine = new List<ShiftAssignment> { J(1, 2, 3), J(2, 2, 1) };
        RotationFinJournee.Equilibrer(semaine, semaine, configs, Agents(2), new Dictionary<int, double>(),
            chargeSamedi: new Dictionary<int, double> { [1] = 1.5, [2] = -1.5 });
        Assert.Equal(1, semaine.Single(a => a.UserId == 1).SubServiceShiftConfigId);
        Assert.Equal(3, semaine.Single(a => a.UserId == 2).SubServiceShiftConfigId);
    }

    [Fact]
    public void Cas_S49_trois_fins_de_service_ramenees_a_deux_sans_toucher_aux_quotas()
    {
        var configs = new[] { Horaire(1, 8), Horaire(2, 9), Horaire(3, 11) }.ToDictionary(c => c.Id);
        // Agent 1 : lun 08h, mar 09h, mer 11h, jeu 08h, ven 11h (+ fermeture samedi) = 3 fins de service.
        // Agent 2 : lun 11h, mar 08h, mer 09h, jeu 08h, ven 09h = 1 fin de service.
        var semaine = new List<ShiftAssignment>
        {
            J(1, 0, 1), J(1, 1, 2), J(1, 2, 3), J(1, 3, 1), J(1, 4, 3),
            J(2, 0, 3), J(2, 1, 1), J(2, 2, 2), J(2, 3, 1), J(2, 4, 2),
        };
        string Quotas() => string.Join(" ", semaine.GroupBy(a => (a.AssignedDate, a.SubServiceShiftConfigId))
            .OrderBy(g => g.Key.AssignedDate).ThenBy(g => g.Key.SubServiceShiftConfigId).Select(g => $"{g.Key}:{g.Count()}"));
        var quotasAvant = Quotas();

        var echanges = RotationFinJournee.LisserFinsDeService(semaine, semaine, configs, Agents(2),
            finsSamedi: new Dictionary<int, int> { [1] = 1 });

        Assert.Equal(1, echanges);
        int Fins(int u) => semaine.Count(a => a.UserId == u && a.SubServiceShiftConfigId == 3) + (u == 1 ? 1 : 0);
        Assert.Equal(2, Fins(1));
        Assert.Equal(2, Fins(2));
        // Quotas de chaque jour inchangés.
        Assert.Equal(quotasAvant, Quotas());
        // Jamais deux jours de suite sur le même horaire.
        foreach (var u in new[] { 1, 2 })
        {
            var suite = semaine.Where(a => a.UserId == u).OrderBy(a => a.AssignedDate).Select(a => a.SubServiceShiftConfigId).ToList();
            for (var i = 1; i < suite.Count; i++) Assert.NotEqual(suite[i - 1], suite[i]);
        }
    }

    [Fact]
    public void Pas_d_echange_si_l_ecart_de_fins_de_service_est_d_un_seul()
    {
        var configs = new[] { Horaire(1, 8), Horaire(2, 9), Horaire(3, 11) }.ToDictionary(c => c.Id);
        var semaine = new List<ShiftAssignment>
        {
            J(1, 0, 3), J(1, 1, 1), J(1, 2, 3), J(1, 3, 2), J(1, 4, 1),   // 2 fins de service
            J(2, 0, 1), J(2, 1, 3), J(2, 2, 2), J(2, 3, 1), J(2, 4, 2),   // 1 fin de service
        };
        Assert.Equal(0, RotationFinJournee.LisserFinsDeService(semaine, semaine, configs, Agents(2)));
    }

    [Fact]
    public void Fins_de_service_pas_d_echange_entre_niveaux_ni_sur_une_journee_figee()
    {
        var configs = new[] { Horaire(1, 8), Horaire(2, 9), Horaire(3, 11) }.ToDictionary(c => c.Id);
        var agents = new Dictionary<int, User> { [1] = new() { Id = 1, Level = 2 }, [2] = new() { Id = 2, Level = 3 } };
        var semaine = new List<ShiftAssignment>
        {
            J(1, 0, 3), J(1, 1, 1), J(1, 2, 3), J(1, 3, 2), J(1, 4, 3),
            J(2, 0, 1), J(2, 1, 2), J(2, 2, 1), J(2, 3, 1), J(2, 4, 2),
        };
        Assert.Equal(0, RotationFinJournee.LisserFinsDeService(semaine, semaine, configs, agents));

        var memeNiveau = Agents(2);
        foreach (var a in semaine.Where(a => a.UserId == 1)) a.IsManagerOverride = true; // journées corrigées à la main
        Assert.Equal(0, RotationFinJournee.LisserFinsDeService(semaine, semaine, configs, memeNiveau));
    }

    // ---- Alternance G1 / G2 au passage d'année (2026 compte 53 semaines ISO) ----

    [Fact]
    public void Groupe_samedi_identique_a_l_ancienne_regle_jusqu_a_fin_2026()
    {
        for (var lundi = new DateOnly(2021, 1, 4); lundi <= new DateOnly(2026, 12, 28); lundi = lundi.AddDays(7))
        {
            var iso = System.Globalization.ISOWeek.GetWeekOfYear(lundi.ToDateTime(TimeOnly.MinValue));
            Assert.Equal(iso % 2 == 0 ? 1 : 2, AlternanceSamedi.GroupePourSemaine(lundi));
            Assert.Equal(AlternanceSamedi.GroupePourSemaine(lundi), AlternanceSamedi.GroupePourSemaine(lundi.AddDays(5)));
        }
    }

    [Fact]
    public void Groupe_samedi_alterne_sans_double_samedi_au_passage_S53_S01()
    {
        // Sam. 19/12 (S51), 26/12 (S52), 02/01 (S53), 09/01 (2027-S01), 16/01 (S02)
        var groupes = new[] { 0, 7, 14, 21, 28 }
            .Select(j => AlternanceSamedi.GroupePourSemaine(new DateOnly(2026, 12, 19).AddDays(j)))
            .ToArray();
        Assert.Equal("2,1,2,1,2", string.Join(",", groupes));

        for (var lundi = new DateOnly(2026, 1, 5); lundi <= new DateOnly(2032, 12, 27); lundi = lundi.AddDays(7))
            Assert.NotEqual(AlternanceSamedi.GroupePourSemaine(lundi), AlternanceSamedi.GroupePourSemaine(lundi.AddDays(7)));
    }

    [Fact]
    public void Semaine_precedente_exacte_y_compris_apres_une_S53()
    {
        Assert.Equal("2026-W53", AlternanceSamedi.SemainePrecedente("2027-W01"));
        Assert.Equal("2025-W52", AlternanceSamedi.SemainePrecedente("2026-W01"));
        Assert.Equal("2026-W48", AlternanceSamedi.SemainePrecedente("2026-W49"));
        Assert.Equal("2026-W52", AlternanceSamedi.SemainePrecedente("2026-W53"));
    }

    [Fact]
    public void Rang_horaire_du_samedi_avance_a_chaque_samedi_travaille_meme_en_fin_d_annee()
    {
        foreach (var groupe in new[] { 1, 2 })
        {
            var rangs = new List<int>();
            for (var lundi = new DateOnly(2026, 10, 5); lundi <= new DateOnly(2027, 3, 29); lundi = lundi.AddDays(7))
                if (AlternanceSamedi.GroupePourSemaine(lundi) == groupe)
                    rangs.Add(AlternanceSamedi.RangHoraireSamedi(0, lundi, 2));
            for (var i = 1; i < rangs.Count; i++)
                Assert.NotEqual(rangs[i - 1], rangs[i]);
        }
        Assert.InRange(AlternanceSamedi.RangHoraireSamedi(7, new DateOnly(2019, 6, 3), 3), 0, 2);
        Assert.Equal(0, AlternanceSamedi.RangHoraireSamedi(5, new DateOnly(2026, 11, 30), 0));
    }
}

using Planning.Application.Pointage;
using Xunit;

namespace Planning.UnitTests;

/// <summary>
/// v167 — Un retard d'arrivée ne se compte que contre un planning envoyé à l'agent avant le jour. Cas réel :
/// semaine du 09/11/2026 envoyée le 25/11 à 13h56 ; l'agent avait suivi le planning diffusé hors de l'application.
/// </summary>
public class PlanningCommuniqueV167Tests
{
    // Heure de Paris en novembre (UTC+1), sans dépendre de la base des fuseaux du conteneur de tests.
    private static readonly TimeZoneInfo Paris = TimeZoneInfo.CreateCustomTimeZone("Paris-hiver", TimeSpan.FromHours(1), "Paris", "Paris");
    private static readonly DateOnly Lundi = new(2026, 11, 9);

    [Fact]
    public void Planning_envoye_apres_le_jour_le_retard_ne_compte_pas()
    {
        var envoi = new DateTime(2026, 11, 25, 12, 56, 1, DateTimeKind.Utc);
        var (compte, envoyeLe) = PlanningCommunique.Evaluer(Lundi, envoi, envoi, envoi, envoi, false, Paris);
        Assert.False(compte);
        Assert.Equal(new DateTime(2026, 11, 25, 13, 56, 1), envoyeLe);
    }

    [Fact]
    public void Planning_envoye_la_veille_le_retard_compte()
    {
        var veille = new DateTime(2026, 11, 8, 18, 0, 0, DateTimeKind.Utc);
        Assert.True(PlanningCommunique.Evaluer(Lundi, veille, null, null, null, false, Paris).RetardCompte);
    }

    [Fact]
    public void Planning_envoye_le_jour_meme_le_retard_ne_compte_pas()
    {
        var matin = new DateTime(2026, 11, 9, 6, 0, 0, DateTimeKind.Utc);
        Assert.False(PlanningCommunique.Evaluer(Lundi, matin, null, null, null, false, Paris).RetardCompte);
    }

    [Fact]
    public void Envoi_tard_le_soir_en_heure_de_Paris_compte_pour_le_lendemain()
    {
        // 23h30 à Paris le 08/11 = 22h30 UTC : envoyé la veille.
        var soir = new DateTime(2026, 11, 8, 22, 30, 0, DateTimeKind.Utc);
        Assert.True(PlanningCommunique.Evaluer(Lundi, soir, null, null, null, false, Paris).RetardCompte);
    }

    [Fact]
    public void Envoi_a_l_equipe_vaut_pour_un_agent_sans_notification()
    {
        var veille = new DateTime(2026, 11, 6, 10, 0, 0, DateTimeKind.Utc);
        var apres = new DateTime(2026, 11, 25, 10, 0, 0, DateTimeKind.Utc);
        Assert.True(PlanningCommunique.Evaluer(Lundi, null, veille, apres, apres, false, Paris).RetardCompte);
        // Le premier envoi à l'agent lui-même l'emporte sur celui de l'équipe.
        Assert.False(PlanningCommunique.Evaluer(Lundi, apres, veille, apres, apres, false, Paris).RetardCompte);
    }

    [Fact]
    public void Enregistre_jamais_envoye_le_retard_ne_compte_pas()
        => Assert.False(PlanningCommunique.Evaluer(Lundi, null, null, null, new DateTime(2026, 11, 1), false, Paris).RetardCompte);

    [Fact]
    public void Ancien_planning_sans_aucune_trace_d_envoi_comportement_d_avant()
        => Assert.True(PlanningCommunique.Evaluer(Lundi, null, null, null, null, false, Paris).RetardCompte);

    [Fact]
    public void Journee_importee_du_planning_diffuse_hors_application_le_retard_compte()
    {
        var apres = new DateTime(2026, 11, 25, 10, 0, 0, DateTimeKind.Utc);
        Assert.True(PlanningCommunique.Evaluer(Lundi, apres, apres, apres, apres, true, Paris).RetardCompte);
    }

    [Fact]
    public void Calcul_sans_retard_d_arrivee_garde_le_depassement_de_pause()
    {
        // Prévu 09:00 (planning envoyé après coup), arrivée 10:07, 1 h 40 de pause pour 1 h 20 autorisées.
        var planning = new PlanningJour(new TimeOnly(9, 0), 80, false, false, "Shift 2", 460, PlanningSources.Publie);
        var pointages = new[]
        {
            new DateTime(2026, 11, 9, 10, 7, 0), new DateTime(2026, 11, 9, 13, 0, 0),
            new DateTime(2026, 11, 9, 14, 40, 0), new DateTime(2026, 11, 9, 19, 0, 0),
        };
        var compte = PointageCalculator.CalculerJour(Lundi, pointages, planning, new DateOnly(2026, 12, 16), 5, 0, 80);
        Assert.Equal(67, compte.RetardEntreeMinutes);

        var nonCompte = PointageCalculator.CalculerJour(Lundi, pointages, planning, new DateOnly(2026, 12, 16), 5, 0, 80, retardArriveeCompte: false);
        Assert.Equal(0, nonCompte.RetardEntreeMinutes);
        Assert.Equal(20, nonCompte.RetardPauseMinutes);
        Assert.Equal(PointageJourStatuts.Retard, nonCompte.Statut);
        Assert.Equal(compte.ProductionMinutes, nonCompte.ProductionMinutes);
    }

    [Fact]
    public void Calcul_sans_retard_d_arrivee_a_l_heure_si_pause_respectee()
    {
        var planning = new PlanningJour(new TimeOnly(11, 0), 80, false, false, "Shift 4", 460, PlanningSources.Publie);
        // Arrivée 07:55 pour un « 11:00 » jamais reçu ; journée finie 17:01 (avant 11:00 + journée) : pas un manque de pointage.
        var pointages = new[]
        {
            new DateTime(2026, 11, 12, 7, 55, 0), new DateTime(2026, 11, 12, 12, 0, 0),
            new DateTime(2026, 11, 12, 13, 15, 0), new DateTime(2026, 11, 12, 17, 1, 0),
        };
        var r = PointageCalculator.CalculerJour(new DateOnly(2026, 11, 12), pointages, planning, new DateOnly(2026, 12, 16), 5, 0, 80, retardArriveeCompte: false);
        Assert.Equal(PointageJourStatuts.AHeure, r.Statut);
        Assert.Equal(0, r.RetardTotalMinutes);
    }

    [Fact]
    public void Depart_avant_l_heure_prevue_jamais_recue_n_est_pas_un_manque_de_pointage()
    {
        var planning = new PlanningJour(new TimeOnly(11, 0), 80, false, false, "Shift 4", 460, PlanningSources.Publie);
        var pointages = new[] { new DateTime(2026, 11, 12, 6, 0, 0), new DateTime(2026, 11, 12, 10, 30, 0) };
        var jour = new DateOnly(2026, 11, 12);
        Assert.Equal(PointageJourStatuts.PointageManquant,
            PointageCalculator.CalculerJour(jour, pointages, planning, new DateOnly(2026, 12, 16), 5, 0, 80).Statut);
        Assert.Equal(PointageJourStatuts.AHeure,
            PointageCalculator.CalculerJour(jour, pointages, planning, new DateOnly(2026, 12, 16), 5, 0, 80, retardArriveeCompte: false).Statut);
    }
}

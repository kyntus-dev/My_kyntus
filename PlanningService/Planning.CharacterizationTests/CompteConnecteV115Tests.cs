using Microsoft.AspNetCore.Http;
using Planning.API.Securite;

namespace PlanningService.CharacterizationTests;

/// <summary>v115 — L'identifiant de compte de l'adresse est toujours celui du compte connecté.</summary>
public class CompteConnecteV115Tests
{
    private static string? Corrige(string chemin, string requete, int compte = 12) =>
        CompteConnecteRequete.Corriger(chemin, new QueryString(requete), compte)?.Value;

    [Fact]
    public void Un_autre_identifiant_est_remplace_par_le_compte_connecte()
    {
        Assert.Equal("?authUserId=12", Corrige("/api/planning/reinforcement-requests/5/volunteer-accept", "?authUserId=99"));
        Assert.Equal("?status=Open&authUserId=12", Corrige("/api/planning/change-requests", "?status=Open&authUserId=7"));
    }

    [Fact]
    public void Le_bon_identifiant_ne_change_rien()
    {
        Assert.Null(Corrige("/api/planning/reinforcement-requests/my", "?authUserId=12"));
        Assert.Null(Corrige("/api/planning/notifications", "?userId=12"));
    }

    [Fact]
    public void Les_listes_de_demandes_recoivent_le_compte_s_il_manque()
    {
        Assert.Equal("?status=Open&authUserId=12", Corrige("/api/planning/reinforcement-requests", "?status=Open"));
        Assert.Equal("?authUserId=12", Corrige("/api/planning/pending-requests-summary", ""));
    }

    [Fact]
    public void Notifications_userId_est_le_compte_connecte()
    {
        Assert.Equal("?userId=12", Corrige("/api/planning/notifications/read-all", "?userId=3"));
    }

    [Fact]
    public void Hors_planning_ou_sans_compte_rien_ne_change()
    {
        Assert.Null(Corrige("/api/floor", "?authUserId=99"));
        Assert.Null(Corrige("/api/planning/week/2026-W49", "?userId=99"));
        Assert.Null(Corrige("/api/planning/reinforcement-requests", "?authUserId=99", compte: 0));
    }
}

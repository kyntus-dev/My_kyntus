using Planning.Domain.Entities;
using Planning.Domain.Enums;
using Planning.Infrastructure.Services;
using Xunit;

namespace Planning.UnitTests;

/// <summary>v218 — Demande exceptionnelle approuvée : c'est l'heure demandée qui est posée, quoi que devienne l'horaire.</summary>
public class HoraireDemandeExceptionnelleV218Tests
{
    private static SubServiceShiftConfig S(int id, string label, int h, int m = 0, int duree = 8, bool samedi = false) =>
        new() { Id = id, Label = label, StartTime = new TimeOnly(h, m), WorkHours = duree, BreakDurationMinutes = 60, DisplayOrder = id, AppliesToSaturday = samedi };

    private static readonly TimeOnly Onze = new(11, 0);

    [Fact]
    public void Horaire_renomme_ou_deplace_la_meme_heure_est_retrouvee()
    {
        // « Shift 4 » commence maintenant à 12h ; 11h existe toujours, sous un autre nom.
        var pose = HoraireDemandeExceptionnelle.Resoudre(Onze, "Shift 4", [S(1, "Shift 1", 8), S(3, "Shift 3", 11), S(4, "Shift 4", 12)]);
        Assert.Equal(3, pose!.Horaire.Id);
        Assert.Null(pose.Debut);
    }

    [Fact]
    public void Deux_horaires_a_la_meme_heure_le_nom_departage()
    {
        var pose = HoraireDemandeExceptionnelle.Resoudre(Onze, "shift b", [S(1, "Shift A", 11), S(2, "Shift B", 11)]);
        Assert.Equal(2, pose!.Horaire.Id);
    }

    [Fact]
    public void Horaire_retire_l_heure_demandee_est_posee_telle_quelle()
    {
        var pose = HoraireDemandeExceptionnelle.Resoudre(Onze, "Shift 4", [S(1, "Shift 1", 8), S(2, "Shift 2", 10)]);
        Assert.Equal(2, pose!.Horaire.Id);
        Assert.Equal(Onze, pose.Debut);
        Assert.Equal(new TimeOnly(20, 0), pose.Fin);
    }

    [Fact]
    public void Samedi_duree_du_samedi()
    {
        List<SubServiceShiftConfig> semaine = [S(1, "Shift 1", 8), S(2, "Shift 2", 10)];
        List<SubServiceShiftConfig> samedi = [S(8, "Samedi", 9, duree: 4, samedi: true), S(9, "Samedi 2", 13, duree: 4, samedi: true)];
        Assert.Equal(1, HoraireDemandeExceptionnelle.Resoudre(new TimeOnly(8, 0), "Shift 1", semaine, samedi)!.Horaire.Id);
        Assert.Equal(9, HoraireDemandeExceptionnelle.Resoudre(new TimeOnly(13, 0), "x", semaine, samedi)!.Horaire.Id);
        var pose = HoraireDemandeExceptionnelle.Resoudre(new TimeOnly(9, 30), "x", semaine, samedi)!;
        Assert.Equal(8, pose.Horaire.Id);
        Assert.Equal(new TimeOnly(14, 30), pose.Fin);
    }

    [Fact]
    public void Heure_inconnue_ou_aucun_horaire_rien_n_est_invente()
    {
        Assert.Null(HoraireDemandeExceptionnelle.Resoudre(null, null, [S(1, "Shift 1", 8)]));
        Assert.Null(HoraireDemandeExceptionnelle.Resoudre(Onze, "Shift 4", []));
    }

    [Fact]
    public void Fin_apres_minuit_horaire_le_plus_proche_sans_heure_exacte()
    {
        var pose = HoraireDemandeExceptionnelle.Resoudre(new TimeOnly(20, 0), "x", [S(1, "Shift 1", 14)]);
        Assert.Equal(1, pose!.Horaire.Id);
        Assert.Null(pose.Debut);
    }

    [Theory]
    [InlineData(PlanningExceptionalRequestStatus.PendingSupervisor, true)]
    [InlineData(PlanningExceptionalRequestStatus.PendingRh, true)]
    [InlineData(PlanningExceptionalRequestStatus.Approved, false)]
    [InlineData(PlanningExceptionalRequestStatus.Rejected, false)]
    [InlineData(PlanningExceptionalRequestStatus.Cancelled, false)]
    public void RH_tranche_toute_demande_en_attente(PlanningExceptionalRequestStatus statut, bool attendu) =>
        Assert.Equal(attendu, PlanningExceptionalRequestService.EnAttente(new PlanningExceptionalRequest { Status = statut }));
}

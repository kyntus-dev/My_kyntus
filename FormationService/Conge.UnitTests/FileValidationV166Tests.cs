using Conge.Application.Queries.GetDemandesByManager;
using Conge.Domain.Enums;
using Xunit;

namespace Conge.UnitTests;

/// <summary>
/// v166 — « Validation des congés » : l'Admin voit toutes les demandes, à chaque étape ; un superviseur, un chef de
/// projet ou un référent voit exactement les demandes de son périmètre (le même que le contrôle de la validation),
/// jamais les siennes ; personne d'autre que l'Admin ne valide sa propre demande.
/// </summary>
public class FileValidationV166Tests
{
    private const int Annee = 2026;
    private static readonly DateTime Debut = new(2026, 12, 21);
    private static readonly DateTime Fin = new(2026, 12, 24);

    [Theory]
    [InlineData(StatutDemande.EnAttente)]     // en attente du superviseur
    [InlineData(StatutDemande.EnAttenteRh)]   // en attente de la RH
    [InlineData(StatutDemande.Validee)]
    [InlineData(StatutDemande.Refusee)]
    [InlineData(StatutDemande.Annulee)]
    public void Admin_voit_toutes_les_etapes(StatutDemande statut)
        => Assert.True(FileValidation.PourAdmin(statut, Debut, Fin, Annee));

    [Fact]
    public void Admin_garde_une_demande_a_decider_meme_ancienne()
    {
        var vieux = new DateTime(2023, 3, 1);
        Assert.True(FileValidation.PourAdmin(StatutDemande.EnAttente, vieux, vieux, Annee));
        Assert.True(FileValidation.PourAdmin(StatutDemande.EnAttenteRh, vieux, vieux, Annee));
        // Une décision ancienne reste dans l'historique, pas dans la file.
        Assert.False(FileValidation.PourAdmin(StatutDemande.Validee, vieux, vieux, Annee));
    }

    [Fact]
    public void Responsable_voit_son_perimetre_et_rien_d_autre()
    {
        var soi = Guid.NewGuid();
        var agent = Guid.NewGuid();
        var horsPerimetre = Guid.NewGuid();
        var perimetre = new HashSet<Guid> { agent };

        Assert.True(FileValidation.PourResponsable(agent, StatutDemande.EnAttente, Debut, Fin, perimetre, soi, Annee));
        Assert.True(FileValidation.PourResponsable(agent, StatutDemande.Validee, Debut, Fin, perimetre, soi, Annee));
        // Demande d'un agent qui n'est plus (ou pas) dans son périmètre : ni visible, ni validable.
        Assert.False(FileValidation.PourResponsable(horsPerimetre, StatutDemande.EnAttente, Debut, Fin, perimetre, soi, Annee));
    }

    [Fact]
    public void Responsable_ne_voit_jamais_sa_propre_demande()
    {
        var soi = Guid.NewGuid();
        var perimetre = new HashSet<Guid> { soi }; // même si l'annuaire le compte dans son périmètre
        Assert.False(FileValidation.PourResponsable(soi, StatutDemande.EnAttente, Debut, Fin, perimetre, soi, Annee));
    }

    [Fact]
    public void Sa_propre_demande_est_reconnue_par_le_jeton_ou_par_l_annuaire()
    {
        var jeton = Guid.NewGuid();
        var annuaire = Guid.NewGuid();
        Assert.True(FileValidation.EstSaPropreDemande(jeton, jeton, null));
        Assert.True(FileValidation.EstSaPropreDemande(annuaire, jeton, annuaire));
        Assert.False(FileValidation.EstSaPropreDemande(Guid.NewGuid(), jeton, annuaire));
    }
}

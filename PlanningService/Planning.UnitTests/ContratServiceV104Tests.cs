using Planning.Application.Employes;
using Planning.Domain.Entities;
using Planning.Infrastructure.Services;
using Xunit;

namespace Planning.UnitTests;

/// <summary>
/// v104 — Contrat de service (auto-entrepreneur), lecture des types de contrat des fichiers RH et mise à
/// jour du contrat par le fichier RH de référence. Données fictives.
/// </summary>
public class ContratServiceV104Tests
{
    private static readonly DateOnly Aujourdhui = new(2026, 12, 1);

    [Theory]
    [InlineData("CDI", ContractType.CDI)]
    [InlineData("CDD ", ContractType.CDD)]
    [InlineData("CDD-CDI", ContractType.CDI)]
    [InlineData("CI-Anapec", ContractType.ANAPEC)]
    [InlineData("Anapec-CI", ContractType.ANAPEC)]
    [InlineData("CI-Anapec/CDI", ContractType.CDI)]
    [InlineData("ANAPEC", ContractType.ANAPEC)]
    [InlineData("Stage", ContractType.Stage)]
    [InlineData("Contrat de service", ContractType.ContratService)]
    [InlineData("Contrat de service (auto-entrepreneur)", ContractType.ContratService)]
    [InlineData("Auto-entrepreneur", ContractType.ContratService)]
    [InlineData("ContratService", ContractType.ContratService)]
    public void Types_des_fichiers_RH_reconnus(string texte, ContractType attendu) =>
        Assert.Equal(attendu, ContractTypes.DepuisTexte(texte));

    [Fact]
    public void Type_absent() => Assert.Null(ContractTypes.DepuisTexte(null));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Inconnu")]
    public void Type_non_reconnu(string texte) => Assert.Null(ContractTypes.DepuisTexte(texte));

    [Fact]
    public void Libelle_et_date_de_fin()
    {
        Assert.Equal("Contrat de service (auto-entrepreneur)", ContractTypes.Libelle(ContractType.ContratService));
        Assert.Equal("CDI", ContractTypes.Libelle(ContractType.CDI));
        Assert.False(ContractTypes.FinObligatoire(ContractType.ContratService));
        Assert.False(ContractTypes.FinObligatoire(ContractType.CDI));
        Assert.True(ContractTypes.FinObligatoire(ContractType.CDD));
        Assert.True(ContractTypes.FinObligatoire(ContractType.ANAPEC));
        Assert.Equal(4, (int)ContractType.ContratService); // ajouté en fin : les contrats existants gardent leur type
    }

    [Fact]
    public void Cible_salarie_date_d_embauche_et_type_du_fichier()
    {
        var v = new FicheReference.Valeurs
        {
            TypeContrat = "CDD-CDI", DateAnciennete = new DateOnly(2024, 9, 12), DateEmbauche = new DateOnly(2025, 1, 5),
            TypeEmploye = TypesEmploye.Salarie,
        };
        var c = FicheContratSynchro.CibleDepuis(v)!;
        Assert.Equal((ContractType.CDI, new DateOnly(2025, 1, 5), (DateOnly?)null), (c.Type, c.Debut, c.Fin));
        v.DateEmbauche = null;
        Assert.Equal(new DateOnly(2024, 9, 12), FicheContratSynchro.CibleDepuis(v)!.Debut);
        v.TypeContrat = null;
        Assert.Null(FicheContratSynchro.CibleDepuis(v));
    }

    [Fact]
    public void Cible_sous_traitant_contrat_de_service_date_d_entree()
    {
        var v = new FicheReference.Valeurs
        {
            TypeEmploye = TypesEmploye.SousTraitant, DateAnciennete = new DateOnly(2024, 5, 15), DateEntree = new DateOnly(2025, 11, 1),
            DateSortie = new DateOnly(2026, 2, 21),
        };
        var c = FicheContratSynchro.CibleDepuis(v)!;
        Assert.Equal((ContractType.ContratService, new DateOnly(2025, 11, 1), (DateOnly?)new DateOnly(2026, 2, 21)), (c.Type, c.Debut, c.Fin));
    }

    [Fact]
    public void Sans_contrat_un_contrat_est_cree()
    {
        var cible = new FicheContratSynchro.Cible(ContractType.ContratService, new DateOnly(2025, 11, 1), null);
        Assert.Single(FicheContratSynchro.Comparer(null, cible), m => m.Cle == FicheContratSynchro.ChampCreation);
        var (modifs, cree) = FicheContratSynchro.Appliquer(7, null, cible, Aujourdhui);
        Assert.NotNull(cree);
        Assert.Equal((7, ContractType.ContratService, ContractStatus.Actif, 0), (cree!.UserId, cree.Type, cree.Status, cree.ProbationDays ?? -1));
        Assert.Equal(new DateTime(2025, 11, 1), cree.StartDate);
        Assert.Null(cree.EndDate);
        Assert.Single(modifs);

        var cdi = FicheContratSynchro.Appliquer(8, null, new FicheContratSynchro.Cible(ContractType.CDI, new DateOnly(2026, 11, 2), null), Aujourdhui).Cree!;
        Assert.Equal((ContractStatus.EnPeriodeEssai, new DateTime(2027, 1, 31)), (cdi.Status, cdi.ProbationEndDate!.Value));
        var parti = FicheContratSynchro.Appliquer(9, null, new FicheContratSynchro.Cible(ContractType.CDD, new DateOnly(2025, 1, 5), new DateOnly(2025, 9, 30)), Aujourdhui).Cree!;
        Assert.Equal((ContractStatus.Expire, (DateTime?)new DateTime(2025, 9, 30)), (parti.Status, parti.EndDate));
    }

    [Fact]
    public void Contrat_existant_type_et_date_mis_a_jour_puis_annulables()
    {
        var contrat = new Contract
        {
            Id = 3, UserId = 7, Type = ContractType.CDI, Status = ContractStatus.EnPeriodeEssai,
            StartDate = new DateTime(2025, 9, 1), ProbationDays = 90, ProbationEndDate = new DateTime(2025, 11, 30),
        };
        var cible = new FicheContratSynchro.Cible(ContractType.ContratService, new DateOnly(2025, 11, 1), null);
        var apercu = FicheContratSynchro.Comparer(contrat, cible);
        Assert.Equal(new[] { FicheContratSynchro.ChampType, FicheContratSynchro.ChampDebut }, apercu.Select(m => m.Cle));
        Assert.Equal("Contrat de service (auto-entrepreneur)", apercu[0].Nouvelle);

        var (modifs, cree) = FicheContratSynchro.Appliquer(7, contrat, cible, Aujourdhui);
        Assert.Null(cree);
        Assert.Equal((ContractType.ContratService, ContractStatus.Actif, new DateTime(2025, 11, 1)), (contrat.Type, contrat.Status, contrat.StartDate));
        Assert.Equal((0, (DateTime?)null), (contrat.ProbationDays ?? -1, contrat.ProbationEndDate));
        Assert.Equal(("CDI", "ContratService"), (modifs[0].Ancienne, modifs[0].Nouvelle));
        Assert.Equal(("2025-09-01", "2025-11-01"), (modifs[1].Ancienne, modifs[1].Nouvelle));
        Assert.Equal(("CDI", "Contrat de service (auto-entrepreneur)"), (FicheContratSynchro.Lisible(modifs[0]).Ancienne, FicheContratSynchro.Lisible(modifs[0]).Nouvelle));
        Assert.Equal("01/11/2025", FicheContratSynchro.Lisible(modifs[1]).Nouvelle);

        // Ré-import : rien à faire.
        Assert.Empty(FicheContratSynchro.Comparer(contrat, cible));
        Assert.Empty(FicheContratSynchro.Appliquer(7, contrat, cible, Aujourdhui).Modifications);

        // Annulation : valeurs remises, sauf si modifiées depuis.
        Assert.True(FicheContratSynchro.Restaurer(contrat, modifs[1].Cle, modifs[1].Ancienne, modifs[1].Nouvelle));
        Assert.Equal(new DateTime(2025, 9, 1), contrat.StartDate);
        contrat.Type = ContractType.CDD; // modifié à la main depuis
        Assert.False(FicheContratSynchro.Restaurer(contrat, modifs[0].Cle, modifs[0].Ancienne, modifs[0].Nouvelle));
        Assert.Equal(ContractType.CDD, contrat.Type);
    }

    [Fact]
    public void Date_corrigee_a_la_main_remise_par_le_prochain_fichier()
    {
        var contrat = new Contract { UserId = 1, Type = ContractType.CDI, Status = ContractStatus.Actif, StartDate = new DateTime(2025, 2, 1), ProbationDays = 90 };
        var (modifs, _) = FicheContratSynchro.Appliquer(1, contrat, new FicheContratSynchro.Cible(ContractType.CDI, new DateOnly(2025, 1, 5), null), Aujourdhui);
        Assert.Single(modifs);
        Assert.Equal(new DateTime(2025, 1, 5), contrat.StartDate);
        Assert.Equal(new DateTime(2025, 4, 5), contrat.ProbationEndDate);
    }
}

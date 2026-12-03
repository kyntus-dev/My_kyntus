using Planning.Application.DTOs;
using Planning.Application.Users;
using Xunit;

namespace Planning.UnitTests;

/// <summary>
/// v114 — Import du fichier « agents en formation » : la formation de chaque ligne (case, type,
/// date de début) vient du fichier ; la fin prévue vaut le début + 1 mois.
/// </summary>
public class ImportFormationV114Tests
{
    private static ImportEmployesRequest Lot(bool enFormation = false, string? type = null) =>
        new(1, new DateTime(2026, 12, 3), null, enFormation, type, new List<LigneImportEmployeDto>());

    private static LigneImportEmployeDto Ligne(
        bool? enFormation = null, string? type = null, DateOnly? debut = null, DateOnly? fin = null) =>
        new(2, "EL AMRANI", "Sara", "F576678", null, null, null, null, null, "0690750273",
            enFormation, type, debut, fin);

    [Fact]
    public void La_ligne_du_fichier_donne_la_formation_et_la_fin_un_mois_apres()
    {
        var f = FormationImportEmploye.Resoudre(
            Ligne(true, "non-contractuel", new DateOnly(2026, 11, 18)), Lot());

        Assert.True(f.EnFormation);
        Assert.Equal("non-contractuel", f.Type);
        Assert.Equal(new DateOnly(2026, 11, 18), f.Debut);
        Assert.Equal(new DateOnly(2026, 12, 18), f.FinPrevue);
    }

    [Fact]
    public void Une_fin_prevue_fournie_est_gardee()
    {
        var f = FormationImportEmploye.Resoudre(
            Ligne(true, "contractuel", new DateOnly(2026, 11, 18), new DateOnly(2027, 1, 15)), Lot());
        Assert.Equal(new DateOnly(2027, 1, 15), f.FinPrevue);
    }

    [Fact]
    public void Sans_indication_dans_le_fichier_le_lot_s_applique()
    {
        var hors = FormationImportEmploye.Resoudre(Ligne(), Lot());
        Assert.False(hors.EnFormation);
        Assert.Null(hors.Type);
        Assert.Null(hors.Debut);
        Assert.Null(hors.FinPrevue);

        var lot = FormationImportEmploye.Resoudre(Ligne(debut: new DateOnly(2026, 12, 7)), Lot(true, "contractuel"));
        Assert.True(lot.EnFormation);
        Assert.Equal("contractuel", lot.Type);
        Assert.Equal(new DateOnly(2027, 1, 7), lot.FinPrevue);
    }

    [Fact]
    public void Le_fichier_l_emporte_sur_le_lot()
    {
        var f = FormationImportEmploye.Resoudre(Ligne(false), Lot(true, "contractuel"));
        Assert.False(f.EnFormation);
        Assert.Null(f.Type);

        var t = FormationImportEmploye.Resoudre(
            Ligne(true, "non-contractuel", new DateOnly(2026, 11, 18)), Lot(true, "contractuel"));
        Assert.Equal("non-contractuel", t.Type);
    }

    [Fact]
    public void Fin_prevue_en_fin_de_mois()
    {
        Assert.Equal(new DateOnly(2027, 2, 28), FormationImportEmploye.FinPrevue(new DateOnly(2027, 1, 31)));
    }
}

using Planning.Infrastructure.Helpers;
using Xunit;

namespace Planning.UnitTests;

/// <summary>v193 — Semaine à cheval sur deux années : le 1er janvier est férié.</summary>
public class FeriesNouvelAnV193Tests
{
    [Fact]
    public void Semaine_du_28_decembre_contient_le_1er_janvier_ferie()
    {
        var feries = FrenchHolidayHelper.GetHolidaysForWeek(new DateOnly(2026, 12, 28));
        Assert.Contains(new DateOnly(2027, 1, 1), feries);
        Assert.Contains(new DateOnly(2026, 12, 25), feries);
        Assert.DoesNotContain(new DateOnly(2027, 1, 2), feries);
        // Avant v193 : seule l'année du lundi était lue.
        Assert.DoesNotContain(new DateOnly(2027, 1, 1), FrenchHolidayHelper.GetHolidays(2026));
    }

    [Fact]
    public void Semaine_dans_une_seule_annee_inchangee()
    {
        var lundi = new DateOnly(2027, 5, 3);
        Assert.Equal(FrenchHolidayHelper.GetHolidays(2027), FrenchHolidayHelper.GetHolidaysForWeek(lundi));
    }

    [Fact]
    public void Correction_des_cases_deja_generees()
    {
        var auj = new DateOnly(2026, 12, 23);
        var jan1 = new DateOnly(2027, 1, 1);
        var lundi = new DateOnly(2026, 12, 28);
        Assert.True(FrenchHolidayHelper.FerieOublieEnDebutDAnnee(jan1, lundi, false, false, false, auj));
        Assert.False(FrenchHolidayHelper.FerieOublieEnDebutDAnnee(jan1, lundi, true, false, false, auj));   // déjà férié
        Assert.False(FrenchHolidayHelper.FerieOublieEnDebutDAnnee(jan1, lundi, false, true, false, auj));   // modifiée à la main
        Assert.False(FrenchHolidayHelper.FerieOublieEnDebutDAnnee(jan1, lundi, false, false, true, auj));   // mode forcé
        Assert.False(FrenchHolidayHelper.FerieOublieEnDebutDAnnee(new DateOnly(2027, 1, 2), lundi, false, false, false, auj)); // samedi ouvré
        Assert.False(FrenchHolidayHelper.FerieOublieEnDebutDAnnee(jan1, lundi, false, false, false, new DateOnly(2027, 1, 5))); // passé
    }
}

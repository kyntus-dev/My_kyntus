using Conge.Domain.Entities;
using Xunit;

namespace Conge.UnitTests;

/// <summary>
/// v119 — L'ancienneté des congés suit la fiche RH (ancienneté, sinon embauche, sinon entrée), et non la date
/// du compte (jour de la synchronisation pour les comptes venus de l'annuaire).
/// </summary>
public class AncienneteFicheV119Tests
{
    private static EmployeSnapshot Snapshot(DateTime dateCompte) => EmployeSnapshot.Creer(
        Guid.NewGuid(), "ADIN ACHIJA", "MARIEN", "m@x.ma", Guid.Empty, Guid.Empty, "", dateCompte, false, "Employee",
        null, null, null, null);

    [Fact]
    public void V132_ordre_de_la_fiche_entree_puis_anciennete_puis_embauche()
    {
        var a = new DateOnly(2016, 11, 17); var e = new DateOnly(2025, 9, 1); var n = new DateOnly(2026, 9, 21);
        Assert.Equal(n, EmployeSnapshot.DateAncienneteFiche(a, e, n));
        Assert.Equal(a, EmployeSnapshot.DateAncienneteFiche(a, e, null));
        Assert.Equal(e, EmployeSnapshot.DateAncienneteFiche(null, e, null));
        Assert.Null(EmployeSnapshot.DateAncienneteFiche(null, null, null));
    }

    [Fact]
    public void La_date_de_la_fiche_remplace_la_date_de_synchronisation()
    {
        var s = Snapshot(new DateTime(2026, 8, 12, 0, 0, 0, DateTimeKind.Utc));
        Assert.True(s.MettreAJourDateAnciennete(new DateOnly(2025, 1, 2)));
        Assert.Equal(new DateTime(2025, 1, 2), s.DateEmbauche.Date);
        Assert.Equal(DateTimeKind.Utc, s.DateEmbauche.Kind);
        Assert.False(s.MettreAJourDateAnciennete(new DateOnly(2025, 1, 2))); // déjà à jour
    }

    [Fact]
    public void Le_compteur_suit_la_nouvelle_anciennete()
    {
        // Cas signalé : compte synchronisé le 12/08/2026, congés HTEL pris dès janvier 2026.
        var debut = new DateOnly(2024, 1, 1);
        var aujourdhui = new DateOnly(2026, 12, 7);
        Assert.Equal(4.5, CompteurConges.Acquis(new DateOnly(2026, 8, 12), debut, aujourdhui, false));
        // Avec une ancienneté réelle au 01/01/2026 : 11 mois complets → 16,5 j.
        Assert.Equal(16.5, CompteurConges.Acquis(new DateOnly(2026, 1, 1), debut, aujourdhui, false));
    }
}

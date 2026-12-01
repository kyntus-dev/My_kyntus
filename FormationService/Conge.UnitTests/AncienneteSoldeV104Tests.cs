using Conge.Domain.Entities;
using Xunit;

namespace Conge.UnitTests;

/// <summary>
/// v104 — La date d'ancienneté corrigée par le fichier RH recalcule le droit annuel (bonus de 1,5 jour
/// tous les 5 ans) sans toucher aux jours déjà pris.
/// </summary>
public class AncienneteSoldeV104Tests
{
    [Fact]
    public void Droit_annuel_recalcule_jours_pris_conserves()
    {
        var solde = SoldeConge.Initialiser(Guid.NewGuid(), PolitiqueConge.CalculerSoldeAnnuel(1, false), 2026);
        solde.DeduireJoursDejaPris(10);
        var avant = solde.SoldeInitial;

        var droit = PolitiqueConge.CalculerSoldeAnnuel(11, false); // ancienneté réelle : 11 ans → 2 bonus
        Assert.True(solde.RecalculerSoldeInitial(droit));
        Assert.Equal(droit, solde.SoldeInitial);
        Assert.True(solde.SoldeInitial > avant);
        Assert.Equal(10, solde.SoldeUtilise);
        Assert.Equal(droit - 10, solde.SoldeRestant);

        Assert.False(solde.RecalculerSoldeInitial(droit)); // déjà à jour
        Assert.Throws<ArgumentException>(() => solde.RecalculerSoldeInitial(-1));
    }
}

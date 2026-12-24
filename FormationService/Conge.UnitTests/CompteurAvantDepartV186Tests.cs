using Conge.Domain.Entities;
using Conge.Domain.Interfaces;
using Xunit;

namespace Conge.UnitTests;

/// <summary>
/// v186 — Les congés pris dans l'année du départ du compteur mais AVANT la date de départ (période soldée)
/// ne sont plus retirés : un agent dont l'ancienneté est au 21/09/2026 n'est plus à -23 j à cause de ses
/// congés de mars.
/// </summary>
public class CompteurAvantDepartV186Tests
{
    private static readonly DateOnly Depart = new(2026, 9, 21);

    [Fact]
    public void Conge_fini_avant_le_depart_entierement_exclu() =>
        Assert.Equal(10, CompteurConges.PartAvantDepart(new(2026, 3, 2), new(2026, 3, 13), 10, Depart));

    [Fact]
    public void Conge_a_partir_du_depart_entierement_compte()
    {
        Assert.Equal(0, CompteurConges.PartAvantDepart(new(2026, 9, 21), new(2026, 9, 25), 5, Depart));
        Assert.Equal(0, CompteurConges.PartAvantDepart(new(2026, 10, 5), new(2026, 10, 9), 5, Depart));
    }

    [Fact]
    public void Conge_a_cheval_au_prorata_des_jours()
    {
        // 14/09 → 27/09 : 7 jours calendaires sur 14 avant le départ.
        Assert.Equal(5, CompteurConges.PartAvantDepart(new(2026, 9, 14), new(2026, 9, 27), 10, Depart));
    }

    [Fact]
    public void Le_restant_ne_compte_que_les_jours_pris_depuis_le_depart()
    {
        var c = new CompteurCongesEtat(Depart, 3, 4.5, Pris: 4, AvantDepart: 24);
        Assert.Equal(0.5, c.Restant);
    }
}

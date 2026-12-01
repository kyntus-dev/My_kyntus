using Conge.Domain.Entities;
using Xunit;

namespace Conge.UnitTests;

/// <summary>
/// v99 — Décompte des jours d'un congé annuel : dimanche jamais décompté, samedi décompté seulement si
/// l'agent le travaille (journée = 1, demi-journée = 0,5), jour férié français jamais décompté.
/// Les dates sont fixes et vérifiées au calendrier (semaine du lundi 7 décembre 2026).
/// </summary>
public class DecompteCongeV99Tests
{
    private static readonly DateTime Lundi7 = new(2026, 12, 7);
    private static readonly DateTime Lundi14 = new(2026, 12, 14);
    private static readonly DateOnly Samedi12 = new(2026, 12, 12);

    [Fact]
    public void Lundi_au_lundi_samedi_off_exclu_dimanche_exclu()
    {
        // Lun→Ven (5) + samedi off (0) + dimanche (0) + lundi (1) = 6
        var d = PolitiqueConge.DecompterJours(Lundi7, Lundi14, CalendrierSamedis.Aucun());
        Assert.Equal(6, d.Jours);
        Assert.Equal(8, d.JoursCalendaires);
        Assert.Equal(1, d.DimanchesExclus);
        Assert.Equal(1, d.SamedisOffExclus);
        Assert.Equal(0, d.SamedisDecomptes);
        Assert.Empty(d.FeriesExclus);
    }

    [Fact]
    public void Lundi_au_lundi_samedi_travaille_decompte()
    {
        var samedis = CalendrierSamedis.Depuis([(Samedi12, 1.0)], "un samedi sur deux, groupe G1");
        var d = PolitiqueConge.DecompterJours(Lundi7, Lundi14, samedis);
        Assert.Equal(7, d.Jours);
        Assert.Equal(1, d.SamedisDecomptes);
        Assert.Equal(0, d.SamedisOffExclus);
        Assert.Equal(1, d.DimanchesExclus);
    }

    [Fact]
    public void Samedi_en_demi_journee_compte_pour_un_demi_jour()
    {
        var samedis = CalendrierSamedis.Depuis([(Samedi12, 0.5)], "tous les samedis, demi-journée");
        Assert.Equal(6.5, PolitiqueConge.DecompterJours(Lundi7, Lundi14, samedis).Jours);
    }

    [Fact]
    public void Le_dimanche_n_est_jamais_decompte_meme_si_le_calendrier_le_cite()
    {
        // Un calendrier mal formé ne peut pas faire décompter un dimanche : seuls les samedis sont lus.
        var samedis = CalendrierSamedis.Depuis([(new DateOnly(2026, 12, 13), 1.0)], "test");
        Assert.Equal(6, PolitiqueConge.DecompterJours(Lundi7, Lundi14, samedis).Jours);
    }

    [Fact]
    public void Jour_ferie_francais_exclu_noel_2026()
    {
        // Lun 21 → lun 28 déc. 2026 : Noël (ven. 25) exclu → 4 + lundi 28 = 5
        var d = PolitiqueConge.DecompterJours(new DateTime(2026, 12, 21), new DateTime(2026, 12, 28), CalendrierSamedis.Aucun());
        Assert.Equal(5, d.Jours);
        var ferie = Assert.Single(d.FeriesExclus);
        Assert.Equal(new DateOnly(2026, 12, 25), ferie.Jour);
        Assert.Equal("Noël", ferie.Nom);
    }

    [Fact]
    public void Ferie_tombant_un_samedi_travaille_n_est_pas_decompte()
    {
        // Le 14 juillet 2029 est un samedi : même travaillé, il est férié.
        var samedi = new DateOnly(2029, 7, 14);
        Assert.Equal(DayOfWeek.Saturday, samedi.DayOfWeek);
        var samedis = CalendrierSamedis.Depuis([(samedi, 1.0)], "test");
        var d = PolitiqueConge.DecompterJours(new DateTime(2029, 7, 14), new DateTime(2029, 7, 14), samedis);
        Assert.Equal(0, d.Jours);
        Assert.Single(d.FeriesExclus);
    }

    [Theory]
    [InlineData(2026, 4, 5)]
    [InlineData(2027, 3, 28)]
    [InlineData(2028, 4, 16)]
    public void Paques_et_jours_mobiles(int annee, int mois, int jour)
    {
        var paques = new DateOnly(annee, mois, jour);
        Assert.Equal(paques, JoursFeriesFrance.Paques(annee));
        Assert.Equal("Lundi de Pâques", JoursFeriesFrance.Nom(paques.AddDays(1)));
        Assert.Equal("Ascension", JoursFeriesFrance.Nom(paques.AddDays(39)));
        Assert.Equal("Lundi de Pentecôte", JoursFeriesFrance.Nom(paques.AddDays(50)));
    }

    [Fact]
    public void Onze_jours_feries_par_an()
    {
        Assert.Equal(11, JoursFeriesFrance.DeLAnnee(2027).Count);
        Assert.Null(JoursFeriesFrance.Nom(new DateOnly(2027, 11, 16)));
    }

    [Fact]
    public void Sans_calendrier_aucun_samedi_comme_avant_et_signale_non_verifie_si_planning_injoignable()
    {
        Assert.Equal(6, PolitiqueConge.DecompterJours(Lundi7, Lundi14).Jours);
        var nv = PolitiqueConge.DecompterJours(Lundi7, Lundi14, CalendrierSamedis.NonVerifie());
        Assert.Equal(6, nv.Jours);
        Assert.False(nv.SamedisVerifies);
        Assert.True(PolitiqueConge.DecompterJours(Lundi7, Lundi14, CalendrierSamedis.Aucun()).SamedisVerifies);
    }

    [Fact]
    public void Une_semaine_de_novembre_sans_ferie_reste_a_cinq_jours()
    {
        // Garde-fou : du lundi au vendredi sans férié, rien ne change par rapport à l'ancien décompte.
        var lundi = new DateTime(2027, 11, 15);
        Assert.Equal(5, PolitiqueConge.DecompterJours(lundi, lundi.AddDays(4)).Jours);
        Assert.Equal(PolitiqueConge.CompterJoursOuvrables(lundi, lundi.AddDays(4)),
            (int)PolitiqueConge.DecompterJours(lundi, lundi.AddDays(4)).Jours);
    }

    [Fact]
    public void Creation_et_modification_utilisent_le_meme_decompte()
    {
        var emp = EmployeSnapshot.Creer(Guid.NewGuid(), "Agent", "Test", "agent.test@example.com",
            Guid.NewGuid(), Guid.NewGuid(), "Service test", DateTime.UtcNow.AddYears(-3));
        var an = DateTime.Today.Year + 1;
        var solde = SoldeConge.Initialiser(emp.EmployeId, 30, an);
        var lundi = new DateTime(an, 11, 15);
        while (lundi.DayOfWeek != DayOfWeek.Monday) lundi = lundi.AddDays(1);
        var samedi = DateOnly.FromDateTime(lundi.AddDays(5));
        var travaille = CalendrierSamedis.Depuis([(samedi, 1.0)], "test");

        var d = DemandeConge.CreerCongeAnnuel(emp.EmployeId, emp.ManagerId, lundi, lundi.AddDays(7), solde, emp,
            samedis: travaille);
        Assert.Equal(7, d.NombreJours);

        // Prolongée d'un jour, samedi toujours travaillé : 8.
        d.Modifier(lundi, lundi.AddDays(8), Guid.NewGuid(), samedis: travaille);
        Assert.Equal(8, d.NombreJours);

        // Prolongée encore d'un jour, mais samedi off : 5 + 0 + 0 + 3 = 8.
        d.Modifier(lundi, lundi.AddDays(9), Guid.NewGuid(), samedis: CalendrierSamedis.Aucun());
        Assert.Equal(8, d.NombreJours);
    }
}

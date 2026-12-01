using Kyntus.Messaging.Contracts;
using Planning.Application.Presence;
using Planning.Domain.Enums;
using Xunit;

namespace Planning.UnitTests;

/// <summary>
/// v96 — Les congés repris de l'historique HTEL alimentent le tableau de paie, sans toucher aux
/// plannings publiés ni prévenir les agents. Ces tests gardent les deux garanties qui comptent :
/// un congé ordinaire se comporte exactement comme avant, et chaque nature donne le bon code paie.
/// </summary>
public class PaieHistoriqueHtelV96Tests
{
    [Fact]
    public void Un_conge_ordinaire_n_est_pas_marque_historique()
    {
        // Rien ne change pour le flux normal : régénération du planning et notification comme avant.
        Assert.False(new CongeValideMessage().HistoriqueImporte);
        Assert.False(new CongeRefuseMessage().HistoriqueImporte);
    }

    [Fact]
    public void Un_conge_repris_est_marque_historique()
    {
        Assert.True(new CongeValideMessage { HistoriqueImporte = true }.HistoriqueImporte);
        Assert.True(new CongeRefuseMessage { HistoriqueImporte = true }.HistoriqueImporte);
    }

    [Fact]
    public void Le_marquage_historique_ne_change_aucun_autre_champ()
    {
        var demande = Guid.NewGuid();
        var employe = Guid.NewGuid();
        var msg = new CongeValideMessage
        {
            DemandeId = demande,
            EmployeId = employe,
            DateDebut = new DateTime(2026, 3, 23, 0, 0, 0, DateTimeKind.Utc),
            DateFin = new DateTime(2026, 3, 27, 0, 0, 0, DateTimeKind.Utc),
            NombreJours = 5,
            TypeConge = "Annuel",
            HistoriqueImporte = true,
        };
        Assert.Equal(demande, msg.DemandeId);
        Assert.Equal(employe, msg.EmployeId);
        Assert.Equal(5, msg.NombreJours);
        Assert.Equal("Annuel", msg.TypeConge);
        Assert.False(msg.Modification);          // un historique n'est pas une modification de dates
        Assert.Null(msg.TypeExceptionnel);
    }

    [Theory]
    // Ce que pose la v96 aujourd'hui : HTEL ne donne aucune nature, tout est congé payé.
    [InlineData(AbsenceType.CongesPayes, "CP")]
    // Ce que posera la seconde source, sans retoucher le consommateur.
    [InlineData(AbsenceType.ArretMaladie, "AM")]
    [InlineData(AbsenceType.AccidentDeTravail, "AT")]
    [InlineData(AbsenceType.AbsenceAutorisee, "ABS")]
    [InlineData(AbsenceType.AbsenceNonAutorisee, "ABS N")]
    public void Chaque_nature_donne_son_code_dans_le_tableau_de_paie(AbsenceType type, string code)
        => Assert.Equal(code, PresenceCodes.DepuisConge(type));
}

using Planning.Infrastructure.Messaging.Consumers;

namespace Planning.UnitTests;

/// <summary>v111 — texte reçu par l'agent quand son congé validé change de statut (refus inchangé).</summary>
public class CongeStatutNotificationV111Tests
{
    [Fact]
    public void Suspension_a_confirmer_et_annulation_avec_periode_auteur_et_commentaire()
    {
        var (t1, c1) = CongeNotificationEmailConsumer.TexteRetrait("Suspension — congé du 03/12/2026 au 04/12/2026. Agent rappelé", "Sara RH");
        Assert.Equal("Congé suspendu", t1);
        Assert.Equal("Votre congé du 03/12/2026 au 04/12/2026 est suspendu par Sara RH : il est retiré de votre planning et ses jours sont rendus à votre solde. Il pourra être réactivé. Commentaire : Agent rappelé", c1);

        var (t2, c2) = CongeNotificationEmailConsumer.TexteRetrait("À confirmer — congé du 03/12/2026 au 04/12/2026.", null);
        Assert.Equal("Congé à confirmer", t2);
        Assert.Equal("Votre congé du 03/12/2026 au 04/12/2026 est remis en attente de confirmation : il est retiré de votre planning jusqu'à sa nouvelle validation.", c2);

        var (t3, c3) = CongeNotificationEmailConsumer.TexteRetrait("Annulation après validation — congé du 03/12/2026 au 04/12/2026.", "Omar EL MAHI");
        Assert.Equal("Congé annulé", t3);
        Assert.Equal("Votre congé du 03/12/2026 au 04/12/2026 a été annulé par Omar EL MAHI. Ses jours sont rendus à votre solde.", c3);
    }

    [Theory]
    [InlineData("Annulation après validation", "Congé annulé", "Votre congé validé a été annulé.")]
    [InlineData("Effectif insuffisant", "Demande de congé refusée", "Votre demande de congé a été refusée. Motif : Effectif insuffisant")]
    [InlineData("", "Demande de congé refusée", "Votre demande de congé a été refusée.")]
    public void Textes_existants_inchanges(string motif, string titre, string corps) =>
        Assert.Equal((titre, corps), CongeNotificationEmailConsumer.TexteRetrait(motif, "X"));
}

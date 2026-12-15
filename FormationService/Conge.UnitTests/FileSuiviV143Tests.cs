using Conge.Application.Queries.GetDemandesByManager;
using Conge.Domain.Enums;
using Xunit;

namespace Conge.UnitTests;

public class FileSuiviV143Tests
{
    [Fact]
    public void Garde_les_attentes_et_les_decisions_recentes()
    {
        var annee = 2026;
        // En attente : toujours.
        Assert.True(FileSuivi.Garder(StatutDemande.EnAttente, new DateTime(2020, 1, 1), new DateTime(2020, 1, 2), annee));
        // Validée cette année ou l'an dernier : dans l'onglet « Validées ».
        Assert.True(FileSuivi.Garder(StatutDemande.Validee, new DateTime(2026, 12, 16), new DateTime(2026, 12, 18), annee));
        Assert.True(FileSuivi.Garder(StatutDemande.Refusee, new DateTime(2025, 3, 1), new DateTime(2025, 3, 5), annee));
        // Congé à cheval sur l'année : gardé.
        Assert.True(FileSuivi.Garder(StatutDemande.Validee, new DateTime(2024, 12, 28), new DateTime(2025, 1, 3), annee));
        // Décision ancienne : hors file (consultable dans l'historique).
        Assert.False(FileSuivi.Garder(StatutDemande.Validee, new DateTime(2024, 5, 1), new DateTime(2024, 5, 3), annee));
    }
}

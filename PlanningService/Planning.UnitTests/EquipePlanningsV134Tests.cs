using Planning.Infrastructure.Services;
using Xunit;

namespace Planning.UnitTests;

public class EquipePlanningsV134Tests
{
    [Fact]
    public void Chaque_unite_du_perimetre_garde_ses_derniers_plannings()
    {
        // 12 unités très récentes (S51) et une unité Technicien publiée jusqu'en S50 : avant, la limite de
        // 10 plannings sur tout le périmètre masquait Technicien.
        var lundi = new DateOnly(2026, 12, 14);
        var publies = Enumerable.Range(1, 12).Select(i => (Id: 100 + i, SubServiceId: i, WeekStartDate: lundi)).ToList();
        publies.Add((Id: 30, SubServiceId: 30, WeekStartDate: lundi.AddDays(-7)));
        publies.Add((Id: 29, SubServiceId: 30, WeekStartDate: lundi.AddDays(-14)));
        publies.Add((Id: 28, SubServiceId: 30, WeekStartDate: lundi.AddDays(-21)));
        publies.Add((Id: 27, SubServiceId: 30, WeekStartDate: lundi.AddDays(-28)));

        var retenus = EquipePlanningsSelection.Choisir(publies);

        Assert.Equal(15, retenus.Count);
        Assert.Contains(30, retenus);
        Assert.DoesNotContain(27, retenus); // 3 derniers plannings par unité
    }
}

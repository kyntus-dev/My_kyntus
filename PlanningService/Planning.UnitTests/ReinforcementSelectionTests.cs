using Planning.Application.DTOs.Planning;
using Xunit;

namespace Planning.UnitTests;

/// <summary>v125 — Renfort du samedi : un créneau par agent, validés en une fois.</summary>
public class ReinforcementSelectionTests
{
    [Fact]
    public void Affectations_un_creneau_par_agent()
    {
        var dto = new SelectReinforcementVolunteersDto
        {
            Affectations =
            [
                new ReinforcementAffectationDto { UserId = 10, ShiftConfigId = 1 },
                new ReinforcementAffectationDto { UserId = 11, ShiftConfigId = 2 },
                new ReinforcementAffectationDto { UserId = 12, ShiftConfigId = 2 },
            ]
        };

        var res = ReinforcementSelection.CreneauxParAgent(dto);

        Assert.Equal(3, res.Count);
        Assert.Equal(1, res[10]);
        Assert.Equal(2, res[11]);
        Assert.Equal(2, res[12]);
    }

    [Fact]
    public void Affectations_remplacent_l_ancien_format()
    {
        var dto = new SelectReinforcementVolunteersDto
        {
            UserIds = [99],
            ShiftConfigId = 5,
            Affectations = [new ReinforcementAffectationDto { UserId = 10, ShiftConfigId = 1 }]
        };

        var res = ReinforcementSelection.CreneauxParAgent(dto);

        Assert.Equal(1, res.Count);
        Assert.False(res.ContainsKey(99));
    }

    [Fact]
    public void Agent_sans_creneau_refuse()
    {
        var dto = new SelectReinforcementVolunteersDto
        {
            Affectations = [new ReinforcementAffectationDto { UserId = 10, ShiftConfigId = 0 }]
        };

        var ex = Assert.Throws<InvalidOperationException>(() => ReinforcementSelection.CreneauxParAgent(dto));
        Assert.Contains("créneau", ex.Message);
    }

    [Fact]
    public void Ancien_format_tous_sur_le_meme_creneau()
    {
        var dto = new SelectReinforcementVolunteersDto { UserIds = [10, 11, 11, 0], ShiftConfigId = 3 };

        var res = ReinforcementSelection.CreneauxParAgent(dto);

        Assert.Equal(2, res.Count);
        Assert.True(res.Values.All(v => v == 3));
    }
}

using Xunit;

namespace Mantis.Core.Tests;

public sealed class PairingTests
{
    [Fact]
    public void FirstRoundSortsNamesAndAssignsAbsentOpponentAsBye()
    {
        PairingPlayer[] players =
        [
            new("a", 0, [], "Alfa", "Zeta"), new("b", 0, [], "Beta", "Alfa"), new("c", 0, []),
        ];
        var result = PairingRules.Swiss(players, () => 0);
        Assert.Equal(new Pairing("b", "a"), result.Tables[0]);
        Assert.Equal(new Pairing("c", null), result.Tables[1]);
        Assert.False(result.RequiresRepair);
    }
}

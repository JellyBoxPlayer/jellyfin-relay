using Jellyfin.Plugin.JellyboxRemote.Configuration;

namespace Jellyfin.Plugin.JellyboxRemote.Tests;

public sealed class SeatRulesTests
{
    private static readonly SeatAssignment Owner = new() { UserId = "owner", SeatId = "seat-1", Url = "https://a.tunnel.test", Label = "Owner" };

    [Fact]
    public void A_user_given_a_seat_keeps_it()
    {
        Assert.Equal(SeatDecision.Assigned, SeatRules.ForUser("owner", false, [Owner]));
    }

    [Fact]
    public void Someone_else_on_the_network_cannot_take_a_seat_nobody_gave_them()
    {
        Assert.Equal(SeatDecision.NotAssigned, SeatRules.ForUser("guest", false, []));
        Assert.Equal(SeatDecision.NotAssigned, SeatRules.ForUser("guest", false, [Owner]));
    }

    [Fact]
    public void An_administrator_takes_the_first_seat_only_while_nobody_holds_one()
    {
        Assert.Equal(SeatDecision.ClaimFirst, SeatRules.ForUser("admin", true, []));
        Assert.Equal(SeatDecision.NotAssigned, SeatRules.ForUser("admin", true, [Owner]));
    }
}

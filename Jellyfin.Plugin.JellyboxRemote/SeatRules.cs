using Jellyfin.Plugin.JellyboxRemote.Configuration;

namespace Jellyfin.Plugin.JellyboxRemote;

internal enum SeatDecision
{
    Assigned,
    ClaimFirst,
    NotAssigned,
}

internal static class SeatRules
{
    public static SeatDecision ForUser(string userId, bool isAdministrator, IReadOnlyCollection<SeatAssignment> seats)
    {
        if (seats.Any(s => s.UserId == userId))
        {
            return SeatDecision.Assigned;
        }

        return isAdministrator && seats.Count == 0 ? SeatDecision.ClaimFirst : SeatDecision.NotAssigned;
    }
}

using Jellyfin.Plugin.JellyboxRemote.Cloud;
using Jellyfin.Plugin.JellyboxRemote.Tunnel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.JellyboxRemote.Api;

public sealed record SeatView(string SeatId, string UserId, string Label, string Url);

public sealed record AssignSeatRequest(Guid UserId);

public sealed record SeatsHintView(string Text, string? Label, string? Url);

public sealed record AccountLinkView(string Label, string Url);

public sealed record StatusView(
    string State,
    string? Message,
    bool Linked,
    PairingView? Pairing,
    IReadOnlyList<SeatView> Seats,
    int? Plan,
    SeatsHintView? SeatsHint,
    AccountLinkView? AccountLink,
    IReadOnlyList<RelayNotice> Notices,
    string? Problem = null);

public sealed record InfoView(
    string? Url,
    string? Fingerprint,
    bool Connected,
    string? Reason,
    string PluginVersion,
    RelayNotice? Notice);

[ApiController]
[Route("JellyboxRemote")]
public class JellyboxRemoteController(RelayStatusStore status, PairingService pairing, SeatService seats) : ControllerBase
{
    [HttpGet("Status")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<ActionResult<StatusView>> GetStatus([FromQuery] bool fresh, CancellationToken cancellationToken)
    {
        await seats.RefreshAsync(fresh, cancellationToken).ConfigureAwait(false);
        return Status();
    }

    [HttpPost("Pairing")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<ActionResult<StatusView>> StartPairing()
    {
        await pairing.StartAsync().ConfigureAwait(false);
        return Status();
    }

    [HttpDelete("Pairing")]
    [Authorize(Policy = "RequiresElevation")]
    public ActionResult<StatusView> CancelPairing()
    {
        pairing.Cancel();
        return Status();
    }

    [HttpPost("LogOut")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<ActionResult<StatusView>> LogOut()
    {
        seats.Forget();
        await pairing.LogOutAsync().ConfigureAwait(false);
        return Status();
    }

    [HttpPost("Seats")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<ActionResult<StatusView>> AssignSeat([FromBody] AssignSeatRequest request, CancellationToken cancellationToken)
    {
        var reason = await seats.AssignAsync(request.UserId, cancellationToken).ConfigureAwait(false);
        return Status(reason);
    }

    [HttpDelete("Seats/{seatId}")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<ActionResult<StatusView>> ReleaseSeat(string seatId, CancellationToken cancellationToken)
    {
        await seats.ReleaseAsync(seatId, cancellationToken).ConfigureAwait(false);
        return Status();
    }

    [HttpGet("Info")]
    [Authorize]
    public async Task<ActionResult<InfoView>> GetInfo(CancellationToken cancellationToken)
    {
        var claim = User.FindFirst("Jellyfin-UserId")?.Value;
        if (!Guid.TryParse(claim, out var userId))
        {
            return new InfoView(null, status.Fingerprint, status.State == "Connected", "unknown_user", Plugin.Release, status.AppNotice);
        }

        var seat = await seats.ForUserAsync(userId, cancellationToken).ConfigureAwait(false);
        return new InfoView(seat.Url, status.Fingerprint, status.State == "Connected", seat.Reason, Plugin.Release, status.AppNotice);
    }

    private StatusView Status(string? problem = null)
    {
        var linked = Plugin.Instance?.Token.IsSet ?? false;
        var held = seats.Seats.Select(s => new SeatView(s.SeatId, s.UserId, s.Label, s.Url)).ToList();
        var cloud = Plugin.Instance?.Configuration.CloudUrl;
        var notices = status.Notices.Select(n => n with { Url = CloudAddress.Page(n.Url, cloud) }).ToList();
        var hint = seats.SeatsHint is { } h ? new SeatsHintView(h.Text, h.Label, CloudAddress.Page(h.Url, cloud)) : null;
        var link = seats.AccountLink is { } l && CloudAddress.Page(l.Url, cloud) is { } url ? new AccountLinkView(l.Label, url) : null;
        return new StatusView(
            status.State,
            status.Message,
            linked,
            pairing.Current,
            held,
            seats.Plan,
            hint,
            link,
            notices,
            problem);
    }
}

using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.JellyboxRemote.Cloud;
using Jellyfin.Plugin.JellyboxRemote.Configuration;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.JellyboxRemote;

public sealed record SeatLookup(string? Url, string? Reason);

public sealed class SeatService(IServerApplicationHost host, IUserManager users, ILogger<SeatService> logger) : IDisposable
{
    private static readonly HttpClient Http = CloudHttp.Create();

    private static readonly TimeSpan ReconcileEvery = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan RetryAfterFailure = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan FreshAtMost = TimeSpan.FromSeconds(10);

    private readonly SemaphoreSlim _gate = new(1, 1);

    private DateTime _nextReconcile = DateTime.MinValue;

    private DateTime _reconciledAt = DateTime.MinValue;

    public IReadOnlyList<SeatAssignment> Seats => Plugin.Instance?.Configuration.Seats ?? [];

    public int? Plan { get; private set; }

    public SeatsHint? SeatsHint { get; private set; }

    public AccountLink? AccountLink { get; private set; }

    public async Task<SeatLookup> ForUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (Refuse(userId, out var plugin, out var user, out var cloud) is { } reason)
        {
            return new SeatLookup(null, reason);
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var client = new PairingClient(Http, cloud);
            await ReconcileAsync(plugin, client, false, cancellationToken).ConfigureAwait(false);

            var id = userId.ToString("N");
            var isAdministrator = user.HasPermission(PermissionKind.IsAdministrator);
            switch (SeatRules.ForUser(id, isAdministrator, plugin.Configuration.Seats))
            {
                case SeatDecision.Assigned:
                    return new SeatLookup(plugin.Configuration.Seats.First(s => s.UserId == id).Url, null);
                case SeatDecision.ClaimFirst:
                    return await RequestAsync(plugin, client, user, cancellationToken).ConfigureAwait(false);
                default:
                    return new SeatLookup(null, "not_assigned");
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning("Could not ask Jellybox Link for a seat: {Message}", e.Message);
            return new SeatLookup(null, "cloud_unreachable");
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<string?> AssignAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (Refuse(userId, out var plugin, out var user, out var cloud) is { } reason)
        {
            return reason;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var client = new PairingClient(Http, cloud);
            if (plugin.Configuration.Seats.Any(s => s.UserId == userId.ToString("N")))
            {
                return null;
            }

            var result = await RequestAsync(plugin, client, user, cancellationToken).ConfigureAwait(false);
            if (result.Reason == "plan_full")
            {
                await ReconcileAsync(plugin, client, true, cancellationToken).ConfigureAwait(false);
            }

            return result.Reason;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning("Could not ask Jellybox Link for a seat: {Message}", e.Message);
            return "cloud_unreachable";
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RefreshAsync(bool fresh, CancellationToken cancellationToken)
    {
        var plugin = Plugin.Instance;
        var due = fresh ? DateTime.UtcNow - _reconciledAt >= FreshAtMost : DateTime.UtcNow >= _nextReconcile;
        if (plugin is null || !plugin.Token.IsSet || !due
            || !CloudAddress.TryParse(plugin.Configuration.CloudUrl, out var cloud))
        {
            return;
        }

        if (!await _gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            await ReconcileAsync(plugin, new PairingClient(Http, cloud), true, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private string? Refuse(Guid userId, out Plugin plugin, out User user, out Uri cloud)
    {
        plugin = Plugin.Instance!;
        user = null!;
        cloud = null!;
        if (plugin is null || !plugin.Token.IsSet)
        {
            return "unlinked";
        }

        var found = users.GetUserById(userId);
        if (found is null)
        {
            return "unknown_user";
        }

        user = found;
        if (string.IsNullOrEmpty(user.Password))
        {
            return "no_password";
        }

        if (!CloudAddress.TryParse(plugin.Configuration.CloudUrl, out var parsed))
        {
            return "cloud_unreachable";
        }

        cloud = parsed;
        return null;
    }

    private async Task<SeatLookup> RequestAsync(Plugin plugin, PairingClient client, User user, CancellationToken cancellationToken)
    {
        var id = user.Id.ToString("N");
        var result = await client.RequestSeatAsync(plugin.Token.Current, host.SystemId, id, user.Username, cancellationToken).ConfigureAwait(false);
        if (result.Seat is null)
        {
            return new SeatLookup(null, result.Reason);
        }

        plugin.Configuration.Seats.Add(new SeatAssignment
        {
            UserId = id,
            SeatId = result.Seat.Id,
            Url = result.Seat.Url,
            Label = result.Seat.Label,
        });
        plugin.SaveConfiguration();
        logger.LogInformation("Seat assigned to {User}", user.Username);
        return new SeatLookup(result.Seat.Url, null);
    }

    private async Task ReconcileAsync(Plugin plugin, PairingClient client, bool force, CancellationToken cancellationToken)
    {
        if (!force && DateTime.UtcNow < _nextReconcile)
        {
            return;
        }

        SeatList? held;
        try
        {
            held = await client.ListSeatsAsync(plugin.Token.Current, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            _nextReconcile = DateTime.UtcNow + RetryAfterFailure;
            logger.LogWarning("Could not check seats with Jellybox Link: {Message}", e.Message);
            return;
        }

        _nextReconcile = DateTime.UtcNow + ReconcileEvery;
        _reconciledAt = DateTime.UtcNow;
        if (held is null)
        {
            return;
        }

        Plan = held.Plan;
        SeatsHint = held.SeatsHint;
        AccountLink = held.AccountLink;
        var grants = held.Seats ?? [];
        var configuration = plugin.Configuration;
        var stale = configuration.Seats.Where(s => grants.All(h => h.Id != s.SeatId)).ToList();
        if (stale.Count == 0)
        {
            return;
        }

        foreach (var seat in stale)
        {
            configuration.Seats.Remove(seat);
            logger.LogInformation("Seat for {Label} is gone from Jellybox Link", seat.Label);
        }

        plugin.SaveConfiguration();
    }

    public async Task ReleaseAsync(string seatId, CancellationToken cancellationToken)
    {
        var plugin = Plugin.Instance;
        if (plugin is null)
        {
            return;
        }

        var configuration = plugin.Configuration;
        var seat = configuration.Seats.FirstOrDefault(s => s.SeatId == seatId);
        if (seat is null)
        {
            return;
        }

        if (plugin.Token.IsSet && CloudAddress.TryParse(configuration.CloudUrl, out var cloud))
        {
            try
            {
                await new PairingClient(Http, cloud).ReleaseSeatAsync(plugin.Token.Current, seatId, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
            {
                logger.LogWarning("Could not tell Jellybox Link the seat was released: {Message}", e.Message);
            }
        }

        configuration.Seats.Remove(seat);
        plugin.SaveConfiguration();
    }

    public void Dispose() => _gate.Dispose();

    public void Forget()
    {
        Plan = null;
        SeatsHint = null;
        AccountLink = null;
        _nextReconcile = DateTime.MinValue;
        var plugin = Plugin.Instance;
        if (plugin is null || plugin.Configuration.Seats.Count == 0)
        {
            return;
        }

        plugin.Configuration.Seats.Clear();
        plugin.SaveConfiguration();
    }
}

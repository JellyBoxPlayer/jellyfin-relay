using System.Collections.Immutable;
using Jellyfin.Plugin.JellyboxRemote.Tunnel;

namespace Jellyfin.Plugin.JellyboxRemote;

public sealed class RelayStatusStore
{
    private volatile TunnelStatus _current = new(TunnelState.NotConfigured);

    private ImmutableList<RelayNotice> _notices = [];

    public string State => _current.State.ToString();

    public string? Key => _current.Key;

    public string? Message => _current.Message;

    public string? Fingerprint { get; internal set; }

    public IReadOnlyList<RelayNotice> Notices => _notices;

    public RelayNotice? AppNotice => _notices.FirstOrDefault(n => !n.OwnerOnly);

    internal void ReportNotice(RelayNotice notice)
    {
        ImmutableInterlocked.Update(ref _notices, list =>
        {
            var rest = list.RemoveAll(n => n.Code == notice.Code);
            return notice.Message.Length == 0 ? rest : rest.Add(notice);
        });
    }

    internal void Report(TunnelStatus status)
    {
        if (status.State is TunnelState.Connected or TunnelState.NotConfigured)
        {
            _notices = [];
        }

        var previous = _current;
        var stillLinked = status.State is TunnelState.Connecting or TunnelState.Disconnected;
        _current = stillLinked && status.Key is null && previous.Key is not null
            ? status with { Key = previous.Key }
            : status;
    }
}

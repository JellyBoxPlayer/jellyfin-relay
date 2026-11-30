namespace Jellyfin.Plugin.JellyboxRemote.Tunnel;

public sealed record RelayNotice(
    string Code,
    string Level,
    string Message,
    string? Url = null,
    string? LinkLabel = null,
    bool OwnerOnly = false);

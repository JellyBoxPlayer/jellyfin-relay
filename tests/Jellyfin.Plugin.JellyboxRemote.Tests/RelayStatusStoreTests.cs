using Jellyfin.Plugin.JellyboxRemote.Tunnel;

namespace Jellyfin.Plugin.JellyboxRemote.Tests;

public sealed class RelayStatusStoreTests
{
    [Fact]
    public void The_key_survives_a_dropped_tunnel_but_not_a_log_out()
    {
        var store = new RelayStatusStore();
        store.Report(new TunnelStatus(TunnelState.Connected, "serverkey"));

        store.Report(new TunnelStatus(TunnelState.Disconnected, Message: "connection closed"));
        Assert.Equal("serverkey", store.Key);

        store.Report(new TunnelStatus(TunnelState.Connecting));
        Assert.Equal("serverkey", store.Key);

        store.Report(new TunnelStatus(TunnelState.NotConfigured));
        Assert.Null(store.Key);
    }

    [Fact]
    public void A_notice_lasts_until_the_next_connection_or_a_log_out()
    {
        var store = new RelayStatusStore();
        var notice = new RelayNotice("update_available", "warning", "Update the plugin.");
        store.Report(new TunnelStatus(TunnelState.Connected, "serverkey"));
        store.ReportNotice(notice);

        store.Report(new TunnelStatus(TunnelState.Disconnected));
        Assert.Equal(notice, Assert.Single(store.Notices));

        store.Report(new TunnelStatus(TunnelState.Connected, "serverkey"));
        Assert.Empty(store.Notices);

        store.ReportNotice(notice);
        store.Report(new TunnelStatus(TunnelState.NotConfigured));
        Assert.Empty(store.Notices);
    }

    [Fact]
    public void Notices_are_kept_one_per_code_and_an_empty_message_clears_one()
    {
        var store = new RelayStatusStore();
        store.ReportNotice(new RelayNotice("update_available", "warning", "Update the plugin."));
        store.ReportNotice(new RelayNotice("account", "info", "First."));
        store.ReportNotice(new RelayNotice("account", "warning", "Second."));

        Assert.Equal(["Update the plugin.", "Second."], store.Notices.Select(n => n.Message));

        store.ReportNotice(new RelayNotice("account", "info", string.Empty));
        Assert.Equal("update_available", Assert.Single(store.Notices).Code);
    }

    [Fact]
    public void Owner_only_notices_never_reach_listeners_apps()
    {
        var store = new RelayStatusStore();
        store.ReportNotice(new RelayNotice("account", "warning", "Owner business.", OwnerOnly: true));
        Assert.Null(store.AppNotice);

        store.ReportNotice(new RelayNotice("update_available", "warning", "Update the plugin."));
        Assert.Equal("update_available", store.AppNotice?.Code);
    }
}

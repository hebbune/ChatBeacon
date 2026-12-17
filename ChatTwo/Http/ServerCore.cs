using ChatTwo.Http.MessageProtocol;
using ChatTwo.Ui.Handler;
using Dalamud.Plugin.Services;

namespace ChatTwo.Http;

public class ServerCore : IAsyncDisposable
{
    public static readonly HttpClient HttpClient = new();

    public readonly Plugin Plugin;
    public readonly SendHandler SendHandler;
    private readonly HostContext HostContext;

    public ServerCore(Plugin plugin)
    {
        Plugin = plugin;

        SendHandler = new SendHandler(plugin);
        HostContext = new HostContext(this);

        Plugin.Framework.Update += FrameworkUpdate;
    }

    public async ValueTask DisposeAsync()
    {
        Plugin.Framework.Update -= FrameworkUpdate;
        await HostContext.DisposeAsync().ConfigureAwait(false);
        HttpClient.Dispose();
    }

    private void FrameworkUpdate(IFramework _)
    {
        if (!HostContext.IsActive) return;
        var clients = HostContext.EventConnections;
        if (clients.Length == 0) return;
        foreach (var (idx, tab) in Plugin.Config.Tabs.Index())
        {
            if (tab.Unread == tab.LastSendUnread)
                continue;

            tab.LastSendUnread = tab.Unread;
            foreach (var eventServer in clients)
                eventServer.Enqueue(new ChatTabUnreadStateEvent(new ChatTabUnreadState(idx, tab.Unread)));
        }
    }

    #region SSE Helper
    public async Task PrepareNewClient(SSEConnection sse)
    {
        // This takes long, so keep it outside the next frame
        var messages = await HostContext.Processing.GetAllMessages();

        // Using the bulk message event to clear everything on the client side that may still exist
        await Plugin.Framework.RunOnTick(() =>
        {
            sse.Enqueue(new BulkMessagesEvent(messages));

            sse.Enqueue(new SwitchChannelEvent(HostContext.Processing.GetCurrentChannel()));
            sse.Enqueue(new ChannelListEvent(HostContext.Processing.GetValidChannels()));

            sse.Enqueue(new ChatTabSwitchedEvent(HostContext.Processing.GetCurrentTab()));
            sse.Enqueue(new ChatTabListEvent(HostContext.Processing.GetAllTabs()));
        });
    }

    public void SendNewMessage(Message message)
    {
        if (!HostContext.IsActive)
            return;

        try
        {
            Plugin.Framework.RunOnTick(() =>
            {
                var bundledResponse = new NewMessageEvent(HostContext.Processing.ReadMessageContent(message));
                foreach (var eventServer in HostContext.EventConnections)
                    eventServer.Enqueue(bundledResponse);
            });
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Sending message over SSE failed.");
        }
    }

    public void SendBulkMessageList()
    {
        if (!HostContext.IsActive)
            return;

        try
        {
            _ = SendBulkMessageListAsync();
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Sending channel switch over SSE failed.");
        }
    }

    private async Task SendBulkMessageListAsync()
    {
        try
        {
            var processing = HostContext.Processing;
            var clients = HostContext.EventConnections;
            if (clients.Length == 0) return;
            var messages = await WebserverUtil.FrameworkWrapper(processing.ReadMessageList).ConfigureAwait(false);
            var response = new BulkMessagesEvent(new Messages(messages));
            foreach (var client in clients) client.Enqueue(response);
        }
        catch (Exception ex) { Plugin.Log.Error(ex, "Sending bulk messages over SSE failed."); }
    }

    public void SendChannelSwitch(Chunk[] channelName)
    {
        if (!HostContext.IsActive)
            return;

        try
        {
            Plugin.Framework.RunOnTick(() =>
            {
                var bundledResponse = new SwitchChannelEvent(new SwitchChannel(HostContext.Processing.ReadChannelName(channelName)));
                foreach (var eventServer in HostContext.EventConnections)
                    eventServer.Enqueue(bundledResponse);
            });
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Sending channel switch over SSE failed.");
        }
    }

    public void SendChannelList()
    {
        if (!HostContext.IsActive)
            return;

        try
        {
            Plugin.Framework.RunOnTick(() =>
            {
                var bundledResponse = new ChannelListEvent(HostContext.Processing.GetValidChannels());
                foreach (var eventServer in HostContext.EventConnections)
                    eventServer.Enqueue(bundledResponse);
            });
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Sending channel switch over SSE failed.");
        }
    }

    public void SendNewLogin()
    {
        if (!HostContext.IsActive)
            return;

        try
        {
            Plugin.Framework.RunOnTick(async () =>
            {
                foreach (var eventServer in HostContext.EventConnections)
                    await HostContext.Core.PrepareNewClient(eventServer);
            });
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Preparing all clients after login failed.");
        }
    }
    #endregion

    public void InvalidateSessions()
    {
        if (!HostContext.IsActive)
            return;

        Plugin.Config.AuthStore.Clear();
        Plugin.SaveConfig();
    }

    public bool IsActive()
    {
        return HostContext is { IsActive: true, Host.IsListening: true };
    }

    public bool IsStopping()
    {
        return HostContext is { IsActive: false, IsStopping: true };
    }


    public bool Start()
    {
        return HostContext.Start();
    }

    public void Run()
    {
        HostContext.Run();
    }

    public async ValueTask<bool> Stop()
    {
        return await HostContext.Stop();
    }
}
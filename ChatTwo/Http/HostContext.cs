using WatsonWebserver.Core;
using WatsonWebserver.Lite;

namespace ChatTwo.Http;

public class HostContext
{
    public readonly ServerCore Core;

    public volatile bool IsActive;
    public volatile bool IsStopping;
    private readonly object lifecycleGate = new();
    private bool disposed;

    // Initialized at webserver start
    public WebserverLite Host = null!;
    public Processing Processing = null!;
    public RouteController RouteController = null!;

    private readonly HashSet<SSEConnection> eventConnections = [];
    private readonly HashSet<SSEConnection> readyConnections = [];
    private CancellationTokenSource? tokenSource;

    public SSEConnection[] EventConnections
    {
        get { lock (lifecycleGate) return readyConnections.ToArray(); }
    }

    internal SSEConnection? CreateConnection()
    {
        lock (lifecycleGate)
        {
            if (!IsActive || disposed || tokenSource == null || eventConnections.Count >= 16) return null;
            var connection = new SSEConnection(tokenSource.Token);
            eventConnections.Add(connection);
            return connection;
        }
    }

    internal bool ActivateConnection(SSEConnection connection)
    {
        lock (lifecycleGate)
            return IsActive && !disposed && eventConnections.Contains(connection) && readyConnections.Add(connection);
    }

    internal void RemoveConnection(SSEConnection connection)
    {
        lock (lifecycleGate)
        {
            eventConnections.Remove(connection);
            readyConnections.Remove(connection);
        }
    }
    public readonly string StaticDir = Path.Combine(Plugin.Interface.AssemblyLocation.DirectoryName!, "Frontend/");

    public HostContext(ServerCore core)
    {
        Core = core;
    }

    public bool Start()
    {
        lock (lifecycleGate)
        {
        if (disposed || IsActive || IsStopping) return false;
        try
        {
            tokenSource = new CancellationTokenSource();
            Host = new WebserverLite(new WebserverSettings("*", Plugin.Config.WebinterfacePort), DefaultRoute);

            Processing = new Processing(this);
            RouteController = new RouteController(this);

            Host.Routes.PreAuthentication.Content.BaseDirectory = StaticDir;
            Host.Routes.AuthenticateRequest = CheckAuthenticationCookie;
            Host.Events.ExceptionEncountered += ExceptionEncountered;

            // Settings
            #if DEBUG
            Host.Settings.Debug.Requests = true;
            Host.Settings.Debug.Routing = true;
            Host.Settings.Debug.Responses = true;
            Host.Settings.Debug.AccessControl = true;
            #endif
            Host.Events.Logger = logMessage => Plugin.Log.Debug(logMessage);

            IsActive = true;
            return true;
        }
        catch (Exception ex)
        {
            IsActive = false;
            try { Host?.Dispose(); } catch (Exception cleanup) { Plugin.Log.Warning(cleanup, "Webserver start cleanup failed"); }
            tokenSource?.Dispose();
            tokenSource = null;
            Plugin.Log.Error(ex, "Initialization of the webserver failed.");
            return false;
        }
        }
    }

    public void Run()
    {
        try
        {
            WebserverLite host;
            CancellationToken token;
            lock (lifecycleGate)
            {
                if (!IsActive || disposed || tokenSource == null) return;
                host = Host;
                token = tokenSource.Token;
            }
            host.Start(token);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Webserver failed to boot up.");
        }
    }

    private Task<bool>? stopTask;

    public ValueTask<bool> Stop()
    {
        lock (lifecycleGate)
        {
            if (IsStopping && stopTask != null) return new ValueTask<bool>(stopTask);
            if (!IsActive) return ValueTask.FromResult(true);
            IsActive = false;
            IsStopping = true;
            var clients = eventConnections.ToArray();
            eventConnections.Clear();
            readyConnections.Clear();
            var host = Host;
            var controller = RouteController;
            var cancellation = tokenSource;
            tokenSource = null;
            stopTask = Task.Run(() => StopCore(host, controller, cancellation, clients));
            return new ValueTask<bool>(stopTask);
        }
    }

    private async Task<bool> StopCore(WebserverLite host, RouteController controller,
        CancellationTokenSource? cancellation, SSEConnection[] clients)
    {
        bool ok = true;
        void Cleanup(Action action)
        {
            try { action(); }
            catch (Exception ex) { ok = false; Plugin.Log.Error(ex, "Webserver cleanup failed"); }
        }
        try
        {
            foreach (var client in clients) client.RequestStop();
            Cleanup(() => cancellation?.Cancel());
            Cleanup(() => host.Stop());
            await Task.WhenAll(clients.Select(client => client.DisposeAsync().AsTask())).ConfigureAwait(false);
            Cleanup(() => Core.Plugin.SaveConfig());
        }
        catch (Exception ex) { ok = false; Plugin.Log.Error(ex, "Webserver stop failed"); }
        finally
        {
            Cleanup(host.Dispose);
            Cleanup(controller.Dispose);
            Cleanup(() => cancellation?.Dispose());
            lock (lifecycleGate) IsStopping = false;
        }
        return ok;
    }

    public async ValueTask DisposeAsync()
    {
        lock (lifecycleGate) disposed = true;
        await Stop().ConfigureAwait(false);
    }

    #region GeneralHandlers
    private static void ExceptionEncountered(object? _, ExceptionEventArgs args)
    {
        Plugin.Log.Error(args.Exception, "Webserver threw an exception.");
    }

    private async Task<bool> DefaultRoute(HttpContextBase ctx)
    {
        return await ctx.Response.Send("Nothing to see here.");
    }

    private async Task CheckAuthenticationCookie(HttpContextBase ctx)
    {
        if (Plugin.Config.AuthStore.Count == 0)
        {
            await RouteController.Redirect(ctx, "/", ("message", "Invalid session token."));
            return;
        }

        var cookies = WebserverUtil.GetCookieData(ctx.Request.Headers.Get("Cookie") ?? "");
        if (!cookies.TryGetValue("ChatTwo-token", out var token) || !Plugin.Config.AuthStore.Contains(token))
            await RouteController.Redirect(ctx, "/", ("message", "Invalid session token."));

        // Do nothing to let auth pass
    }
    #endregion
}
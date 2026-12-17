using System.Threading.Channels;
using ChatTwo.Http.MessageProtocol;
using WatsonWebserver.Core;

namespace ChatTwo.Http;

public class SSEConnection
{
    private readonly object gate = new();
    private readonly CancellationTokenSource lifetime;
    private readonly CancellationToken token;
    private readonly TaskCompletionSource completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool finished, started;
    private readonly Channel<BaseEvent> outbound = Channel.CreateBounded<BaseEvent>(new BoundedChannelOptions(256)
    {
        SingleReader = true,
        SingleWriter = false,
        FullMode = BoundedChannelFullMode.Wait,
        AllowSynchronousContinuations = false
    });

    public SSEConnection(CancellationToken token)
    {
        lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        this.token = lifetime.Token;
    }

    // Never block the game thread on a slow browser; disconnect rather than
    // silently drop individual messages and leave the browser out of sync.
    public void Enqueue(BaseEvent outgoingEvent)
    {
        if (token.IsCancellationRequested) return;
        if (!outbound.Writer.TryWrite(outgoingEvent)) RequestStop();
    }

    internal void RequestStop()
    {
        lock (gate)
        {
            if (finished) return;
            outbound.Writer.TryComplete();
            lifetime.Cancel();
        }
    }

    private void Finish()
    {
        lock (gate)
        {
            if (finished) return;
            finished = true;
            outbound.Writer.TryComplete();
            lifetime.Dispose();
            completion.TrySetResult();
        }
    }

    public async Task HandleEventLoop(HttpContextBase ctx)
    {
        lock (gate)
        {
            if (finished || started) return;
            started = true;
        }
        try
        {
            ctx.Response.Headers.Add("Content-Type", "text/event-stream");
            ctx.Response.Headers.Add("Cache-Control", "no-cache");
            ctx.Response.Headers.Add("Connection", "keep-alive");
            ctx.Response.ChunkedTransfer = true;
            await foreach (var outgoingEvent in outbound.Reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                token.ThrowIfCancellationRequested();
                if (!await ctx.Response.SendChunk(outgoingEvent.Build(), false, token).ConfigureAwait(false)) return;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { Plugin.Log.Error(ex, "SSE handler failed."); }
        finally
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
                await ctx.Response.SendChunk(new CloseEvent().Build(), true, timeout.Token).ConfigureAwait(false);
            }
            catch (Exception) { /* Client may already have disconnected. */ }
            finally
            {
                ctx.Response.ResponseSent = true;
                Finish();
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        RequestStop();
        lock (gate)
        {
            // Preparation can fail before the event loop starts.
            if (!started) Finish();
        }
        try { await completion.Task.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false); }
        catch (TimeoutException) { Plugin.Log.Warning("SSE connection did not finish within the shutdown timeout."); }
    }
}

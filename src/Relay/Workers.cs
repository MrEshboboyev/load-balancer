using System.Collections.Concurrent;
using System.Diagnostics;

namespace Relay;

// Each worker owns a separate Kestrel listener. They share only the process and journal.
public sealed class Workers(Pool pool, Journal log, Journeys journeys) : IHostedService
{
    readonly ConcurrentDictionary<Node, WebApplication> hosts = new();
    readonly SemaphoreSlim changes = new(1);

    public bool IsRunning(Node node) => hosts.ContainsKey(node);

    public async Task SetRunning(Node node, bool running, CancellationToken token)
    {
        await changes.WaitAsync(token);
        try
        {
            if (running == IsRunning(node)) return;
            if (running)
            {
                var builder = WebApplication.CreateSlimBuilder();
                builder.Logging.ClearProviders();
                builder.WebHost.UseUrls(node.Url);
                var host = builder.Build();
                host.MapGet("/health", () => Results.Ok(new { node.Id }));
                host.MapGet("/work", (Func<HttpContext, Task<IResult>>)(ctx => Handle(ctx, node, 0)));
                host.MapGet("/fail", (HttpContext ctx, int? percent) => Handle(ctx, node, percent ?? 100));
                await host.StartAsync(token);
                hosts[node] = host;
            }
            else if (hosts.TryRemove(node, out var host))
            {
                await host.StopAsync(CancellationToken.None);
                await host.DisposeAsync();
            }
            log.Write(new(running ? "WorkerStarted" : "WorkerStopped", "worker", Node: node.Id));
        }
        finally { changes.Release(); }
    }

    async Task<IResult> Handle(HttpContext ctx, Node node, int percent)
    {
        var id = RequestIds.Get(ctx);
        var delay = int.TryParse(ctx.Request.Query["delayMs"], out var ms) ? Math.Clamp(ms, 0, 10000) : 0;
        var started = Stopwatch.GetTimestamp();
        var journey = journeys.Take(ctx);
        var attempt = int.TryParse(ctx.Request.Headers["X-Relay-Attempt"], out var value) ? value : 1;
        try
        {
            await Task.Delay(delay, ctx.RequestAborted);
            var status = Random.Shared.Next(100) < percent ? 503 : 200;
            if (journey == null)
                log.Write(new("WorkerResponded", "worker", id, node.Id, Status: status, LatencyMs: Metrics.Elapsed(started)));
            else
                journey.WorkerResult("worker", node, attempt, status, Metrics.Elapsed(started), ctx.Request.Path);
            var headers = ctx.Request.Headers.Where(h => Journeys.AllowedHeader(h.Key))
                .ToDictionary(h => h.Key, h => h.Value.ToString());
            return Results.Json(new { requestId = id, node = node.Id, delayMs = delay, status, headers }, statusCode: status);
        }
        catch (OperationCanceledException)
        {
            if (journey == null)
                log.Write(new("WorkerCanceled", "worker", id, node.Id, Status: 499, LatencyMs: Metrics.Elapsed(started)));
            throw;
        }
    }

    public async Task StartAsync(CancellationToken token)
    {
        foreach (var node in pool.Nodes) await SetRunning(node, true, token);
    }

    public async Task StopAsync(CancellationToken token)
    {
        foreach (var node in pool.Nodes) await SetRunning(node, false, token);
    }
}

public sealed class MonitorService(Pool pool, Journal log, HttpClient client, Settings settings) : BackgroundService
{
    readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task InitialReadiness => ready.Task;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(settings.ProbeMs));
        do
        {
            await Task.WhenAll(pool.Nodes.Select(n => Check(n, stoppingToken)));
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    async Task Check(Node node, CancellationToken stopping)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        timeout.CancelAfter(750);
        var started = Stopwatch.GetTimestamp();
        int status;
        try
        {
            using var result = await client.GetAsync(node.Url + "/health", timeout.Token);
            status = (int)result.StatusCode;
        }
        catch (HttpRequestException) { status = 502; }
        catch (OperationCanceledException) when (!stopping.IsCancellationRequested) { status = 504; }
        var transition = pool.Probe(node, status == 200);
        log.Write(new("Probe", "monitor", Node: node.Id, Status: status, LatencyMs: Metrics.Elapsed(started)));
        if (transition == null) return;
        log.Write(new(transition, "monitor", Node: node.Id, Status: status));
        if (transition == "Healthy") ready.TrySetResult();
    }
}

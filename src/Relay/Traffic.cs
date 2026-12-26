using System.Diagnostics;

namespace Relay;

public record TrafficConfig(Algorithm Algorithm = Algorithm.RoundRobin, int Rps = 4, int DelayMs = 250,
    int ErrorPercent = 0, bool Running = false);

public sealed class Traffic(HttpClient client, Settings settings, Journal log, MonitorService monitor) : BackgroundService
{
    readonly object gate = new();
    volatile TrafficConfig config = new();
    readonly SemaphoreSlim capacity = new(256);
    readonly SemaphoreSlim start = new(0, 1);
    public TrafficConfig Config => config;

    public TrafficConfig Update(Func<TrafficConfig, TrafficConfig> change)
    {
        lock (gate)
        {
            var wasRunning = config.Running;
            config = change(config);
            if (!wasRunning && config.Running && start.CurrentCount == 0) start.Release();
            log.Write(new("Traffic", "control", Algorithm: config.Algorithm.ToString(),
                Detail: $"{(config.Running ? "Running" : "Stopped")}, {config.Rps} rps, {config.DelayMs} ms, {config.ErrorPercent}% injection"));
            return config;
        }
    }

    public Task Burst(int count, CancellationToken token, int? delayMs, bool? failOnce, string? batchId)
    {
        var options = Config;
        if (delayMs.HasValue) options = options with { DelayMs = delayMs.Value };
        var prefix = batchId ?? Guid.NewGuid().ToString("N")[..8];
        return Task.WhenAll(Enumerable.Range(1, count).Select(i =>
            Send(options, token, $"{prefix}-{i}", failOnce)));
    }

    protected override async Task ExecuteAsync(CancellationToken token)
    {
        var pending = new List<Task>();
        try
        {
            while (!token.IsCancellationRequested)
            {
                // Do not even start a pacing loop until a load test is explicitly requested.
                await start.WaitAsync(token);
                await monitor.InitialReadiness.WaitAsync(token);
                var next = Stopwatch.GetTimestamp();
                while (Config is { Running: true } current && !token.IsCancellationRequested)
                {
                    pending.RemoveAll(t => t.IsCompletedSuccessfully);
                    if (pending.Count < 128) pending.Add(Send(current, token));
                    next += Stopwatch.Frequency / current.Rps;
                    var now = Stopwatch.GetTimestamp();
                    if (now > next) next = now;
                    await Task.Delay(Stopwatch.GetElapsedTime(now, next), token);
                }
            }
        }
        finally { await Task.WhenAll(pending); }
    }

    async Task Send(TrafficConfig current, CancellationToken token, string? id = null, bool? failOnce = null)
    {
        await capacity.WaitAsync(token);
        try
        {
            var inject = (failOnce ?? (Random.Shared.Next(100) < current.ErrorPercent)) ? 1 : 0;
            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"{settings.Url}/work?delayMs={current.DelayMs}&inject={inject}");
            if (id != null) request.Headers.Add("X-Request-Id", id);
            using var response = await client.SendAsync(request, token);
        }
        catch (HttpRequestException e) { log.Write(new("ClientError", "client", Detail: e.Message)); }
        finally { capacity.Release(); }
    }
}

public record Sample(long Total, int Rps, double Latency, double Errors);

public sealed class Metrics
{
    readonly Queue<Sample> samples = new();
    long total, completed, failed, last;
    double latency;
    public static double Elapsed(long start) => Math.Round(Stopwatch.GetElapsedTime(start).TotalMilliseconds, 2);
    public void Begin() { lock (samples) total++; }
    public void End(int status, double elapsed)
    {
        lock (samples)
        {
            completed++;
            if (status >= 400) failed++;
            latency += elapsed;
        }
    }
    public void Sample()
    {
        lock (samples)
        {
            samples.Enqueue(new(total, (int)(total - last), Math.Round(latency / Math.Max(completed, 1), 1),
                Math.Round(100d * failed / Math.Max(completed, 1), 2)));
            last = total;
            if (samples.Count > 45) samples.Dequeue();
        }
    }
    public Sample[] History() { lock (samples) return samples.ToArray(); }
}

public sealed class Sampler(Metrics metrics) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(token)) metrics.Sample();
    }
}

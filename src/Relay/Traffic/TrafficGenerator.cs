// EN: Run opt-in bursts and paced HTTP load through the same public gateway as external users.
// UZ: Faqat buyruq bilan parallel yoki belgilangan tezlikdagi so'rovlarni umumiy proksi orqali yuboramiz.
using Relay.Domain;
using Relay.Health;
using Relay.Hosting;
using Relay.Observability;
using System.Diagnostics;

namespace Relay.Traffic;

public sealed class TrafficGenerator(HttpClient client, Settings settings, Journal log,
    HealthCheckBackgroundService monitor, TrafficControl control) : BackgroundService
{
    // EN: Share a concurrency ceiling between generated traffic and bursts.
    // UZ: Oddiy trafik va parallel guruhlar uchun birgalikda bandlikni cheklaymiz.
    private readonly SemaphoreSlim capacity = new(256);

    // EN: Give each concurrent request a distinct ID under one batch prefix.
    // UZ: Har parallel so'rovga guruh prefiksi bilan noyob ID beramiz.
    public Task Burst(int count, CancellationToken token, int? delayMs, bool? failOnce, string? batchId)
    {
        var options = control.Config;
        if (delayMs.HasValue) options = options with { DelayMs = delayMs.Value };
        var prefix = batchId ?? Guid.NewGuid().ToString("N")[..8];
        return Task.WhenAll(Enumerable.Range(1, count).Select(i =>
            Send(options, token, $"{prefix}-{i}", failOnce)));
    }

    // EN: Keep a bounded set of pending calls and await them on shutdown.
    // UZ: Tugamagan so'rovlarni cheklaymiz va yopilishda tugashini kutamiz.
    protected override async Task ExecuteAsync(CancellationToken token)
    {
        var pending = new List<Task>();
        try
        {
            while (!token.IsCancellationRequested)
            {
                // EN: Wait for both explicit start and a healthy worker before scheduling anything.
                // UZ: Rejalashdan avval start buyrug'i va sog'lom ishchini kutamiz.
                await control.WaitForStartAsync(token);
                await monitor.InitialReadiness.WaitAsync(token);
                var next = Stopwatch.GetTimestamp();
                while (control.Config is { Running: true } current && !token.IsCancellationRequested)
                {
                    // EN: Limit the continuous generator to 128 tasks so bursts can still use the shared slots.
                    // UZ: Parallel guruhga ham joy qolishi uchun uzluksiz generatorni 128 ta vazifa bilan cheklaymiz.
                    pending.RemoveAll(t => t.IsCompletedSuccessfully);
                    if (pending.Count < 128) pending.Add(Send(current, token));
                    // EN: Use monotonic time and skip missed deadlines to avoid a catch-up burst.
                    // UZ: Bir yo'la ortiqcha so'rov yubormaslik uchun monoton soat bilan o'tgan muddatlarni o'tkazamiz.
                    next += Stopwatch.Frequency / current.Rps;
                    var now = Stopwatch.GetTimestamp();
                    if (now > next) next = now;
                    await Task.Delay(Stopwatch.GetElapsedTime(now, next), token);
                }
            }
        }
        finally { await Task.WhenAll(pending); }
    }

    // EN: Use the real proxy connection. An explicit failure option wins over random injection.
    // UZ: Haqiqiy proksi ulanishidan foydalanamiz. Aniq xato parametri tasodifiy sozlamadan ustun.
    private async Task Send(TrafficConfig current, CancellationToken token, string? id = null, bool? failOnce = null)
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
        // EN: Record transport failures and return capacity even if a send fails.
        // UZ: Tarmoq xatosini yozamiz va yuborish amalga oshmasa ham joyni bo'shatamiz.
        catch (HttpRequestException e) { log.Write(new("ClientError", "client", Detail: e.Message)); }
        finally { capacity.Release(); }
    }
}

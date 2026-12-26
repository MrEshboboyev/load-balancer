// EN: Schedule probes without generating journey traffic.
// UZ: Safar trafigini yaratmay faol tekshiruvlarni o'tkazamiz.
using Relay.Balancing;
using Relay.Domain;
using Relay.Hosting;
using Relay.Observability;

namespace Relay.Health;

public sealed class HealthCheckBackgroundService(
    Pool pool, 
    Journal log, 
    HealthProbeClient probes, 
    Settings settings
) : BackgroundService
{
    // EN: Wake a waiting generator asynchronously after the first healthy verdict.
    // UZ: Ilk sog'lom tugun aniqlangach kutayotgan generatorni asinxron uyg'otamiz.
    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task InitialReadiness => ready.Task;

    // EN: Probe immediately and then on each tick. Check nodes concurrently without overlapping rounds.
    // UZ: Darhol va har davrda tekshiramiz. Tugunlar parallel tekshiriladi, davrlar ustma-ust tushmaydi.
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(settings.ProbeMs));
        do
        {
            await Task.WhenAll(pool.Nodes.Select(n => Check(n, stoppingToken)));
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    // EN: Apply the probe under the pool lock before publishing observations.
    // UZ: Kuzatuvni e'lon qilishdan oldin natijani Pool qulfi ostida qo'llaymiz.
    private async Task Check(Node node, CancellationToken stopping)
    {
        var (status, latency) = await probes.ProbeAsync(node, stopping);
        var transition = pool.Probe(node, status == 200);

        // EN: Persist every measurement. Only a new verdict produces a state event.
        // UZ: Har o'lchovni yozamiz. Faqat yangi xulosa alohida holat hodisasini yaratadi.
        log.Write(new("Probe", "monitor", Node: node.Id, Status: status, LatencyMs: latency));
        if (transition == null) return;
        log.Write(new(transition, "monitor", Node: node.Id, Status: status));
        if (transition == "Healthy") ready.TrySetResult();
    }
}

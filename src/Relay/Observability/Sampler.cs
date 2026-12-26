// EN: Sample gateway counters independently of probes or request generation.
// UZ: Gateway hisoblagichlarini tekshiruv va trafik yaratishdan mustaqil o'qiymiz.
namespace Relay.Observability;

public sealed class Sampler(Metrics metrics) : BackgroundService
{
    // EN: A cancellable one-second timer updates the graph without sending any requests.
    // UZ: Bekor qilinadigan bir soniyalik taymer so'rov yubormasdan grafikni yangilaydi.
    protected override async Task ExecuteAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(token)) metrics.Sample();
    }
}

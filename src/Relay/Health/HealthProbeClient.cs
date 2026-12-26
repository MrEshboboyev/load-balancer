// EN: Measure health independently of work deadlines and journey counts.
// UZ: Tekshiruvni ish muddati va safar hisoblagichlaridan alohida o'lchaymiz.
using Relay.Domain;
using Relay.Observability;
using System.Diagnostics;

namespace Relay.Health;

public sealed class HealthProbeClient(HttpClient client)
{
    // EN: Link shutdown to a short probe deadline. Shutdown must not mark workers unhealthy.
    // UZ: To'xtash signalini qisqa muddatga bog'laymiz. Dastur yopilishi nosozlik hisoblanmaydi.
    public async Task<(int Status, double LatencyMs)> ProbeAsync(Node node, CancellationToken stopping)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        timeout.CancelAfter(750);
        var started = Stopwatch.GetTimestamp();
        int status;
        try
        {
            // EN: Probe the listener directly so balancing cannot mask failure.
            // UZ: Algoritm nosozlikni yashirmasligi uchun bevosita portni tekshiramiz.
            using var result = await client.GetAsync(node.Url + "/health", timeout.Token);
            status = (int)result.StatusCode;
        }
        // EN: Use the proxy's transport and timeout codes.
        // UZ: Ulanish xatosi va muddat tugashi uchun proksidagi kodlarni ishlatamiz.
        catch (HttpRequestException) { status = 502; }
        catch (OperationCanceledException) when (!stopping.IsCancellationRequested) { status = 504; }
        return (status, Metrics.Elapsed(started));
    }
}

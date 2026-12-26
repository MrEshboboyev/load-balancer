// EN: Build the same state object for the HTTP dashboard and WebSocket frames.
// UZ: HTTP panel va WebSocket kadrlari uchun bir xil holat obyektini tuzamiz.
using Relay.Balancing;
using Relay.Hosting;
using Relay.Traffic;
using Relay.Workers;

namespace Relay.Observability;

public sealed class DashboardState(Pool pool, WorkerHostManager workers, TrafficControl traffic,
    Metrics metrics, Journal log, Settings settings)
{
    // EN: Copy each service's state independently so no lock spans multiple services.
    // UZ: Bir qulf bir necha xizmatni ushlab turmasligi uchun har biridan alohida nusxa olamiz.
    public object Snapshot() => new
    {
        nodes = pool.Snapshot(workers.IsRunning),
        config = traffic.Config,
        samples = metrics.History(),
        session = log.Session(),
        settings.ProbeMs,
        settings.UnhealthyAfter,
        settings.HealthyAfter
    };
}

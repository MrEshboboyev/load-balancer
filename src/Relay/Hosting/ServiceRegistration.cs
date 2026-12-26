// EN: Wire shared services and their lifetimes in one place.
// UZ: Umumiy xizmatlar va ularning ishlash muddatini bir joyda bog'laymiz.
using Relay.Balancing;
using Relay.Domain;
using Relay.Health;
using Relay.Observability;
using Relay.Proxy;
using Relay.Traffic;
using Relay.Workers;

namespace Relay.Hosting;

internal static class ServiceRegistration
{
    // EN: Use one pool and journal so every route sees the same reservations and event order.
    // UZ: Barcha yo'llar bir xil bandlik va hodisa tartibini ko'rishi uchun bitta Pool va Journal ishlatamiz.
    public static void AddRelay(this IServiceCollection services, Settings settings)
    {
        services.AddSingleton(settings);
        services.AddSingleton(new Pool(Enumerable.Range(0, 3)
            .Select(i => new Node($"worker-{i + 1}", settings.FirstWorker + i, 3 - i)).ToArray(),
            settings.UnhealthyAfter, settings.HealthyAfter));
        services.AddSingleton(_ => new Journal(Path.Combine(settings.Root, "logs"), settings.ConsoleLog, settings.VerboseProbes));

        // EN: Reuse TCP connections without sharing cookies, following redirects or using system proxies.
        // UZ: Cookie almashmasdan, yo'naltirishga ergashmasdan va tizim proksisiz TCP ulanishlarini qayta ishlatamiz.
        services.AddSingleton(_ => new HttpClient(new SocketsHttpHandler
        {
            UseProxy = false,
            UseCookies = false,
            AllowAutoRedirect = false
        })
        { Timeout = Timeout.InfiniteTimeSpan });
        services.AddSingleton<CorrelatedHttpClient>();
        services.AddSingleton<ProxyForwarder>();
        services.AddSingleton<ReverseProxyService>();
        services.AddSingleton<JourneyDispatcher>();

        // EN: Start listeners before probes. Register each hosted instance once for controls and background work.
        // UZ: Tekshiruvdan oldin portlarni ochamiz. Fon va boshqaruv uchun ayni obyektni beramiz.
        services.AddSingleton<WorkerEndpoints>();
        services.AddSingleton<WorkerHostManager>();
        services.AddHostedService(sp => sp.GetRequiredService<WorkerHostManager>());
        services.AddSingleton<HealthProbeClient>();
        services.AddSingleton<HealthCheckBackgroundService>();
        services.AddHostedService(sp => sp.GetRequiredService<HealthCheckBackgroundService>());

        // EN: Statistics start immediately. The traffic loop waits for a user command.
        // UZ: Statistika darhol boshlanadi. Trafik sikli foydalanuvchi buyrug'ini kutadi.
        services.AddSingleton<Metrics>();
        services.AddHostedService<Sampler>();
        services.AddSingleton<TrafficControl>();
        services.AddSingleton<TrafficGenerator>();
        services.AddHostedService(sp => sp.GetRequiredService<TrafficGenerator>());
        services.AddSingleton<DashboardState>();
        services.AddSingleton<TelemetryBroadcaster>();
    }
}

// EN: Manage three independent Kestrel listeners in one process.
// UZ: Bitta jarayonda uchta mustaqil Kestrel portini boshqaramiz.
using Relay.Balancing;
using Relay.Domain;
using Relay.Observability;
using System.Collections.Concurrent;

namespace Relay.Workers;

public sealed class WorkerHostManager(Pool pool, Journal log, WorkerEndpoints endpoints) : IHostedService
{
    // EN: Dashboard reads can overlap port changes. Index active hosts by node.
    // UZ: Panel va port o'zgarishlari bir vaqtda bo'lishi mumkin. Faol serverlarni tugun bo'yicha saqlaymiz.
    readonly ConcurrentDictionary<Node, WebApplication> hosts = new();
    // EN: Serialize asynchronous starts and stops to prevent double binds.
    // UZ: Bir port ikki marta ochilmasligi uchun ishga tushirish va to'xtatishni navbatlaymiz.
    readonly SemaphoreSlim changes = new(1);

    // EN: Report listener availability separately from health.
    // UZ: Port ochiqligini tekshiruv xulosasidan alohida ko'rsatamiz.
    public bool IsRunning(Node node) => hosts.ContainsKey(node);

    // EN: Check state under the semaphore so repeated commands are safe.
    // UZ: Takroriy buyruq zarar qilmasligi uchun holatni semafor ichida tekshiramiz.
    public async Task SetRunning(Node node, bool running, CancellationToken token)
    {
        await changes.WaitAsync(token);
        try
        {
            if (running == IsRunning(node)) return;
            if (running)
            {
                // EN: Bind each host to its own URL. Use the shared journal for logging.
                // UZ: Har serverni o'z manziliga bog'laymiz. Yozuvlar umumiy jurnalga tushadi.
                var builder = WebApplication.CreateSlimBuilder();
                builder.Logging.ClearProviders();
                builder.WebHost.UseUrls(node.Url);
                var host = builder.Build();
                endpoints.Map(host, node);
                await host.StartAsync(token);
                hosts[node] = host;
            }
            else if (hosts.TryRemove(node, out var host))
            {
                // EN: Finish releasing the port even if the control client disconnects.
                // UZ: Boshqaruv mijozi uzilsa ham portni bo'shatamiz.
                await host.StopAsync(CancellationToken.None);
                await host.DisposeAsync();
            }
            // EN: Log a state change only after the listener has actually changed.
            // UZ: Port holati o'zgargandan keyingina hodisani yozamiz.
            log.Write(new(running ? "WorkerStarted" : "WorkerStopped", "worker", Node: node.Id));
        }
        // EN: Release the semaphore even on bind failure.
        // UZ: Port ochilmasa ham semaforni bo'shatamiz.
        finally { changes.Release(); }
    }

    // EN: Open worker ports before monitoring begins.
    // UZ: Tekshiruvdan avval ishchi portlarini ochamiz.
    public async Task StartAsync(CancellationToken token)
    {
        foreach (var node in pool.Nodes) await SetRunning(node, true, token);
    }

    // EN: Stop remaining workers when the gateway shuts down.
    // UZ: Gateway yopilganda qolgan ishchilarni to'xtatamiz.
    public async Task StopAsync(CancellationToken token)
    {
        foreach (var node in pool.Nodes) await SetRunning(node, false, token);
    }
}

// EN: Share the active routing policy with the proxy and signal explicit load test starts.
// UZ: Joriy yo'naltirish qoidasini proksiga beramiz va yuklama sinovini buyruq bilan boshlaymiz.
using Relay.Domain;
using Relay.Observability;

namespace Relay.Traffic;

public sealed class TrafficControl(Journal log)
{
    // EN: Serialize edits so concurrent control requests cannot overwrite each other's changes.
    // UZ: Bir vaqtdagi buyruqlar bir-birining o'zgarishlarini yo'qotmasligi uchun qulf ishlatamiz.
    private readonly object gate = new();

    // EN: Publish the complete immutable configuration in one reference write.
    // UZ: O'zgarmas sozlamalarni bitta havola orqali yaxlit holda yangilaymiz.
    private volatile TrafficConfig config = new();
    public TrafficConfig Config => config;

    // EN: Zero initial permits keep startup idle. A single permit wakes the generator.
    // UZ: Avval ruxsatlar soni nol. Bitta ruxsat generatorni uyg'otadi.
    private readonly SemaphoreSlim start = new(0, 1);

    // EN: Wait without polling and allow the host to cancel during shutdown.
    // UZ: Qayta so'rab turmasdan kutamiz. Dastur yopilsa kutishni bekor qilamiz.
    public Task WaitForStartAsync(CancellationToken token) => start.WaitAsync(token);

    // EN: Wake the generator only on a transition from stopped to running.
    // UZ: Generatorni faqat to'xtagan holatdan ishga o'tganda uyg'otamiz.
    public TrafficConfig Update(Func<TrafficConfig, TrafficConfig> change)
    {
        lock (gate)
        {
            var wasRunning = config.Running;
            config = change(config);
            if (!wasRunning && config.Running && start.CurrentCount == 0)
                start.Release();

            // EN: Record the effective settings in the same order the commands were applied.
            // UZ: Amaldagi sozlamalarni buyruqlar bajarilgan tartibda jurnalga yozamiz.
            log.Write(new("Traffic", "control", Algorithm: config.Algorithm.ToString(),
                Detail: $"{(config.Running ? "Running" : "Stopped")}, {config.Rps} rps, {config.DelayMs} ms, {config.ErrorPercent}% injection"));
            return config;
        }
    }
}

// EN: One journey coordinates the client, proxy and worker observations of a single request.
// UZ: Bitta safar mijoz, proksi va ishchi kuzatgan bir so'rov hodisalarini birlashtiradi.
using Relay.Domain;
using System.Diagnostics;

namespace Relay.Observability;

public sealed class Journey(Journal log, string requestId)
{
    // EN: Use a monotonic clock to measure elapsed time even if wall time changes.
    // UZ: Tizim vaqti o'zgarsa ham davomiylikni monoton soat bilan o'lchaymiz.
    readonly long started = Stopwatch.GetTimestamp();
    // EN: Serialize hop numbering and attempt deduplication across the proxy and worker.
    // UZ: Proksi va ishchi uchun bosqichlarni raqamlash hamda takrorlarni ajratishni qulf bilan tartiblaymiz.
    readonly object gate = new();
    int hopIndex;
    int recordedAttempt;
    // EN: The first persisted event fixes the session even if the UI resets mid-flight.
    // UZ: Panel safar o'rtasida tozalansa ham seansni birinchi yozuv belgilaydi.
    string? session;
    // EN: The internal journey key is unique even when callers reuse a request ID.
    // UZ: Mijoz so'rov ID sini qayta ishlatsa ham ichki safar kaliti takrorlanmaydi.
    public string Id { get; } = Guid.NewGuid().ToString("N");
    public string RequestId => requestId;

    // EN: Assign the next hop and persist elapsed time separately from attempt latency.
    // UZ: Navbatdagi bosqich raqamini beramiz, umumiy vaqtni urinish kechikishidan alohida yozamiz.
    public Entry Hop(string kind, string source, string node, int status = 0, string? detail = null,
        Algorithm? algorithm = null, int? attempt = null, Dictionary<string, int>? connections = null,
        double? latency = null)
    {
        lock (gate)
        {
            var elapsed = Metrics.Elapsed(started);
            // EN: Journal assigns a global sequence while the local hop number remains protected.
            // UZ: Mahalliy bosqich raqami himoyalangan holda Journal umumiy tartib raqamini beradi.
            var entry = log.Write(new Entry(kind, source, requestId, node, algorithm?.ToString(),
                status, latency ?? elapsed, detail, connections, attempt)
            {
                JourneyId = Id,
                SessionId = session,
                HopIndex = ++hopIndex,
                ElapsedMs = elapsed
            });
            session = entry.SessionId;
            return entry;
        }
    }

    // EN: The worker and proxy may both observe completion. Record only the first result per attempt.
    // UZ: Ishchi ham, proksi ham natijani ko'rishi mumkin. Har urinishning faqat birinchi natijasini yozamiz.
    public void WorkerResult(string source, Node node, int attempt, int status, double latency, string detail)
    {
        lock (gate)
        {
            if (recordedAttempt >= attempt) return;
            recordedAttempt = attempt;
            // EN: Treat every HTTP error as a failed hop. Retry eligibility is a separate decision.
            // UZ: Har HTTP xatosini muvaffaqiyatsiz bosqich sifatida yozamiz. Qayta urinish alohida hal qilinadi.
            Hop(status >= 400 ? "WorkerFailed" : "WorkerResponded", source, node.Id, status,
                detail, attempt: attempt, latency: latency);
        }
    }
}

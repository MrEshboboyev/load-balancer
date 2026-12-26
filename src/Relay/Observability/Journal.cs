// EN: Order all events, persist them and publish consistent snapshots to API and WebSocket readers.
// UZ: Hodisalarni tartiblab saqlaymiz va API hamda WebSocket uchun yaxlit nusxa beramiz.
using Relay.Domain;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Relay.Observability;

public sealed class Journal : IDisposable
{
    // EN: Files and telemetry share camel case, string enums and omitted null fields.
    // UZ: Fayl va oqimda camelCase, matnli enum va null maydonlarni tashlab ketish qoidasini ishlatamiz.
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    // EN: Lock the recent queue for sequence assignment, persistence and session updates together.
    // UZ: Tartib raqami, yozish va seans yangilanishini bitta navbat qulfi bilan himoyalaymiz.
    private readonly Queue<Entry> recent = new();
    private long sequence;
    private SessionState session = new(0);

    // EN: The writer and reader share a directory, but file scans run outside the write lock.
    // UZ: Yozuvchi va o'quvchi bir katalogdan foydalanadi. Fayl qidiruvi yozish qulfidan tashqarida ishlaydi.
    private readonly JourneyEventLogger logger;
    private readonly LogFileReader files;

    // EN: Use the configured log directory for both live runs and replay.
    // UZ: Jonli ish va takroriy ko'rish uchun bir xil jurnal katalogini ochamiz.
    public Journal(string directory, bool console = true, bool verboseProbes = false)
    {
        logger = new(directory, console, verboseProbes);
        files = new(directory);
    }

    // EN: Read counters without exposing mutable session state.
    // UZ: O'zgaruvchan seansni bermasdan hisoblagichlarni o'qiymiz.
    public object Session()
    {
        lock (recent) return session.Snapshot();
    }

    // EN: Move the baseline without erasing logs or restarting the global sequence.
    // UZ: Jurnalni o'chirmay va sanoqni uzmay seans boshini siljitamiz.
    public object Reset()
    {
        lock (recent)
        {
            session = new(sequence);
            return session.Snapshot();
        }
    }

    // EN: Only journey hops belong to the initial dashboard list.
    // UZ: Panelning dastlabki ro'yxatiga faqat safar bosqichlari kiradi.
    public Entry[] SessionTail(int limit)
    {
        lock (recent) return session.Tail(limit);
    }

    // EN: Commit one ordered event before any subscriber can observe it.
    // UZ: Hodisani obunachiga ko'rsatishdan avval tartib bilan yozamiz.
    public Entry Write(Entry entry)
    {
        lock (recent)
        {
            entry = entry with { Seq = ++sequence, Time = DateTimeOffset.UtcNow };
            if (entry.Kind == "ClientSent")
                entry = entry with { SessionId = session.Id };

            // EN: Serialize once so the inspector receives the very same text as the file.
            // UZ: Fayl va inspektordagi matn aynan bir xil bo'lishi uchun bir marta JSON ga aylantiramiz.
            var line = JsonSerializer.Serialize(entry, Json);
            logger.Write(entry, line);
            if (entry.HopIndex != null)
            {
                entry = entry with { RawLine = line };
                session.Append(entry);
            }

            // EN: Keep a bounded window of all sources for slow WebSocket clients.
            // UZ: Sekin WebSocket mijozlari uchun barcha manbalardan cheklangan tarix saqlaymiz.
            recent.Enqueue(entry);
            if (recent.Count > 8192) recent.Dequeue();
            return entry;
        }
    }

    // EN: Serve a complete live tail from memory. Request lookups must span restarts.
    // UZ: Yetarli bo'lsa oxirgi yozuvlarni xotiradan olamiz. So'rovni qidirishda avvalgi ishga tushirishlarni ham tekshiramiz.
    public Entry[] Read(string? requestId, string? kind, int limit, string? journeyId = null)
    {
        limit = Math.Clamp(limit, 1, 2000);

        // EN: Use the same predicate in memory and on disk for all supplied filters.
        // UZ: Berilgan barcha filtrlar uchun xotirada va faylda bir xil shartni ishlatamiz.
        bool Match(Entry e) => (requestId == null || e.RequestId == requestId)
            && (journeyId == null || e.JourneyId == journeyId)
            && (kind == null || e.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase));

        if (requestId == null)
        {
            lock (recent)
            {
                var tail = recent.Where(Match).TakeLast(limit).ToArray();
                if (tail.Length == limit) return tail;
            }
        }
        return files.Read(requestId, limit, Match);
    }

    // EN: A new socket begins at the current event. Historical rows come from the log API.
    // UZ: Yangi ulanish joriy hodisadan boshlanadi. Eski satrlar jurnal API sidan olinadi.
    internal long Cursor
    {
        get { lock (recent) return sequence; }
    }

    // EN: Advance only this subscriber's cursor. Signal a gap if older events have expired.
    // UZ: Faqat shu obunachi ko'rsatkichini suramiz. Eski hodisalar chiqib ketgan bo'lsa uzilishni bildiramiz.
    internal (Entry[] Events, bool Gap) ReadSince(ref long cursor)
    {
        lock (recent)
        {
            var gap = recent.Count > 0 && recent.Peek().Seq > cursor + 1;
            var events = recent.TakeLast((int)Math.Min(sequence - cursor, recent.Count)).ToArray();
            cursor = sequence;
            return (events, gap);
        }
    }

    // EN: The host disposes the file sink after background services stop.
    // UZ: Fon xizmatlari to'xtagach, host jurnal faylini yopadi.
    public void Dispose() => logger.Dispose();
}

// EN: The dashboard tracks journeys started since reset. Journal serializes all access.
// UZ: Panel oxirgi tozalashdan beri boshlangan safarlarni ko'rsatadi. Kirishni Journal tartiblaydi.
using Relay.Domain;

namespace Relay.Observability;

internal sealed class SessionState(long sessionStartSeq)
{
    // EN: A fresh ID prevents late completions from changing the new session's counters.
    // UZ: Yangi identifikator kech tugagan eski so'rovlar hisoblagichlarga ta'sir qilishini oldini oladi.
    public string Id { get; } = Guid.NewGuid().ToString("N");

    // EN: Keep only the latest hops in memory. Counters cover the entire session.
    // UZ: Xotirada oxirgi bosqichlar qoladi, hisoblagichlar butun seansni qamraydi.
    private readonly Queue<Entry> hops = new();
    private long totalJourneys;
    private long activeJourneys;
    private long retries;

    // EN: Copy the baseline and counters into the public dashboard contract.
    // UZ: Boshlang'ich tartib raqami va hisoblagichlarni panel uchun nusxalaymiz.
    public object Snapshot() => new { sessionId = Id, sessionStartSeq, totalJourneys, activeJourneys, retries };

    // EN: Return a bounded copy so readers do not enumerate a changing queue.
    // UZ: O'qish vaqtida navbat o'zgarmasligi uchun cheklangan nusxa qaytaramiz.
    public Entry[] Tail(int limit) => [.. hops.TakeLast(Math.Clamp(limit, 1, 2000))];

    // EN: Count a logical request once, regardless of how many attempts it makes.
    // UZ: Urinishlar sonidan qat'i nazar bitta so'rovni bir marta sanaymiz.
    public void Append(Entry entry)
    {
        if (entry.SessionId != Id) return;
        hops.Enqueue(entry);
        if (hops.Count > 2000) hops.Dequeue();

        switch (entry.Kind)
        {
            case "ClientSent":
                activeJourneys++;
                totalJourneys++;
                break;
            case "RetryExcluded":
                retries++;
                break;
            case "ClientReceived":
            case "ClientDisconnected":
                activeJourneys--;
                break;
        }
    }
}

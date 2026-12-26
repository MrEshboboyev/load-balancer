// EN: Shared event contract for the rolling files, log API and WebSocket stream.
// UZ: Fayl, jurnal API si va WebSocket oqimi bir xil hodisa shaklidan foydalanadi.
namespace Relay.Domain;

public record Entry(
    // EN: Kind and source identify the action and its observer, even without an HTTP request.
    // UZ: Kind amalni, Source esa uni qayd etgan qismni bildiradi, hatto HTTP so'rovi bo'lmasa ham.
    string Kind,
    string Source,
    // EN: Routing fields are optional because probes and controls also use this record.
    // UZ: Tekshiruv va boshqaruv hodisalari uchun yo'naltirish maydonlari majburiy emas.
    string? RequestId = null,
    string? Node = null,
    string? Algorithm = null,
    // EN: Record the actual result, its duration and any path or diagnostic detail.
    // UZ: Haqiqiy natija, davomiylik, yo'l yoki xato tafsilotini saqlaymiz.
    int? Status = null,
    double? LatencyMs = null,
    string? Detail = null,
    // EN: Keep the reservation snapshot and attempt number so a retry can be explained later.
    // UZ: Qayta urinishni tahlil qilish uchun tanlov paytidagi ulanishlar soni va urinish raqamini saqlaymiz.
    Dictionary<string, int>? Connections = null,
    int? Attempt = null
)
{
    // EN: Journal assigns UTC time and a process-wide sequence under the same lock.
    // UZ: Journal bitta qulf ostida UTC vaqtini va jarayondagi tartib raqamini beradi.
    public DateTimeOffset Time { get; init; }
    public long Seq { get; init; }

    // EN: A journey identifies one run. A session identifies the dashboard window it started in.
    // UZ: JourneyId bitta safarni, SessionId esa u boshlangan kuzatuv seansini ajratadi.
    public string? JourneyId { get; init; }
    public string? SessionId { get; init; }

    // EN: Hop order and elapsed time belong to one journey, independent of other requests.
    // UZ: Bosqich tartibi va o'tgan vaqt faqat shu safarga tegishli.
    public int? HopIndex { get; init; }
    public double? ElapsedMs { get; init; }

    // EN: Attach the original JSON only after writing it, so the inspector can show the exact line.
    // UZ: Inspektor aynan saqlangan satrni ko'rsatishi uchun JSON matnini yozilgandan keyin qo'shamiz.
    public string? RawLine { get; init; }
}

// EN: Act as the manual HTTP client behind the Send 1 Request control.
// UZ: Bitta so'rov yuborish tugmasi uchun haqiqiy HTTP mijoz vazifasini bajaramiz.
using Relay.Balancing;
using Relay.Domain;
using Relay.Hosting;
using Relay.Observability;
using Relay.Proxy;

namespace Relay.Traffic;

public sealed class JourneyDispatcher(Journal log, CorrelatedHttpClient client, Settings settings, Pool pool)
{
    // EN: Reject invalid options before starting a journey or incrementing active counts.
    // UZ: Noto'g'ri parametrlarni safar boshlanmasdan va hisoblagich oshmasdan rad etamiz.
    public async Task<IResult> DispatchOne(Dispatch options, HttpContext ctx)
    {
        var id = options.RequestId ?? ctx.Request.Headers["X-Request-Id"].FirstOrDefault()
            ?? Guid.NewGuid().ToString("N");
        if (!RequestIds.Valid(id) || options.DelayMs is < 0 or > 5000 ||
            (options.Target != null && !pool.Nodes.Any(n => n.Id == options.Target)))
            return Results.BadRequest("Check request ID, delay (0–5000 ms) and target.");
        // EN: Always go through the public proxy, even for pinned test attempts.
        // UZ: Sinov tuguni ko'rsatilgan bo'lsa ham so'rov proksi orqali o'tadi.
        var url = $"{settings.Url}/work?delayMs={options.DelayMs}&inject={(options.FailOnce ? 1 : 0)}";
        if (options.Target != null) url += "&target=" + options.Target;
        using var message = new HttpRequestMessage(HttpMethod.Get, url);
        // EN: Bound header count and value length and exclude control characters.
        // UZ: Sarlavhalar soni va qiymat uzunligini cheklaymiz, boshqaruv belgilarini rad etamiz.
        if (options.Headers?.Count > 16) return Results.BadRequest("At most 16 custom headers.");
        foreach (var (key, value) in options.Headers ?? [])
        {
            if (!RequestHeaderMapper.AllowedHeader(key) || value == null || value.Length > 512 || value.Any(c => c < 32 || c > 126))
                return Results.BadRequest("Use printable ASCII values and custom X- headers. X-Relay-* and X-Request-Id are reserved.");
            message.Headers.Add(key, value);
        }
        var journey = new Journey(log, id);
        // EN: The first durable hop anchors the receipt and the session.
        // UZ: Birinchi saqlangan bosqich seansni va natijaning boshlang'ich raqamini belgilaydi.
        var first = journey.Hop("ClientSent", "client", "client", detail: message.RequestUri!.PathAndQuery);
        try
        {
            // EN: Read the complete worker JSON before claiming receipt at the client.
            // UZ: Mijoz javobni oldi deb qayd qilishdan avval ishchi JSON ini to'liq o'qiymiz.
            using var response = await client.Send(message, journey, ctx.RequestAborted);
            var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(ctx.RequestAborted);
            var status = (int)response.StatusCode;
            // EN: Return the recorded sequence range and actual upstream status to the UI.
            // UZ: Panelga qayd etilgan raqamlar oralig'i va haqiqiy javob kodini beramiz.
            var last = journey.Hop("ClientReceived", "client", "client", status, "HTTP response body read");
            ctx.Response.Headers["X-Request-Id"] = id;
            return Results.Ok(new
            {
                requestId = id,
                journeyId = journey.Id,
                status,
                startSeq = first.Seq,
                endSeq = last.Seq,
                response = body
            });
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or System.Text.Json.JsonException)
        {
            // EN: End the journey even when the body cannot be read. Distinguish caller cancellation from transport failure.
            // UZ: Javob o'qilmasa ham safarni tugatamiz. Mijoz bekor qilganini tarmoq xatosidan ajratamiz.
            journey.Hop("ClientDisconnected", "client", "client", ctx.RequestAborted.IsCancellationRequested ? 499 : 502);
            return Results.StatusCode(502);
        }
    }
}

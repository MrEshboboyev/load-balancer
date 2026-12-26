// EN: Join real loopback HTTP calls to a journey using a fresh one-use token per network hop.
// UZ: Har mahalliy HTTP o'tishini safarga bir martalik yangi kalit bilan bog'laymiz.
using Relay.Observability;
using System.Collections.Concurrent;

namespace Relay.Proxy;

public sealed class CorrelatedHttpClient(HttpClient client)
{
    // EN: Concurrent requests may share public IDs. Store each outstanding handoff under a private key.
    // UZ: Parallel so'rovlarda ochiq ID bir xil bo'lishi mumkin. Har uzatishni alohida ichki kalitda saqlaymiz.
    readonly ConcurrentDictionary<string, Journey> pending = new();
    // EN: This internal header travels only between Relay listeners.
    // UZ: Bu ichki sarlavha faqat Relay portlari orasida yuradi.
    public const string Token = "X-Relay-Dispatch";

    // EN: Atomically consume the key. An unrelated external request starts its own journey.
    // UZ: Kalitni bir amalda olib tashlaymiz. Tashqi so'rov o'z safarini boshlaydi.
    public Journey? Take(HttpContext ctx) =>
        pending.TryRemove(ctx.Request.Headers[Token].ToString(), out var journey) ? journey : null;

    // EN: Register before sending so even a fast worker can resolve the correct journey.
    // UZ: Tez javob beradigan ishchi ham safarni topishi uchun jo'natishdan oldin kalitni saqlaymiz.
    public async Task<HttpResponseMessage> Send(HttpRequestMessage request, Journey journey,
        CancellationToken token)
    {
        var key = Guid.NewGuid().ToString("N");
        pending[key] = journey;
        try
        {
            request.Headers.Add(Token, key);
            request.Headers.Add("X-Request-Id", journey.RequestId);
            // EN: Return after headers so the caller controls reading and cancellation of the body.
            // UZ: Javob tanasini o'qish va bekor qilishni chaqiruvchi boshqarishi uchun sarlavhalar kelganda qaytamiz.
            return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        }
        // EN: Reclaim unused keys if connection setup or delivery fails.
        // UZ: Ulanish yoki yetkazish amalga oshmasa, ishlatilmagan kalitni o'chiramiz.
        finally { pending.TryRemove(key, out _); }
    }
}

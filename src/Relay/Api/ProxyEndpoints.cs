// EN: Expose the two public L7 routes through the same proxy pipeline.
// UZ: Ikkala tashqi L7 yo'lini bir xil proksi jarayoniga ulaymiz.
using Relay.Proxy;

namespace Relay.Api;

internal static class ProxyEndpoints
{
    // EN: Both routes use the real worker pool, including deliberate failure requests.
    // UZ: Sinov xatosi so'rovlari ham haqiqiy ishchi guruhidan o'tadi.
    public static void MapProxy(this WebApplication app)
    {
        app.MapGet("/work", (HttpContext ctx, ReverseProxyService proxy) => proxy.Forward(ctx));
        app.MapGet("/fail", (HttpContext ctx, ReverseProxyService proxy) => proxy.Forward(ctx));
    }
}

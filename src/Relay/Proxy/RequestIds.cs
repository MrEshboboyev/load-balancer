// EN: The proxy and workers validate and echo the same public correlation header.
// UZ: Proksi va ishchilar bir xil ochiq so'rov identifikatorini tekshiradi va javobga qo'shadi.
namespace Relay.Proxy;

static class RequestIds
{
    // EN: Limit the ID to the character set accepted by history and replay queries.
    // UZ: ID ni tarix va takroriy ko'rish so'rovlari qabul qiladigan belgilar bilan cheklaymiz.
    public static bool Valid(string id) => id.Length is > 0 and <= 64 &&
        id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    // EN: Generate a safe replacement if a raw HTTP client omits the header or sends an invalid value.
    // UZ: HTTP mijoz sarlavhani bermasa yoki qiymat yaroqsiz bo'lsa, yangi ID yaratamiz.
    public static string Get(HttpContext ctx)
    {
        var id = ctx.Request.Headers["X-Request-Id"].ToString();
        if (!Valid(id)) id = Guid.NewGuid().ToString("N");
        ctx.Response.Headers["X-Request-Id"] = id;
        return id;
    }
}

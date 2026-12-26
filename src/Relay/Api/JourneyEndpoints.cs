// EN: Connect manual dispatch to the loopback HTTP client.
// UZ: Qo'lda yuborish yo'lini mahalliy HTTP mijozga ulaymiz.
using Relay.Domain;
using Relay.Traffic;

namespace Relay.Api;

internal static class JourneyEndpoints
{
    // EN: An empty body requests a single journey with default settings.
    // UZ: Bo'sh tana standart sozlamalar bilan bitta safarni boshlaydi.
    public static void MapJourneys(this WebApplication app) =>
        app.MapPost("/api/journey/send", (Dispatch? options, HttpContext ctx, JourneyDispatcher dispatcher) =>
            dispatcher.DispatchOne(options ?? new(), ctx));
}

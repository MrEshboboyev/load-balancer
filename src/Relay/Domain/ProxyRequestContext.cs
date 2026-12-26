// EN: Freeze routing inputs at ingress so a configuration update cannot change a retry mid-request.
// UZ: Qayta urinish paytida sozlama o'zgarmasligi uchun kirishdagi tanlov ma'lumotlarini saqlaymiz.
namespace Relay.Domain;

public sealed record ProxyRequestContext(
    Algorithm Algorithm,
    string ClientIp,
    // EN: Only the first attempt may use a pinned test worker or an injected failure.
    // UZ: Sinov tuguni va ataylab kiritilgan xato faqat birinchi urinishga tegishli.
    Node? Target,
    bool FailOnce,
    // EN: Custom headers may cross the proxy only for a correlated manual dispatch.
    // UZ: Qo'shimcha sarlavhalar faqat ichki belgisi bor qo'lda yuborilgan so'rovda uzatiladi.
    bool Manual
);

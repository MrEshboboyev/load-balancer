// EN: Control which headers can cross the client, gateway and worker boundaries.
// UZ: Mijoz, proksi va ishchi orasida qaysi sarlavhalar o'tishini boshqaramiz.
namespace Relay.Proxy;

internal static class RequestHeaderMapper
{
    // EN: Reserve correlation and attempt headers so callers cannot impersonate the internal sender.
    // UZ: Mijoz ichki yuboruvchi nomidan chiqmasligi uchun bog'lash va urinish sarlavhalarini saqlab qo'yamiz.
    public static bool AllowedHeader(string key) =>
        key.StartsWith("X-", StringComparison.OrdinalIgnoreCase) &&
        !key.StartsWith("X-Relay-", StringComparison.OrdinalIgnoreCase) &&
        !key.Equals("X-Request-Id", StringComparison.OrdinalIgnoreCase) &&
        key.Length is > 2 and <= 64 && key.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    // EN: Only copy validated extension headers from the manual client, never cookies or hop-by-hop headers.
    // UZ: Faqat ichki mijozning tekshirilgan qo'shimcha sarlavhalarini o'tkazamiz. Cookie va bitta ulanishga tegishli maydonlar qoladi.
    public static void Map(HttpRequest incoming, HttpRequestMessage outgoing, int attempt, bool manual)
    {
        outgoing.Headers.Add("X-Relay-Attempt", attempt.ToString());
        if (!manual) return;

        foreach (var header in incoming.Headers)
            if (AllowedHeader(header.Key))
                outgoing.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray());
    }
}

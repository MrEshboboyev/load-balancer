// EN: Centralize the retry budget for Relay's GET requests.
// UZ: Relay GET so'rovlari uchun qayta urinish chegarasini bir joyda belgilaymiz.
namespace Relay.Proxy;

internal static class FailoverPolicy
{
    // EN: Count the original attempt in the budget, leaving at most one retry.
    // UZ: Birinchi urinish ham hisobga kiradi, shuning uchun faqat bir marta takrorlash mumkin.
    public const int MaxAttempts = 2;

    // EN: Allow one alternate worker after a server error. Never retry a canceled request or a 4xx response.
    // UZ: Server xatosidan so'ng bir marta boshqa ishchini sinaymiz. Bekor qilingan so'rov va 4xx ni takrorlamaymiz.
    public static bool ShouldRetry(int attempt, int status, CancellationToken aborted) =>
        attempt < MaxAttempts && status >= 500 && !aborted.IsCancellationRequested;
}

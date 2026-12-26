// EN: Convert probe results into health transitions while Pool holds the node lock.
// UZ: Pool qulfi ostida tekshiruv natijalaridan tugun holatining o'zgarishini aniqlaymiz.
using Relay.Domain;

namespace Relay.Health;

internal sealed class NodeStateManager(int unhealthyAfter, int healthyAfter)
{
    // EN: Only consecutive results count. One opposite result breaks the streak.
    // UZ: Faqat ketma-ket bir xil natijalar sanaladi. Teskari natija sanoqni uzadi.
    public string? Observe(Node node, bool ok)
    {
        node.Successes = ok ? Math.Min(healthyAfter, node.Successes + 1) : 0;
        node.Failures = ok ? 0 : Math.Min(unhealthyAfter, node.Failures + 1);

        // EN: Wait for the configured threshold, then emit only the first verdict or a change.
        // UZ: Belgilangan chegarani kutamiz, so'ng faqat ilk xulosa yoki holat o'zgarishini qaytaramiz.
        if (node.Failures < unhealthyAfter && node.Successes < healthyAfter)
            return null;
        if (node.Checked && node.Healthy == ok)
            return null;

        // EN: Clear old scheduling credit so a recovering worker cannot monopolize requests.
        // UZ: Tiklangan ishchi barcha so'rovlarni egallamasligi uchun eski ballni tozalaymiz.
        node.Checked = true;
        node.Healthy = ok;
        node.Score = 0;
        return ok ? "Healthy" : "Unhealthy";
    }
}

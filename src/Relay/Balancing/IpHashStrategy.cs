// EN: IP affinity is stable while the eligible workers and their order stay the same.
// UZ: Yaroqli ishchilar va ularning tartibi o'zgarmasa, bir IP bir xil tugunga boradi.
using Relay.Domain;

namespace Relay.Balancing;

internal sealed class IpHashStrategy : ILoadBalancingStrategy
{
    // EN: Use the existing deterministic FNV-1a calculation so restarts keep the same mapping.
    // UZ: Qayta ishga tushganda taqsimot saqlanishi uchun avvalgi FNV-1a hisobidan foydalanamiz.
    public Node Choose(Node[] ready, string clientIp)
    {
        uint hash = 2166136261;
        foreach (var c in clientIp)
            hash = unchecked((hash ^ c) * 16777619);

        // EN: Map the result into the filtered array, including when a retry removes a node.
        // UZ: Qayta urinishda tugun chiqarilsa ham natijani saralangan ro'yxat chegarasiga keltiramiz.
        return ready[hash % ready.Length];
    }
}

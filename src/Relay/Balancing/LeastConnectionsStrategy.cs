// EN: Least connections favors workers with fewer unfinished proxy attempts.
// UZ: Bu usul hali tugamagan urinishlari kamroq bo'lgan ishchini afzal ko'radi.
using Relay.Domain;

namespace Relay.Balancing;

internal sealed class LeastConnectionsStrategy : ILoadBalancingStrategy
{
    // EN: MinBy keeps the first node on ties. Pool reserves it before another caller can choose.
    // UZ: Qiymatlar teng bo'lsa MinBy birinchisini oladi. Keyingi tanlovdan oldin Pool bandlikni oshiradi.
    public Node Choose(Node[] ready, string clientIp) => ready.MinBy(node => node.Active)!;
}

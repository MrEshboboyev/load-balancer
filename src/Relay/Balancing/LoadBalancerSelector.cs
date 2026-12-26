// EN: Translate a request's algorithm snapshot into a concrete strategy.
// UZ: So'rov boshida saqlangan algoritmga mos strategiyani topamiz.
using Relay.Domain;

namespace Relay.Balancing;

internal sealed class LoadBalancerSelector
{
    // EN: Keep one instance per pool so switching algorithms does not reset the round-robin cursor.
    // UZ: Algoritm almashganda navbat yo'qolmasligi uchun har bir guruhda strategiyalarni saqlaymiz.
    private readonly Dictionary<Algorithm, ILoadBalancingStrategy> strategies = new()
    {
        [Algorithm.RoundRobin] = new RoundRobinStrategy(),
        [Algorithm.WeightedRoundRobin] = new WeightedRoundRobinStrategy(),
        [Algorithm.LeastConnections] = new LeastConnectionsStrategy(),
        [Algorithm.IpHash] = new IpHashStrategy()
    };

    // EN: Never silently substitute another policy for an unknown algorithm.
    // UZ: Noma'lum algoritmni boshqa qoida bilan yashirincha almashtirmaymiz.
    public Node Choose(Algorithm algorithm, Node[] ready, string ip) =>
        strategies.TryGetValue(algorithm, out var strategy)
            ? strategy.Choose(ready, ip)
            : throw new ArgumentOutOfRangeException(nameof(algorithm));
}

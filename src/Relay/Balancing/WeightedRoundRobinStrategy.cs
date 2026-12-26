// EN: Smooth weighted round robin spreads a larger share across the cycle.
// UZ: Vaznli round robin katta ulushni butun davr bo'ylab tengroq tarqatadi.
using Relay.Domain;

namespace Relay.Balancing;

internal sealed class WeightedRoundRobinStrategy : ILoadBalancingStrategy
{
    // EN: Give each eligible node credit proportional to its configured capacity.
    // UZ: Har bir yaroqli tugunga quvvatiga mos ball qo'shamiz.
    public Node Choose(Node[] ready, string clientIp)
    {
        foreach (var node in ready)
            node.Score += node.Weight;

        // EN: Charge one full round to the winner so other nodes catch up.
        // UZ: Boshqa tugunlarga ham navbat yetishi uchun g'olibdan jami vaznni ayiramiz.
        var winner = ready.MaxBy(node => node.Score)!;
        winner.Score -= ready.Sum(node => node.Weight);
        return winner;
    }
}

// EN: Round robin gives each eligible worker one turn in array order.
// UZ: Round robin yaroqli ishchilarga ro'yxat tartibida navbat beradi.
using Relay.Domain;

namespace Relay.Balancing;

internal sealed class RoundRobinStrategy : ILoadBalancingStrategy
{
    // EN: The pool lock protects this cursor. Unsigned wraparound keeps the index nonnegative.
    // UZ: Ko'rsatkichni Pool qulfi himoya qiladi. Ishorasiz son chegaradan o'tsa ham indeks manfiy bo'lmaydi.
    private uint cursor;

    // EN: Advance exactly once per selection, using the current eligible count.
    // UZ: Har tanlovda bir qadam siljiymiz va joriy yaroqli tugunlar soniga bo'lishdan qolgan qoldiqni olamiz.
    public Node Choose(Node[] ready, string clientIp) => ready[cursor++ % ready.Length];
}

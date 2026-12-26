// EN: A strategy chooses one worker from the nonempty list already filtered by Pool.
// UZ: Strategiya Pool saralagan bo'sh bo'lmagan ro'yxatdan bitta ishchini tanlaydi.
using Relay.Domain;

namespace Relay.Balancing;

internal interface ILoadBalancingStrategy
{
    // EN: Pool holds its lock during this synchronous call. Never do network I/O here.
    // UZ: Bu chaqiruvda Pool qulfi band. Bu yerda tarmoq amallarini bajarmaymiz.
    Node Choose(Node[] ready, string clientIp);
}

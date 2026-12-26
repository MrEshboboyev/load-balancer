// EN: A partial update preserves settings omitted by the caller.
// UZ: Mijoz yubormagan sozlamalar o'z qiymatini saqlaydi.
namespace Relay.Domain;

public record Change(
    Algorithm? Algorithm, 
    int? Rps, 
    int? DelayMs, 
    int? ErrorPercent
)
{
    // EN: Reject invalid rates, timings, percentages and unknown numeric enum values before publishing.
    // UZ: Tezlik, kechikish, foiz va algoritm raqamini sozlamani qo'llashdan avval tekshiramiz.
    internal bool IsValid => 
        Rps is not (< 1 or > 50) && 
        DelayMs is not (< 0 or > 5000) &&
        ErrorPercent is not (< 0 or > 100) 
        && (Algorithm is not { } value || Enum.IsDefined(value));

    // EN: Apply a patch to one consistent snapshot under the traffic service lock.
    // UZ: Trafik xizmati qulfi ostida bitta yaxlit sozlamani yangilaymiz.
    public TrafficConfig Apply(TrafficConfig current) => current with
    {
        Rps = Rps ?? current.Rps,
        DelayMs = DelayMs ?? current.DelayMs,
        Algorithm = Algorithm ?? current.Algorithm,
        ErrorPercent = ErrorPercent ?? current.ErrorPercent
    };
}

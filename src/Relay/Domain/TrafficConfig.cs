// EN: The generator reads an immutable rate, delay and error percentage. Only an explicit start enables it.
// UZ: Generator tezlik, kechikish va xato foizini birga o'qiydi. U faqat start buyrug'i bilan ishlaydi.
namespace Relay.Domain;

public record TrafficConfig(
    Algorithm Algorithm = Algorithm.RoundRobin, 
    int Rps = 4,
    int DelayMs = 250,
    int ErrorPercent = 0, 
    bool Running = false
);

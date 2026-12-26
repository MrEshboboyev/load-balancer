// EN: Pair a reserved worker with the active counts taken at the same instant for the forwarding log.
// UZ: Tanlangan ishchi va ayni paytdagi faol ulanishlar soni birga jurnalga tushadi.
namespace Relay.Domain;

public record Selection(
    Node Node, 
    Dictionary<string, int> Connections
);

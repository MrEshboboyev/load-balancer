// EN: Manual input to the loopback client. Delay and failure options exercise real worker endpoints.
// UZ: Mahalliy mijoz uchun qo'lda berilgan kechikish va xato sozlamalari haqiqiy ishchi serverda sinaladi.
namespace Relay.Domain;

public record Dispatch(
    string? RequestId = null, 
    int DelayMs = 250,
    bool FailOnce = false,
    string? Target = null, 
    Dictionary<string, string>? Headers = null
);

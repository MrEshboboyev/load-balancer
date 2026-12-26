// EN: Dashboard sample with total arrivals, arrivals this second, mean latency and failure percentage.
// UZ: Panel uchun jami va oxirgi soniyadagi so'rovlar soni, o'rtacha kechikish hamda xato foizi.
namespace Relay.Domain;

public record Sample(
    long Total, 
    int Rps, 
    double Latency, 
    double Errors
);

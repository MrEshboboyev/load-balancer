// EN: These strategy names are also the values sent to the browser and written to disk.
// UZ: Algoritm nomlari brauzerga yuboriladi va jurnalga aynan shu ko'rinishda yoziladi.
namespace Relay.Domain;

public enum Algorithm 
{ 
    RoundRobin, 
    WeightedRoundRobin, 
    LeastConnections, 
    IpHash 
}

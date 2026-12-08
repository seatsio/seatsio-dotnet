using System.Collections.Generic;

namespace SeatsioDotNet.Events;

public class SeasonData
{
    public ForSaleConfig ForSaleConfig { get; set; }
    public Dictionary<string, string> ObjectPriceModifiers { get; set; }
}

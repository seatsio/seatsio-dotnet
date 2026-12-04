using System.Collections.Generic;

namespace SeatsioDotNet.Events;

public class BestAvailable
{
    public int Number { get; }
    public IEnumerable<string> Categories { get; }
    public string Zone { get; }
    public string[] Sections { get; }
    public IEnumerable<Dictionary<string, object>> ExtraData { get; }
    public string[] TicketTypes { get; }
    public IEnumerable<string> PriceModifiers { get; }
    public bool? TryToPreventOrphanSeats;
    public int? AccessibleSeats;

    public BestAvailable(int number, IEnumerable<string> categories = null, IEnumerable<Dictionary<string, object>> extraData = null,
        string[] ticketTypes = null, bool? tryToPreventOrphanSeats = null, string zone = null, string[] sections = null, int? accessibleSeats = null, IEnumerable<string> priceModifiers = null)
    {
        Categories = categories;
        Number = number;
        ExtraData = extraData;
        TicketTypes = ticketTypes;
        TryToPreventOrphanSeats = tryToPreventOrphanSeats;
        Zone = zone;
        Sections = sections;
        AccessibleSeats = accessibleSeats;
        PriceModifiers = priceModifiers;
    }

    public Dictionary<string, object> AsDictionary()
    {
        var dictionary = new Dictionary<string, object>
        {
            {"number", Number}
        };

        if (Categories != null)
        {
            dictionary.Add("categories", Categories);
        }

        if (PriceModifiers != null)
        {
            dictionary.Add("priceModifiers", PriceModifiers);
        }

        if (Zone != null)
        {
            dictionary.Add("zone", Zone);
        }

        if (Sections != null)
        {
            dictionary.Add("sections", Sections);
        }

        if (ExtraData != null)
        {
            dictionary.Add("extraData", ExtraData);
        }

        if (TicketTypes != null)
        {
            dictionary.Add("ticketTypes", TicketTypes);
        }

        if (TryToPreventOrphanSeats != null)
        {
            dictionary.Add("tryToPreventOrphanSeats", TryToPreventOrphanSeats);
        }

        if (AccessibleSeats != null)
        {
            dictionary.Add("accessibleSeats", AccessibleSeats);
        }

        return dictionary;
    }
}
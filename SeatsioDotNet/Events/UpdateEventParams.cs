using System;
using System.Collections.Generic;
using SeatsioDotNet.Charts;

namespace SeatsioDotNet.Events;

public class UpdateEventParams
{
    public string Key { get; set; }
    public string Name { get; set; }
    public DateOnly? Date { get; set; }
    public TableBookingConfig TableBookingConfig { get; set; }
    public Dictionary<string, object> ObjectCategories { get; set; }
    public Category[] Categories { get; set; }
    public PriceModifier[] PriceModifiers { get; set; }
    private Dictionary<string, string> _objectPriceModifiers;

    public Dictionary<string, string> ObjectPriceModifiers
    {
        get => _objectPriceModifiers;
        set
        {
            _objectPriceModifiers = value;
            ObjectPriceModifiersSet = true;
        }
    }

    internal bool ObjectPriceModifiersSet { get; private set; }
    public bool? IsInThePast { get; set; }

    public UpdateEventParams WithKey(string key)
    {
        Key = key;
        return this;
    }

    public UpdateEventParams WithTableBookingConfig(TableBookingConfig tableBookingConfig)
    {
        TableBookingConfig = tableBookingConfig;
        return this;
    }

    public UpdateEventParams WithObjectCategories(Dictionary<string, object> objectCategories)
    {
        ObjectCategories = objectCategories;
        return this;
    }

    public UpdateEventParams WithCategories(Category[] categories)
    {
        Categories = categories;
        return this;
    }

    public UpdateEventParams WithPriceModifiers(PriceModifier[] priceModifiers)
    {
        PriceModifiers = priceModifiers;
        return this;
    }

    public UpdateEventParams WithObjectPriceModifiers(Dictionary<string, string> objectPriceModifiers)
    {
        ObjectPriceModifiers = objectPriceModifiers;
        return this;
    }

    public UpdateEventParams WithName(string name)
    {
        Name = name;
        return this;
    }

    public UpdateEventParams WithDate(DateOnly date)
    {
        Date = date;
        return this;
    }

    public UpdateEventParams WithIsInThePast(bool isInThePast)
    {
        IsInThePast = isInThePast;
        return this;
    }
}
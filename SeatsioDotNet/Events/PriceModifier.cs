using System.Text.Json.Serialization;

namespace SeatsioDotNet.Events;

public class PriceModifier
{
    public string Key { get; set; }
    public string Name { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string Color { get; set; }

    public PriceModifier()
    {
    }

    public PriceModifier(string key, string name, string color = null)
    {
        Key = key;
        Name = name;
        Color = color;
    }

    public override bool Equals(object obj)
    {
        return obj is PriceModifier other &&
               Key == other.Key &&
               Name == other.Name &&
               Color == other.Color;
    }

    public override int GetHashCode()
    {
        return System.HashCode.Combine(Key, Name, Color);
    }
}

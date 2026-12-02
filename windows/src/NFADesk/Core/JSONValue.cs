using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NFADesk.Core;

/// <summary>A lossless JSON tree, including keys the settings editor does not know about.</summary>
[JsonConverter(typeof(JSONValue.Converter))]
public readonly struct JSONValue : IEquatable<JSONValue>
{
    private static readonly JsonElement NullElement = JsonSerializer.SerializeToElement<object?>(null);
    private readonly JsonElement value;
    private JSONValue(JsonElement value) => this.value = value;
    public JsonElement Element => value.ValueKind == JsonValueKind.Undefined ? NullElement : value;
    public static JSONValue Null => default;
    public static JSONValue String(string value) => new(JsonSerializer.SerializeToElement(value));
    public static JSONValue Number(decimal value) => new(JsonSerializer.SerializeToElement(value));
    public static JSONValue Bool(bool value) => new(JsonSerializer.SerializeToElement(value));
    public static JSONValue Object(IReadOnlyDictionary<string, JSONValue> value) => new(JsonSerializer.SerializeToElement(value));
    public static JSONValue Array(IEnumerable<JSONValue> value) => new(JsonSerializer.SerializeToElement(value));

    public string Text => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!,
        JsonValueKind.Number => value.TryGetDecimal(out var number)
            ? number.ToString("G29", CultureInfo.InvariantCulture) : value.GetRawText(),
        _ => ""
    };

    public IReadOnlyList<JSONValue> Items => value.ValueKind == JsonValueKind.Array
        ? value.EnumerateArray().Select(item => new JSONValue(item)).ToArray() : [];

    public IReadOnlyDictionary<string, JSONValue> Properties => value.ValueKind == JsonValueKind.Object
        ? value.EnumerateObject().ToDictionary(p => p.Name, p => new JSONValue(p.Value), StringComparer.Ordinal)
        : new Dictionary<string, JSONValue>(StringComparer.Ordinal);

    public JSONValue? At(string path) => At(Split(path));

    // Components can also be literal dotted keys such as "11.M.1".
    public JSONValue? At(ReadOnlySpan<string> path)
    {
        var node = Element;
        foreach (var key in path)
        {
            if (node.ValueKind == JsonValueKind.Object && node.TryGetProperty(key, out var child)) node = child;
            else if (node.ValueKind == JsonValueKind.Array && Index(key, out var index) && index < node.GetArrayLength())
                node = node[index];
            else return null;
        }
        return new JSONValue(node);
    }

    public JSONValue Set(string path, JSONValue replacement) => Set(Split(path), replacement);

    public JSONValue Set(ReadOnlySpan<string> path, JSONValue replacement)
    {
        if (path.IsEmpty) return replacement;
        var key = path[0];
        if (value.ValueKind == JsonValueKind.Object)
        {
            var properties = new Dictionary<string, JSONValue>(Properties, StringComparer.Ordinal);
            properties[key] = properties.GetValueOrDefault(key).Set(path[1..], replacement);
            return Object(properties);
        }

        if (Index(key, out var index))
        {
            var items = Items.ToList();
            while (items.Count <= index) items.Add(Null);
            items[index] = items[index].Set(path[1..], replacement);
            return Array(items);
        }
        if (value.ValueKind == JsonValueKind.Array) return this;
        return Object(new Dictionary<string, JSONValue> { [key] = Null.Set(path[1..], replacement) });
    }

    private static bool Index(string key, out int index) =>
        int.TryParse(key, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out index) && index >= 0;
    private static string[] Split(string path) => path.Split('.', StringSplitOptions.RemoveEmptyEntries);

    public bool Equals(JSONValue other) => JsonElement.DeepEquals(Element, other.Element);
    public override bool Equals(object? obj) => obj is JSONValue other && Equals(other);
    public override int GetHashCode() => Element.ValueKind switch
    {
        JsonValueKind.Object => Properties.Aggregate(0, (hash, p) => hash ^ HashCode.Combine(p.Key, p.Value)),
        JsonValueKind.Array => Items.Aggregate(17, (hash, item) => HashCode.Combine(hash, item)),
        JsonValueKind.String => HashCode.Combine(Element.ValueKind, Text),
        JsonValueKind.Number => HashCode.Combine(Element.ValueKind, Element.GetDouble()),
        _ => Element.ValueKind.GetHashCode()
    };
    public static bool operator ==(JSONValue a, JSONValue b) => a.Equals(b);
    public static bool operator !=(JSONValue a, JSONValue b) => !a.Equals(b);

    public sealed class Converter : JsonConverter<JSONValue>
    {
        public override JSONValue Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            new(JsonElement.ParseValue(ref reader));
        public override void Write(Utf8JsonWriter writer, JSONValue value, JsonSerializerOptions options) =>
            value.Element.WriteTo(writer);
    }
}

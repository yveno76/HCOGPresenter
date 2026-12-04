using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace CueScreens;

/// Reads and writes the same library files as the Mac app. Fields this version doesn't use are kept in
/// `Rec.Extra` and written back, so a library opened here loses nothing.
public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new GuidConverter(), new DateConverter(), new SwiftEnumConverter(), new LooksConverter() },
    };
    public static string Write<T>(T v) => JsonSerializer.Serialize(v, Options);
    public static T Read<T>(string s) => JsonSerializer.Deserialize<T>(s, Options) ?? throw new JsonException("empty");
    public static T Copy<T>(T v) => Read<T>(Write(v));
}

public abstract class Rec
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// Swift writes UUIDs in capitals.
public class GuidConverter : JsonConverter<Guid>
{
    public override Guid Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) => Guid.Parse(r.GetString()!);
    public override void Write(Utf8JsonWriter w, Guid v, JsonSerializerOptions o) => w.WriteStringValue(v.ToString().ToUpperInvariant());
}

/// ISO 8601 without fractions of a second, the only form Swift's decoder accepts.
public class DateConverter : JsonConverter<DateTime>
{
    public override DateTime Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) =>
        DateTime.Parse(r.GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToLocalTime();
    public override void Write(Utf8JsonWriter w, DateTime v, JsonSerializerOptions o) =>
        w.WriteStringValue(v.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
}

/// A Swift enum case with its values: {"next":{}}, {"macro":{"_0":"..."}}. Never changed once made.
public class SwiftEnum
{
    public string Case { get; }
    public JsonObject Args { get; }
    public SwiftEnum(string name, JsonObject? args = null) { Case = name; Args = args ?? new(); }

    public static SwiftEnum Of(string name) => new(name);
    public static SwiftEnum Of(string name, JsonObject args) => new(name, args);
    public static SwiftEnum Of(string name, Guid id) => new(name, new() { ["_0"] = id.ToString().ToUpperInvariant() });
    public static SwiftEnum Of(string name, string s) => new(name, new() { ["_0"] = s });
    public static SwiftEnum Of(string name, MediaRef m) => new(name, new() { ["_0"] = JsonSerializer.SerializeToNode(m, Json.Options) });

    public string Str(string k = "_0") => (string?)Args[k] ?? "";
    public Guid Id(string k = "_0") => Guid.TryParse((string?)Args[k], out var g) ? g : Guid.Empty;
    public Guid? MaybeId(string k) => Guid.TryParse((string?)Args[k], out var g) ? g : null;
    public double Num(string k = "_0") => Args[k] is { } n && double.TryParse(n.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;
    public int Int(string k = "_0") => (int)Num(k);
    public T? As<T>(string k = "_0") where T : class => Args[k] is { } n ? n.Deserialize<T>(Json.Options) : null;
    public override string ToString() => Case + (Args.Count == 0 ? "" : Args.ToJsonString());
}

public class SwiftEnumConverter : JsonConverter<SwiftEnum>
{
    public override SwiftEnum Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
    {
        var obj = JsonNode.Parse(ref r) as JsonObject ?? throw new JsonException("expected an enum case");
        var first = obj.First();
        return new SwiftEnum(first.Key, first.Value?.DeepClone() as JsonObject);
    }
    public override void Write(Utf8JsonWriter w, SwiftEnum v, JsonSerializerOptions o)
    {
        w.WriteStartObject();
        w.WritePropertyName(v.Case);
        v.Args.WriteTo(w);
        w.WriteEndObject();
    }
}

/// Swift writes a dictionary keyed by UUID as a list: key, value, key, value.
public class LooksConverter : JsonConverter<Dictionary<Guid, ScreenLook>>
{
    public override Dictionary<Guid, ScreenLook> Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
    {
        var d = new Dictionary<Guid, ScreenLook>();
        if (r.TokenType != JsonTokenType.StartArray) throw new JsonException("expected a list of screens");
        while (r.Read() && r.TokenType != JsonTokenType.EndArray)
        {
            var id = Guid.Parse(r.GetString()!);
            r.Read();
            d[id] = JsonSerializer.Deserialize<ScreenLook>(ref r, o)!;
        }
        return d;
    }
    public override void Write(Utf8JsonWriter w, Dictionary<Guid, ScreenLook> v, JsonSerializerOptions o)
    {
        w.WriteStartArray();
        foreach (var (k, l) in v) { w.WriteStringValue(k.ToString().ToUpperInvariant()); JsonSerializer.Serialize(w, l, o); }
        w.WriteEndArray();
    }
}

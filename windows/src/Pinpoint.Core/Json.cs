using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pinpoint.Core;

public enum JsonKind { Null, Bool, Number, String, Array, Object }

/// <summary>A small immutable JSON tree for LLM tool schemas, tool inputs and API payloads.</summary>
public sealed class JsonValue : IEquatable<JsonValue>
{
    public JsonKind Kind { get; }
    private readonly bool _bool;
    private readonly double _number;
    private readonly string? _string;
    private readonly List<JsonValue>? _array;
    private readonly Dictionary<string, JsonValue>? _object;

    private JsonValue(JsonKind kind, bool b = false, double n = 0, string? s = null,
                      List<JsonValue>? a = null, Dictionary<string, JsonValue>? o = null)
    {
        Kind = kind; _bool = b; _number = n; _string = s; _array = a; _object = o;
    }

    public static readonly JsonValue Null = new(JsonKind.Null);
    public static readonly JsonValue True = new(JsonKind.Bool, b: true);
    public static readonly JsonValue False = new(JsonKind.Bool, b: false);

    public static JsonValue Of(bool b) => b ? True : False;
    public static JsonValue Of(double n) => new(JsonKind.Number, n: n);
    public static JsonValue Of(string? s) => s is null ? Null : new JsonValue(JsonKind.String, s: s);
    public static JsonValue Arr(params JsonValue[] items) => new(JsonKind.Array, a: [.. items]);
    public static JsonValue Arr(IEnumerable<JsonValue> items) => new(JsonKind.Array, a: [.. items]);
    public static JsonValue Arr(IEnumerable<string> items) => new(JsonKind.Array, a: items.Select(Of).ToList());

    /// <summary>Builds an object; a repeated key keeps the last value.</summary>
    public static JsonValue Obj(params (string Key, JsonValue Value)[] pairs)
    {
        var d = new Dictionary<string, JsonValue>(StringComparer.Ordinal);
        foreach (var (k, v) in pairs) d[k] = v;
        return new JsonValue(JsonKind.Object, o: d);
    }

    public static JsonValue Obj(IEnumerable<KeyValuePair<string, JsonValue>> pairs)
    {
        var d = new Dictionary<string, JsonValue>(StringComparer.Ordinal);
        foreach (var kv in pairs) d[kv.Key] = kv.Value;
        return new JsonValue(JsonKind.Object, o: d);
    }

    public static implicit operator JsonValue(string? s) => Of(s);
    public static implicit operator JsonValue(double n) => Of(n);
    public static implicit operator JsonValue(int n) => Of(n);
    public static implicit operator JsonValue(bool b) => Of(b);

    public JsonValue? this[string key] => _object is not null && _object.TryGetValue(key, out var v) ? v : null;
    public JsonValue? this[int index] => _array is not null && index >= 0 && index < _array.Count ? _array[index] : null;

    public string? StringValue => Kind switch
    {
        JsonKind.String => _string,
        JsonKind.Number => Math.Round(_number) == _number && Math.Abs(_number) < 9e18
            ? ((long)_number).ToString(CultureInfo.InvariantCulture)
            : _number.ToString("R", CultureInfo.InvariantCulture),
        JsonKind.Bool => _bool ? "true" : "false",
        _ => null,
    };

    public double? DoubleValue => Kind switch
    {
        JsonKind.Number => _number,
        JsonKind.String => double.TryParse(_string!.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null,
        _ => null,
    };

    public bool? BoolValue => Kind switch
    {
        JsonKind.Bool => _bool,
        JsonKind.String => _string!.ToLowerInvariant() is "true" or "yes" or "1",
        JsonKind.Number => _number != 0,
        _ => null,
    };

    public IReadOnlyList<JsonValue>? ArrayValue => _array;
    public IReadOnlyDictionary<string, JsonValue>? ObjectValue => _object;

    public static JsonValue Parse(string json) => Parse(Encoding.UTF8.GetBytes(json));

    public static JsonValue Parse(ReadOnlySpan<byte> utf8)
    {
        var reader = new Utf8JsonReader(utf8, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Disallow });
        using var doc = JsonDocument.ParseValue(ref reader);
        return From(doc.RootElement);
    }

    public static JsonValue? TryParse(string json)
    {
        try { return Parse(json); } catch (JsonException) { return null; }
    }

    public static JsonValue? TryParse(ReadOnlySpan<byte> utf8)
    {
        try { return Parse(utf8); } catch (JsonException) { return null; }
    }

    public static JsonValue From(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => Null,
        JsonValueKind.True => True,
        JsonValueKind.False => False,
        JsonValueKind.Number => Of(e.GetDouble()),
        JsonValueKind.String => Of(e.GetString()),
        JsonValueKind.Array => Arr(e.EnumerateArray().Select(From)),
        _ => Obj(e.EnumerateObject().Select(p => new KeyValuePair<string, JsonValue>(p.Name, From(p.Value)))),
    };

    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Compact UTF-8 JSON with sorted keys and unescaped slashes.</summary>
    public byte[] ToBytes()
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, WriterOptions)) Write(w);
        return ms.ToArray();
    }

    public string ToJsonString() => Encoding.UTF8.GetString(ToBytes());
    public override string ToString() => ToJsonString();

    public void Write(Utf8JsonWriter w)
    {
        switch (Kind)
        {
            case JsonKind.Null: w.WriteNullValue(); break;
            case JsonKind.Bool: w.WriteBooleanValue(_bool); break;
            case JsonKind.Number: JsonNumbers.Write(w, _number); break;
            case JsonKind.String: w.WriteStringValue(_string); break;
            case JsonKind.Array:
                w.WriteStartArray();
                foreach (var v in _array!) v.Write(w);
                w.WriteEndArray();
                break;
            case JsonKind.Object:
                w.WriteStartObject();
                foreach (var kv in _object!.OrderBy(k => k.Key, StringComparer.Ordinal))
                {
                    w.WritePropertyName(kv.Key);
                    kv.Value.Write(w);
                }
                w.WriteEndObject();
                break;
        }
    }

    public bool Equals(JsonValue? other)
    {
        if (other is null || other.Kind != Kind) return false;
        return Kind switch
        {
            JsonKind.Null => true,
            JsonKind.Bool => _bool == other._bool,
            JsonKind.Number => _number.Equals(other._number),
            JsonKind.String => _string == other._string,
            JsonKind.Array => _array!.SequenceEqual(other._array!),
            _ => _object!.Count == other._object!.Count &&
                 _object.All(kv => other._object.TryGetValue(kv.Key, out var v) && kv.Value.Equals(v)),
        };
    }

    public override bool Equals(object? obj) => obj is JsonValue v && Equals(v);

    public override int GetHashCode() => Kind switch
    {
        JsonKind.Bool => _bool.GetHashCode(),
        JsonKind.Number => _number.GetHashCode(),
        JsonKind.String => _string!.GetHashCode(StringComparison.Ordinal),
        JsonKind.Array => _array!.Count,
        JsonKind.Object => _object!.Count * 31,
        _ => 0,
    };

    public static bool operator ==(JsonValue? a, JsonValue? b) => a is null ? b is null : a.Equals(b);
    public static bool operator !=(JsonValue? a, JsonValue? b) => !(a == b);

    /// <summary>Pulls the first balanced {...} JSON object out of free text (models often wrap JSON in prose or fences).</summary>
    public static JsonValue? ExtractObject(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] != '{') continue;
            int depth = 0;
            bool inString = false, escape = false;
            for (int j = i; j < text.Length; j++)
            {
                char ch = text[j];
                if (inString)
                {
                    if (escape) escape = false;
                    else if (ch == '\\') escape = true;
                    else if (ch == '"') inString = false;
                }
                else if (ch == '"') inString = true;
                else if (ch == '{') depth++;
                else if (ch == '}')
                {
                    depth--;
                    if (depth == 0)
                    {
                        var v = TryParse(text[i..(j + 1)]);
                        if (v is { Kind: JsonKind.Object }) return v;
                        break;
                    }
                }
            }
        }
        return null;
    }
}

internal static class JsonNumbers
{
    public static void Write(Utf8JsonWriter w, double n)
    {
        if (double.IsNaN(n) || double.IsInfinity(n)) w.WriteNullValue();
        else if (Math.Round(n) == n && Math.Abs(n) < 1e15) w.WriteNumberValue((long)n);
        else w.WriteNumberValue(n);
    }
}

/// <summary>Enum values written as lower-camel strings ("apiKey", "accountID"), matching the macOS raw values.</summary>
public sealed class CamelEnumConverter<T> : JsonStringEnumConverter<T> where T : struct, Enum
{
    public CamelEnumConverter() : base(JsonNamingPolicy.CamelCase, allowIntegerValues: false) { }
}

public static class RawEnum<T> where T : struct, Enum
{
    private static readonly Dictionary<T, string> ToRaw = Enum.GetValues<T>().ToDictionary(v => v, v => JsonNamingPolicy.CamelCase.ConvertName(v.ToString()));
    private static readonly Dictionary<string, T> FromRaw = ToRaw.ToDictionary(kv => kv.Value, kv => kv.Key, StringComparer.Ordinal);

    public static string Of(T value) => ToRaw[value];
    public static T? Parse(string? raw) => raw is not null && FromRaw.TryGetValue(raw, out var v) ? v : null;
    public static IEnumerable<T> All => Enum.GetValues<T>();
}

/// <summary>JSON options for files Pinpoint stores (meta.json, settings), compatible with the macOS app's format.</summary>
public static class StoreJson
{
    public static readonly JsonSerializerOptions Options = Make(indented: true);
    public static readonly JsonSerializerOptions Compact = Make(indented: false);

    private static JsonSerializerOptions Make(bool indented)
    {
        var o = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            WriteIndented = indented,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        o.Converters.Add(new UpperGuidConverter());
        o.Converters.Add(new IsoDateConverter());
        return o;
    }
}

internal sealed class UpperGuidConverter : JsonConverter<Guid>
{
    public override Guid Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        Guid.Parse(reader.GetString() ?? throw new JsonException("Missing id"));

    public override void Write(Utf8JsonWriter writer, Guid value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString("D").ToUpperInvariant());
}

/// <summary>ISO 8601 in UTC without fractional seconds, like Swift's .iso8601 strategy.</summary>
internal sealed class IsoDateConverter : JsonConverter<DateTime>
{
    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        DateTime.Parse(reader.GetString() ?? throw new JsonException("Missing date"), CultureInfo.InvariantCulture,
                       DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);

    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
}

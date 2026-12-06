using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Regions.Store;

/// <summary>
/// Step 9f: reads every <c>SortedDictionary&lt;string, T&gt;</c> back with ordinal keys, as the model creates them.
/// Without it System.Text.Json makes a new dictionary with the culture's string order, so after a file is read back the
/// model visited cities, groups and industries in another order (mixed-case ids such as "Bay" and "acre" sort
/// differently), added numbers in another order and gave results that differed in the last bits, and on another machine
/// (another culture) could differ again. Writes exactly what the default converter writes.
/// </summary>
public sealed class OrdinalSortedDictionaryConverter : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) =>
        typeToConvert.IsGenericType && typeToConvert.GetGenericTypeDefinition() == typeof(SortedDictionary<,>)
        && typeToConvert.GetGenericArguments()[0] == typeof(string);

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(typeof(Inner<>).MakeGenericType(typeToConvert.GetGenericArguments()[1]))!;

    private sealed class Inner<TValue> : JsonConverter<SortedDictionary<string, TValue>>
    {
        public override SortedDictionary<string, TValue> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException($"expected an object, got {reader.TokenType}");
            var result = new SortedDictionary<string, TValue>(StringComparer.Ordinal);
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject) return result;
                if (reader.TokenType != JsonTokenType.PropertyName) throw new JsonException($"expected a name, got {reader.TokenType}");
                var key = reader.GetString()!;
                if (!reader.Read()) break;
                result[key] = JsonSerializer.Deserialize<TValue>(ref reader, options)!;
            }
            throw new JsonException("the object is not closed");
        }

        public override void Write(Utf8JsonWriter writer, SortedDictionary<string, TValue> value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            foreach (var kv in value)
            {
                writer.WritePropertyName(kv.Key);
                JsonSerializer.Serialize(writer, kv.Value, options);
            }
            writer.WriteEndObject();
        }
    }
}

/// <summary>
/// Step 9f: what a file read from the region folder must hold besides valid JSON. A field the model never leaves empty
/// but that a damaged or hand-edited file sets to null (a list, a block of settings, a city's people) is reported with
/// its path, instead of the model failing later with a NullReferenceException somewhere else. A field that is missing
/// altogether gets its default (older files load), and fields that may be null (marked nullable in the model) may be.
/// </summary>
public static class RegionJsonCheck
{
    // NullabilityInfoContext is not thread-safe: one per check.

    /// <summary>Every null where the model needs a value, as "path: missing (null)".</summary>
    public static List<string> Nulls(object? value, string root = "")
    {
        var problems = new List<string>();
        if (value == null) problems.Add($"{(root.Length > 0 ? root : "document")}: missing (null)");
        else Walk(value, root, problems, 0, new NullabilityInfoContext());
        return problems;
    }

    private static bool IsModelType(Type t) => t.Namespace?.StartsWith("Regions.", StringComparison.Ordinal) == true && t.IsClass;

    private static void Walk(object obj, string path, List<string> problems, int depth, NullabilityInfoContext nullability)
    {
        if (depth > 32 || problems.Count > 20) return;
        var type = obj.GetType();
        if (obj is IDictionary dict)
        {
            // Values in the model's dictionaries and lists are never meant to be null.
            foreach (DictionaryEntry e in dict) Item(e.Value, $"{path}[{e.Key}]", nullable: false);
            return;
        }
        if (obj is IList list && obj is not string)
        {
            for (var i = 0; i < list.Count; i++) Item(list[i], $"{path}[{i}]", nullable: false);
            return;
        }
        if (!IsModelType(type)) return;
        foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!p.CanRead || !p.CanWrite || p.GetIndexParameters().Length > 0) continue;
            var name = (path.Length > 0 ? path + "." : "") + char.ToLowerInvariant(p.Name[0]) + p.Name.Substring(1);
            var v = p.GetValue(obj);
            if (v == null)
            {
                if (!p.PropertyType.IsValueType && nullability.Create(p).ReadState == NullabilityState.NotNull) problems.Add($"{name}: missing (null)");
                continue;
            }
            if (v is string || p.PropertyType.IsValueType) continue;
            Walk(v, name, problems, depth + 1, nullability);
        }

        void Item(object? v, string at, bool nullable)
        {
            if (v == null) { if (!nullable) problems.Add($"{at}: missing (null)"); return; }
            if (v is string || v.GetType().IsValueType) return;
            Walk(v, at, problems, depth + 1, nullability);
        }
    }

}

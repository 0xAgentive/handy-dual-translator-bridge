using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HandyLocalChromeTranslatorBridge.Acceptance;

internal static class BoundJsonSchemaValidator
{
    private static readonly TimeSpan PatternTimeout = TimeSpan.FromSeconds(1);

    public static void Validate(byte[] instanceBytes, string schemaPath, string context)
    {
        try
        {
            using var instance = JsonDocument.Parse(instanceBytes);
            using var schema = JsonDocument.Parse(File.ReadAllBytes(schemaPath));
            Validate(instance.RootElement, schema.RootElement, schema.RootElement, "$", context);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{context} failed its bound JSON Schema.", ex);
        }
    }

    private static void Validate(
        JsonElement instance,
        JsonElement schema,
        JsonElement root,
        string path,
        string context)
    {
        if (schema.ValueKind is JsonValueKind.True)
        {
            return;
        }
        if (schema.ValueKind is JsonValueKind.False)
        {
            Fail(context, path, "is rejected by the schema");
        }
        if (schema.ValueKind != JsonValueKind.Object)
        {
            Fail(context, path, "has a non-object schema");
        }
        if (schema.TryGetProperty("$ref", out var reference))
        {
            if (reference.ValueKind != JsonValueKind.String)
            {
                Fail(context, path, "has a non-string schema reference");
            }
            Validate(instance, ResolveReference(root, reference.GetString()!), root, path, context);
            return;
        }

        if (schema.TryGetProperty("type", out var type) && !MatchesType(instance, type))
        {
            Fail(context, path, "has the wrong JSON type");
        }
        if (schema.TryGetProperty("const", out var constant) && !Equivalent(instance, constant))
        {
            Fail(context, path, "does not match the schema constant");
        }
        if (schema.TryGetProperty("enum", out var enumeration) &&
            !enumeration.EnumerateArray().Any(value => Equivalent(instance, value)))
        {
            Fail(context, path, "is outside the schema enumeration");
        }

        switch (instance.ValueKind)
        {
            case JsonValueKind.Object:
                ValidateObject(instance, schema, root, path, context);
                break;
            case JsonValueKind.Array:
                ValidateArray(instance, schema, root, path, context);
                break;
            case JsonValueKind.String:
                ValidateString(instance.GetString()!, schema, path, context);
                break;
            case JsonValueKind.Number:
                ValidateNumber(instance, schema, path, context);
                break;
        }
    }

    private static void ValidateObject(
        JsonElement instance,
        JsonElement schema,
        JsonElement root,
        string path,
        string context)
    {
        if (schema.TryGetProperty("required", out var required))
        {
            foreach (var item in required.EnumerateArray())
            {
                var name = item.GetString() ?? string.Empty;
                if (!instance.TryGetProperty(name, out _))
                {
                    Fail(context, path, $"is missing required property '{name}'");
                }
            }
        }

        var hasProperties = schema.TryGetProperty("properties", out var properties);
        var hasAdditional = schema.TryGetProperty("additionalProperties", out var additional);
        foreach (var property in instance.EnumerateObject())
        {
            if (hasProperties && properties.TryGetProperty(property.Name, out var propertySchema))
            {
                Validate(property.Value, propertySchema, root, $"{path}.{property.Name}", context);
                continue;
            }
            if (hasAdditional && additional.ValueKind == JsonValueKind.False)
            {
                Fail(context, path, $"contains unknown property '{property.Name}'");
            }
            if (hasAdditional && additional.ValueKind == JsonValueKind.Object)
            {
                Validate(property.Value, additional, root, $"{path}.{property.Name}", context);
            }
        }
    }

    private static void ValidateArray(
        JsonElement instance,
        JsonElement schema,
        JsonElement root,
        string path,
        string context)
    {
        var length = instance.GetArrayLength();
        if (schema.TryGetProperty("minItems", out var minimum) && length < minimum.GetInt32())
        {
            Fail(context, path, "contains too few items");
        }
        if (schema.TryGetProperty("maxItems", out var maximum) && length > maximum.GetInt32())
        {
            Fail(context, path, "contains too many items");
        }
        if (schema.TryGetProperty("uniqueItems", out var unique) && unique.ValueKind == JsonValueKind.True)
        {
            var nodes = instance.EnumerateArray().Select(item => JsonNode.Parse(item.GetRawText())).ToArray();
            for (var left = 0; left < nodes.Length; left++)
            {
                for (var right = left + 1; right < nodes.Length; right++)
                {
                    if (JsonNode.DeepEquals(nodes[left], nodes[right]))
                    {
                        Fail(context, path, "contains duplicate items");
                    }
                }
            }
        }
        if (!schema.TryGetProperty("items", out var itemSchema))
        {
            return;
        }
        var index = 0;
        foreach (var item in instance.EnumerateArray())
        {
            Validate(item, itemSchema, root, $"{path}[{index}]", context);
            index++;
        }
    }

    private static void ValidateString(string value, JsonElement schema, string path, string context)
    {
        var length = value.EnumerateRunes().Count();
        if (schema.TryGetProperty("minLength", out var minimum) && length < minimum.GetInt32())
        {
            Fail(context, path, "is shorter than allowed");
        }
        if (schema.TryGetProperty("maxLength", out var maximum) && length > maximum.GetInt32())
        {
            Fail(context, path, "is longer than allowed");
        }
        if (schema.TryGetProperty("pattern", out var pattern) &&
            !Regex.IsMatch(value, pattern.GetString()!, RegexOptions.CultureInvariant, PatternTimeout))
        {
            Fail(context, path, "does not match the required pattern");
        }
        if (!schema.TryGetProperty("format", out var format))
        {
            return;
        }
        var valid = format.GetString() switch
        {
            "date-time" => DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeUniversal, out _),
            "uuid" => Guid.TryParseExact(value, "D", out _),
            _ => false
        };
        if (!valid)
        {
            Fail(context, path, "does not match the required format");
        }
    }

    private static void ValidateNumber(JsonElement instance, JsonElement schema, string path, string context)
    {
        if (!instance.TryGetDecimal(out var value))
        {
            Fail(context, path, "is not a bounded decimal number");
        }
        if (schema.TryGetProperty("minimum", out var minimum) && value < minimum.GetDecimal())
        {
            Fail(context, path, "is below the minimum");
        }
        if (schema.TryGetProperty("maximum", out var maximum) && value > maximum.GetDecimal())
        {
            Fail(context, path, "is above the maximum");
        }
    }

    private static bool MatchesType(JsonElement instance, JsonElement type) => type.ValueKind switch
    {
        JsonValueKind.String => MatchesType(instance, type.GetString()!),
        JsonValueKind.Array => type.EnumerateArray().Any(item => MatchesType(instance, item.GetString()!)),
        _ => false
    };

    private static bool MatchesType(JsonElement instance, string type) => type switch
    {
        "object" => instance.ValueKind == JsonValueKind.Object,
        "array" => instance.ValueKind == JsonValueKind.Array,
        "string" => instance.ValueKind == JsonValueKind.String,
        "boolean" => instance.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "integer" => instance.ValueKind == JsonValueKind.Number && instance.TryGetInt64(out _),
        "number" => instance.ValueKind == JsonValueKind.Number,
        "null" => instance.ValueKind == JsonValueKind.Null,
        _ => false
    };

    private static JsonElement ResolveReference(JsonElement root, string reference)
    {
        if (!reference.StartsWith("#/", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Only local JSON Schema references are permitted.");
        }
        var current = root;
        foreach (var encoded in reference[2..].Split('/'))
        {
            var token = encoded.Replace("~1", "/", StringComparison.Ordinal)
                .Replace("~0", "~", StringComparison.Ordinal);
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(token, out current))
            {
                throw new InvalidDataException("Bound JSON Schema contains an unresolved reference.");
            }
        }
        return current;
    }

    private static bool Equivalent(JsonElement left, JsonElement right) =>
        JsonNode.DeepEquals(JsonNode.Parse(left.GetRawText()), JsonNode.Parse(right.GetRawText()));

    private static void Fail(string context, string path, string reason) =>
        throw new InvalidDataException($"{context} failed its bound JSON Schema at {path}: {reason}.");
}

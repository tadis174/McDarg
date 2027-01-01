using System.Text.Encodings.Web;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McDarg;

/// <summary>
/// Checks each call's arguments against the tool's own input schema before the MCP library binds
/// them. Left to itself, the library drops an argument the tool does not take without a word, so
/// that a change the model believes made is not, and answers a value it cannot bind with no more
/// than that an error occurred invoking the tool. Here every fault of a call comes back at once as
/// a refusal that names the parameter and what it takes. A failure inside a tool comes back as a
/// refusal with its message as well, and goes into the log.
/// </summary>
internal static class ArgumentCheck
{
    // The most characters of a refused value that a refusal repeats.
    const int EchoLength = 40;

    static readonly JsonWriterOptions EchoOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static McpRequestFilter<CallToolRequestParams, CallToolResult> Filter(ServerLog log) => next => async (context, cancellation) =>
    {
        if (context.MatchedPrimitive is McpServerTool tool && context.Params is { } call)
        {
            var arguments = call.Arguments is null
                ? new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                : new Dictionary<string, JsonElement>(call.Arguments, StringComparer.Ordinal);
            // A model that calls search without having loaded what it takes guesses query, the name
            // many search tools use, so search takes it as words; its description names words alone.
            if (tool.ProtocolTool.Name == "search" && !arguments.ContainsKey("words") && arguments.Remove("query", out var query))
                arguments["words"] = query;
            var problems = new List<string>();
            CheckFields(tool.ProtocolTool.InputSchema, arguments, null, tool.ProtocolTool.Name, problems);
            if (problems.Count > 0)
                return Tools.Refuse(string.Join(" ", problems));
            // A null for a parameter that is not required is taken out, so that its default applies.
            call.Arguments = arguments;
        }
        try
        {
            return await next(context, cancellation);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.Write($"The tool {context.Params?.Name} failed: {e}");
            return Tools.Refuse($"McDarg failed on this call: {e.Message}");
        }
    };

    /// <summary>Checks the fields of a group against its schema: names it does not take, missing required ones and each value.</summary>
    static void CheckFields(JsonElement schema, Dictionary<string, JsonElement> fields, string? group, string tool, List<string> problems)
    {
        if (schema.ValueKind != JsonValueKind.Object || !schema.TryGetProperty("properties", out var properties) || properties.ValueKind != JsonValueKind.Object)
            return;
        var names = properties.EnumerateObject().Select(property => property.Name).ToList();
        var required = schema.TryGetProperty("required", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Select(name => name.GetString()).ToHashSet(StringComparer.Ordinal)
            : [];
        foreach (string name in fields.Keys.Where(name => !names.Contains(name, StringComparer.Ordinal)).ToList())
        {
            problems.Add(group is null
                ? $"{name} is no parameter of {tool}, which takes {Join(names, "and")}."
                : $"{group} holds {name}, which it does not take; it takes {Join(names, "and")}.");
        }
        foreach (var property in properties.EnumerateObject())
        {
            string name = group is null ? property.Name : $"{group}.{property.Name}";
            if (!fields.TryGetValue(property.Name, out var value) || value.ValueKind == JsonValueKind.Null)
            {
                if (required.Contains(property.Name))
                    problems.Add(group is null ? $"{name} is missing, which {tool} requires." : $"{name} is missing.");
                else
                    fields.Remove(property.Name);
                continue;
            }
            CheckValue(property.Value, value, name, tool, problems);
        }
    }

    static void CheckValue(JsonElement schema, JsonElement value, string name, string tool, List<string> problems)
    {
        switch (TypeOf(schema))
        {
            case "string":
                if (value.ValueKind != JsonValueKind.String)
                    problems.Add($"{name} is {Echo(value)}, where text belongs.");
                else if (Listed(schema) is { } listed && !listed.Contains(value.GetString(), StringComparer.Ordinal))
                    problems.Add($"{name} is {value.GetString()}, where {Join(listed, "or")} belongs.");
                break;
            case "integer":
                if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out _))
                    problems.Add($"{name} is {Echo(value)}, where a whole number belongs.");
                break;
            case "boolean":
                if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    problems.Add($"{name} is {Echo(value)}, where true or false belongs.");
                break;
            case "array":
                if (value.ValueKind != JsonValueKind.Array)
                {
                    problems.Add($"{name} is {Echo(value)}, where a list belongs.");
                    break;
                }
                if (schema.TryGetProperty("items", out var items))
                {
                    int index = 0;
                    foreach (var item in value.EnumerateArray())
                        CheckValue(items, item, $"{name}[{++index}]", tool, problems);
                }
                break;
            case "object":
                if (value.ValueKind != JsonValueKind.Object)
                {
                    problems.Add($"{name} is {Echo(value)}, where a group of fields belongs.");
                    break;
                }
                CheckFields(schema, value.EnumerateObject().ToDictionary(field => field.Name, field => field.Value, StringComparer.Ordinal), name, tool, problems);
                break;
        }
    }

    /// <summary>The one type a schema declares beside null, or null where it declares none or several.</summary>
    static string? TypeOf(JsonElement schema)
    {
        if (schema.ValueKind != JsonValueKind.Object || !schema.TryGetProperty("type", out var type))
            return null;
        if (type.ValueKind == JsonValueKind.String)
            return type.GetString();
        if (type.ValueKind != JsonValueKind.Array)
            return null;
        var declared = type.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String && !item.ValueEquals("null")).ToList();
        return declared.Count == 1 ? declared[0].GetString() : null;
    }

    static List<string?>? Listed(JsonElement schema) =>
        schema.TryGetProperty("enum", out var values) && values.ValueKind == JsonValueKind.Array
            ? values.EnumerateArray().Where(value => value.ValueKind == JsonValueKind.String).Select(value => value.GetString()).ToList()
            : null;

    static string Join(IReadOnlyList<string?> names, string last) => names.Count switch
    {
        0 => "nothing",
        1 => names[0]!,
        _ => $"{string.Join(", ", names.Take(names.Count - 1))} {last} {names[^1]}",
    };

    /// <summary>A refused value as the client wrote it, cut where it is long.</summary>
    static string Echo(JsonElement value)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, EchoOptions))
            value.WriteTo(writer);
        string text = System.Text.Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
        return text.Length <= EchoLength ? text : text[..EchoLength] + "…";
    }
}

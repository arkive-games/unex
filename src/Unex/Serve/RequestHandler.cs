using System.Text.Json;
using System.Text.Json.Nodes;

namespace Unex.Serve;

/// <summary>
/// JSON-lines envelope: parse the request, dispatch to the executor, wrap result or error.
/// Never throws, and never emits a newline inside a response - the protocol is one line in,
/// one line out.
/// </summary>
public sealed class RequestHandler(Func<string, string?, JsonNode?, JsonNode?> execute)
{
    static readonly JsonSerializerOptions Compact = new() { WriteIndented = false };

    public string Handle(string requestLine)
    {
        JsonNode? id = null;
        try
        {
            JsonNode? request;
            try { request = JsonNode.Parse(requestLine); }
            catch (JsonException e) { throw new UnexException($"Invalid JSON request: {e.Message}"); }

            id = request?["id"]?.DeepClone();
            var cmd = request?["cmd"]?.GetValue<string>()
                ?? throw new UnexException("Request is missing 'cmd'.");
            var profile = request?["profile"]?.GetValue<string>();
            var result = execute(cmd, profile, request?["args"]);
            return new JsonObject { ["id"] = id, ["ok"] = true, ["result"] = result }
                .ToJsonString(Compact);
        }
        catch (Exception e)
        {
            var message = e is UnexException ? e.Message : e.ToString().ReplaceLineEndings(" | ");
            return new JsonObject { ["id"] = id?.DeepClone(), ["ok"] = false, ["error"] = message }
                .ToJsonString(Compact);
        }
    }
}

using System.Text.Json.Nodes;
using Unex.Serve;
using Xunit;

namespace Unex.Tests;

public class RequestHandlerTests
{
    static RequestHandler Echo() => new((cmd, profile, args) => new JsonObject
    {
        ["cmd"] = cmd,
        ["profile"] = profile,
        ["arg"] = args?["x"]?.GetValue<string>(),
    });

    [Fact]
    public void Successful_request_echoes_the_id_and_wraps_the_result()
    {
        var response = JsonNode.Parse(Echo().Handle(
            """{"id":7,"cmd":"list","profile":"vrising","args":{"x":"bundles"}}"""))!;

        Assert.Equal(7, response["id"]!.GetValue<int>());
        Assert.True(response["ok"]!.GetValue<bool>());
        Assert.Equal("list", response["result"]!["cmd"]!.GetValue<string>());
        Assert.Equal("vrising", response["result"]!["profile"]!.GetValue<string>());
        Assert.Equal("bundles", response["result"]!["arg"]!.GetValue<string>());
    }

    [Fact]
    public void Invalid_json_produces_an_error_envelope_not_an_exception()
    {
        var response = JsonNode.Parse(Echo().Handle("{not json"))!;
        Assert.False(response["ok"]!.GetValue<bool>());
        Assert.Contains("Invalid JSON", response["error"]!.GetValue<string>());
    }

    [Fact]
    public void Missing_cmd_is_reported_with_the_id_preserved()
    {
        var response = JsonNode.Parse(Echo().Handle("""{"id":3}"""))!;
        Assert.Equal(3, response["id"]!.GetValue<int>());
        Assert.False(response["ok"]!.GetValue<bool>());
        Assert.Contains("cmd", response["error"]!.GetValue<string>());
    }

    [Fact]
    public void An_executor_exception_becomes_an_error_envelope()
    {
        var handler = new RequestHandler((_, _, _) => throw new UnexException("boom"));
        var response = JsonNode.Parse(handler.Handle("""{"id":1,"cmd":"list"}"""))!;
        Assert.False(response["ok"]!.GetValue<bool>());
        Assert.Equal("boom", response["error"]!.GetValue<string>());
    }

    [Fact]
    public void Responses_are_single_line_so_the_protocol_stays_line_delimited()
    {
        var handler = new RequestHandler((_, _, _) => throw new Exception("multi\nline\ntrace"));
        var line = handler.Handle("""{"id":1,"cmd":"list"}""");
        Assert.DoesNotContain('\n', line);
    }
}

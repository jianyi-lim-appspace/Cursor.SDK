using System.Text.Json;
using Cursor.SDK.Acp;
using Xunit;

namespace Cursor.SDK.Tests;

/// <summary>
/// ACP <c>session/new</c> may include <c>"name": null</c> or omit <c>name</c>. For a plain
/// <c>public string Name { get; set; } = "";</c>, System.Text.Json still assigns
/// <see langword="null"/> when the JSON value is null (initializer does not apply). The SDK
/// normalizes on <see cref="SessionModel"/> and when building <see cref="ModelInfo"/>.
/// </summary>
public class SessionModelJsonTests
{
    [Fact]
    public void Deserialize_SessionNewResult_NameNullInJson_ReadsAsEmptyString()
    {
        const string json = """
            {
              "sessionId": "s1",
              "models": {
                "currentModelId": "m1",
                "availableModels": [
                  { "modelId": "gpt-4", "name": null }
                ]
              }
            }
            """;

        var result = JsonSerializer.Deserialize<SessionNewResult>(json, AcpTransport.JsonOptions);

        Assert.NotNull(result?.Models?.AvailableModels);
        var m = result!.Models!.AvailableModels![0];
        Assert.Equal("gpt-4", m.ModelId);
        Assert.Equal(string.Empty, m.Name);
    }

    [Fact]
    public void Deserialize_SessionNewResult_NameMissing_UsesEmptyDefault()
    {
        const string json = """
            {
              "sessionId": "s1",
              "models": {
                "currentModelId": "m1",
                "availableModels": [
                  { "modelId": "gpt-4" }
                ]
              }
            }
            """;

        var result = JsonSerializer.Deserialize<SessionNewResult>(json, AcpTransport.JsonOptions);

        Assert.NotNull(result?.Models?.AvailableModels);
        var m = result!.Models!.AvailableModels![0];
        Assert.Equal("gpt-4", m.ModelId);
        Assert.Equal(string.Empty, m.Name);
    }

    [Fact]
    public void ModelInfo_FromParts_NullName_FallsBackToId()
    {
        var info = ModelInfo.FromParts("gpt-4", null);
        Assert.Equal("gpt-4", info.Id);
        Assert.Equal("gpt-4", info.Name);
    }
}

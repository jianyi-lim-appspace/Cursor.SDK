using Cursor.SDK.Protocol;
using Xunit;

namespace Cursor.SDK.Tests;

public class ProcessManagerTests
{
    [Fact]
    public void ParseModels_EmptyDisplayNameAfterDash_UsesIdAsName()
    {
        // After per-line trim, "id - " becomes "id -", so parsing must still recognize it.
        var raw = """
            Available models

            my-model-id -
            """;

        var models = ProcessManager.ParseModels(raw);

        Assert.Single(models);
        Assert.Equal("my-model-id", models[0].Id);
        Assert.Equal("my-model-id", models[0].Name);
    }
}

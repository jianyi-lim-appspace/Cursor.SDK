using Cursor.SDK.Protocol;
using Xunit;

namespace Cursor.SDK.Tests;

/// <summary>
/// Tests ProcessManager path resolution and argument building.
/// </summary>
public class ProcessManagerTests
{
    [Fact]
    public void ResolveCliPath_UsesOptionIfSet()
    {
        var options = new CursorClientOptions
        {
            CliPath = "/custom/path/agent"
        };

        var resolved = ProcessManager.ResolveCliPath(options);

        Assert.Equal("/custom/path/agent", resolved);
    }

    [Fact]
    public void ResolveCliPath_FallsBackToEnvironmentVariable()
    {
        System.Environment.SetEnvironmentVariable("CURSOR_AGENT_PATH", "/env/path/agent");
        try
        {
            var options = new CursorClientOptions();
            var resolved = ProcessManager.ResolveCliPath(options);
            Assert.Equal("/env/path/agent", resolved);
        }
        finally
        {
            System.Environment.SetEnvironmentVariable("CURSOR_AGENT_PATH", null);
        }
    }

    [Fact]
    public void ResolveCliPath_OptionTakesPrecedenceOverEnvironmentVariable()
    {
        System.Environment.SetEnvironmentVariable("CURSOR_AGENT_PATH", "/env/path/agent");
        try
        {
            var options = new CursorClientOptions
            {
                CliPath = "/custom/path/agent"
            };
            var resolved = ProcessManager.ResolveCliPath(options);
            Assert.Equal("/custom/path/agent", resolved);
        }
        finally
        {
            System.Environment.SetEnvironmentVariable("CURSOR_AGENT_PATH", null);
        }
    }

    [Fact]
    public void ResolveCliPath_FallsBackToBinaryNameWhenNothingSet()
    {
        // With no CliPath and no env var and no default path present,
        // should fall back to the binary name "agent" (resolved from PATH at runtime).
        System.Environment.SetEnvironmentVariable("CURSOR_AGENT_PATH", null);
        var options = new CursorClientOptions();

        var resolved = ProcessManager.ResolveCliPath(options);

        // Either the binary name or a path to an existing agent binary
        Assert.False(string.IsNullOrEmpty(resolved));
        Assert.DoesNotContain("cli.js", resolved); // must not be the old Node.js CLI
    }

    // ── BuildArguments ────────────────────────────────────────────────────────

    [Fact]
    public void BuildArguments_ContainsRequiredFlags()
    {
        var config = new SessionConfig { OnPermissionRequest = PermissionHandler.ApproveAll };
        var args = ProcessManager.BuildArguments("Hello", config, "session-abc", approveAll: false);

        Assert.Contains("--output-format", args);
        Assert.Contains("stream-json", args);
        Assert.Contains("--trust", args);
        Assert.Contains("--resume", args);
        Assert.Contains("session-abc", args);
        Assert.Contains("--stream-partial-output", args);
        // Prompt is the last argument
        Assert.Equal("Hello", args[^1]);
    }

    [Fact]
    public void BuildArguments_WithApproveAll_IncludesForceFlag()
    {
        var config = new SessionConfig { OnPermissionRequest = PermissionHandler.ApproveAll };
        var args = ProcessManager.BuildArguments("test", config, "sid", approveAll: true);

        Assert.Contains("--force", args);
    }

    [Fact]
    public void BuildArguments_WithoutApproveAll_OmitsForceFlag()
    {
        var config = new SessionConfig { OnPermissionRequest = PermissionHandler.ApproveAll };
        var args = ProcessManager.BuildArguments("test", config, "sid", approveAll: false);

        Assert.DoesNotContain("--force", args);
    }

    [Fact]
    public void BuildArguments_WithModel_IncludesModelFlag()
    {
        var config = new SessionConfig
        {
            OnPermissionRequest = PermissionHandler.ApproveAll,
            Model = "composer-2-fast"
        };
        var args = ProcessManager.BuildArguments("test", config, "sid", approveAll: false);

        Assert.Contains("--model", args);
        Assert.Contains("composer-2-fast", args);
    }

    [Fact]
    public void BuildArguments_WithoutModel_OmitsModelFlag()
    {
        var config = new SessionConfig { OnPermissionRequest = PermissionHandler.ApproveAll };
        var args = ProcessManager.BuildArguments("test", config, "sid", approveAll: false);

        Assert.DoesNotContain("--model", args);
    }

    [Fact]
    public void BuildArguments_DoesNotIncludeLegacyClaudeCodeFlags()
    {
        var config = new SessionConfig { OnPermissionRequest = PermissionHandler.ApproveAll };
        var args = ProcessManager.BuildArguments("test", config, "sid", approveAll: false);

        Assert.DoesNotContain("--continue", args);
        Assert.DoesNotContain("--session-id", args);
        Assert.DoesNotContain("--dangerously-skip-permissions", args);
        Assert.DoesNotContain("--input-format", args);
        Assert.DoesNotContain("--print", args);
    }

    [Fact]
    public void BuildArguments_PromptIsLastArgument()
    {
        var config = new SessionConfig { OnPermissionRequest = PermissionHandler.ApproveAll };
        var prompt = "What is 2+2?";
        var args = ProcessManager.BuildArguments(prompt, config, "sid", approveAll: false);

        Assert.Equal(prompt, args[^1]);
    }
}

using System.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class DetailsPanelRenderTests
{
    [TestMethod]
    public async Task McpAndSkillsPanelsNeverAppendDuplicateRowsDuringLoadFilterOrRefresh()
    {
        var target = new DirectoryInfo(AppContext.BaseDirectory);
        var configuration = target.Parent!.Name;
        var tests = target.Parent.Parent!.Parent!.Parent!.FullName;
        var assembly = Path.Combine(tests, "Parley.Desktop.McpPanelRegression", "bin", configuration, target.Name, "Parley.Desktop.McpPanelRegression.dll");
        Assert.IsTrue(File.Exists(assembly), "The headless MCP regression child was not built.");
        var root = Directory.CreateTempSubdirectory("parley-mcp-regression-");
        try
        {
            var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
            if (string.IsNullOrWhiteSpace(host))
            {
                var current = Environment.ProcessPath;
                host = string.Equals(Path.GetFileNameWithoutExtension(current), "dotnet", StringComparison.OrdinalIgnoreCase) ? current : "dotnet";
            }
            var start = new ProcessStartInfo(host!) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add(assembly);
            start.ArgumentList.Add(root.FullName);
            var home = Directory.CreateDirectory(Path.Combine(root.FullName, "home")).FullName;
            start.Environment["HOME"] = home;
            start.Environment["USERPROFILE"] = home;
            start.Environment["XDG_CONFIG_HOME"] = Path.Combine(home, "config");
            start.Environment["XDG_CACHE_HOME"] = Path.Combine(home, "cache");
            start.Environment["XDG_DATA_HOME"] = Path.Combine(home, "data");
            start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
            start.Environment["GIT_CONFIG_GLOBAL"] = Path.Combine(home, "gitconfig");
            start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
            using var child = Process.Start(start) ?? throw new InvalidOperationException("Could not start the headless regression child.");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            var output = child.StandardOutput.ReadToEndAsync(timeout.Token);
            var error = child.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await child.WaitForExitAsync(timeout.Token);
                var stdout = await output;
                var stderr = await error;
                Assert.AreEqual(0, child.ExitCode, stdout + stderr);
                StringAssert.Contains(stdout, "MCP and Skills panel regression passed.");
            }
            finally
            {
                if (!child.HasExited)
                {
                    child.Kill(entireProcessTree: true);
                    await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                }
            }
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}

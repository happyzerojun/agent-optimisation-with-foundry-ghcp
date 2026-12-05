using System.Diagnostics;
using ContosoTravel.Shared;
using Xunit;

namespace ContosoTravel.Tests.Scripts;

public sealed class UnsupportedStageTests
{
    [Theory]
    [InlineData("bash", "05-insights.sh", "")]
    [InlineData("pwsh", "05-insights.ps1", "")]
    [InlineData("bash", "08-model-router.sh", "")]
    [InlineData("pwsh", "08-model-router.ps1", "")]
    [InlineData("bash", "09-fine-tune.sh", "submit")]
    [InlineData("pwsh", "09-fine-tune.ps1", "submit")]
    [InlineData("bash", "11-promote.sh", "router")]
    [InlineData("pwsh", "11-promote.ps1", "router")]
    public async Task UnsupportedModelStagesStopBeforeCreatingEnvironmentState(string shell, string script, string arguments)
    {
        var repo = Directory.CreateTempSubdirectory("contoso-unsupported-stage-").FullName;
        try
        {
            var scripts = Path.Combine(repo, "scripts");
            Directory.CreateDirectory(scripts);
            foreach (var common in new[] { "_common.sh", "_common.ps1" })
            {
                File.Copy(Path.Combine(RepositoryPaths.FindRoot(), "scripts", common), Path.Combine(scripts, common));
            }
            File.Copy(Path.Combine(RepositoryPaths.FindRoot(), "scripts", script), Path.Combine(scripts, script));

            var (code, output) = await RunAsync(shell, repo, script, arguments);

            Assert.Equal(9, code);
            Assert.Contains("disabled", output, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("gpt-4o and gpt-4.1-mini", output, StringComparison.Ordinal);
            Assert.False(Directory.Exists(Path.Combine(repo, ".azure")), $"The blocked script created environment state.\n{output}");
        }
        finally
        {
            await DeleteFolderAsync(repo);
        }
    }

    private static async Task<(int Code, string Output)> RunAsync(string shell, string repo, string script, string arguments)
    {
        var start = new ProcessStartInfo(ScriptShells.Executable(shell))
        {
            WorkingDirectory = repo,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        if (shell == "bash")
        {
            start.ArgumentList.Add(Path.Combine("scripts", script));
            foreach (var argument in arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                start.ArgumentList.Add(argument);
            }
        }
        else
        {
            start.ArgumentList.Add("-NoProfile");
            start.ArgumentList.Add("-File");
            start.ArgumentList.Add(Path.Combine("scripts", script));
            foreach (var argument in arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                start.ArgumentList.Add(argument);
            }
        }

        using var process = Process.Start(start)!;
        var cancellationToken = TestContext.Current.CancellationToken;
        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        return (process.ExitCode, await stdout + await stderr);
    }

    private static async Task DeleteFolderAsync(string path)
    {
        for (var attempt = 1; attempt <= 20; attempt++)
        {
            try
            {
                Directory.Delete(path, recursive: true);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(250, CancellationToken.None);
            }
        }
    }
}

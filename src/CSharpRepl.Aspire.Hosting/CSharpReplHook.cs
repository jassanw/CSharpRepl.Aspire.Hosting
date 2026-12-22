using System.Diagnostics;

namespace Aspire.Hosting;

internal static class CSharpReplHook
{
    // Discovery parses this tool's output and loads its connector into the target process.
    private const string ToolPackage = "CSharpRepl@0.9.4";

    public static async Task<string> ResolveAsync(string? hookPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        hookPath ??= await DiscoverAsync(cancellationToken);

        if (!Path.IsPathFullyQualified(hookPath) || hookPath.Contains(Path.PathSeparator) ||
            !string.Equals(Path.GetFileName(hookPath), "CSharpRepl.InjectedHook.dll", StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(hookPath))
        {
            throw new InvalidOperationException(
                "Set CSharpRepl:HookPath to an absolute path to an existing CSharpRepl.InjectedHook.dll.");
        }

        return hookPath;
    }

    private static async Task<string> DiscoverAsync(CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo("dotnet")
        {
            ArgumentList =
            {
                "tool", "exec", ToolPackage, "--source", "https://api.nuget.org/v3/index.json",
                "--", "connect", "init", "--shell", "pwsh"
            },
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start dotnet to locate the CSharpRepl hook.");
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = process.StandardError.ReadToEndAsync(cancellationToken);

        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
            }

            throw;
        }

        var stdout = await output;
        var stderr = await error;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"CSharpRepl hook discovery failed with exit code {process.ExitCode}. " +
                $"Check dotnet tool exec or set CSharpRepl:HookPath. {stderr.Trim()}");
        }

        const string prefix = "$env:DOTNET_STARTUP_HOOKS = \"";
        using var reader = new StringReader(stdout);
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith(prefix, StringComparison.Ordinal) && line.Length > prefix.Length && line.EndsWith('"'))
            {
                return line[prefix.Length..^1];
            }
        }

        throw new InvalidOperationException(
            "CSharpRepl connect init did not return a startup hook. Set CSharpRepl:HookPath explicitly.");
    }
}

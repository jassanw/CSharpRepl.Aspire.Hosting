using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Aspire.Hosting.ApplicationModel;

namespace Aspire.Hosting;

internal static class CSharpReplHook
{
    private const string TargetHint =
        "Set CSharpRepl:TargetFramework or options.TargetFramework to net10.0 or net11.0 for the target process.";

    public static async Task<string> ResolveAsync(
        CSharpReplOptions options, IResource resource, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var hookPath = options.HookPath ?? await DiscoverAsync(options.TargetFramework, resource, cancellationToken);

        if (!Path.IsPathFullyQualified(hookPath) || hookPath.Contains(Path.PathSeparator) ||
            !string.Equals(Path.GetFileName(hookPath), "CSharpRepl.InjectedHook.dll", StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(hookPath))
        {
            throw new InvalidOperationException(
                "Set CSharpRepl:HookPath to an absolute path to an existing CSharpRepl.InjectedHook.dll.");
        }

        return hookPath;
    }

    internal static async Task<string> SelectToolAsync(
        string? targetFramework, string? projectPath, CancellationToken cancellationToken)
    {
        // Executables without project metadata retain the original .NET 11 default.
        targetFramework ??= projectPath is null ? "net11.0" : await EvaluateTargetAsync(projectPath, cancellationToken);

        var framework = Regex.Replace(targetFramework.Trim().ToLowerInvariant(), "-[a-z][a-z0-9.]*$", "");
        return framework switch
        {
            "net10.0" => "CSharpRepl@0.9.2",
            "net11.0" => "CSharpRepl@0.9.4",
            _ => throw new InvalidOperationException(
                $"Unsupported CSharpRepl target '{targetFramework}' for '{projectPath ?? "executable"}'. {TargetHint}")
        };
    }

    private static async Task<string> EvaluateTargetAsync(string projectPath, CancellationToken cancellationToken)
    {
        var failure = $"Could not determine the CSharpRepl target for '{projectPath}'. {TargetHint}";
        var stdout = await RunDotnetAsync(Path.GetDirectoryName(projectPath), failure, cancellationToken,
            "msbuild", projectPath, "-nologo", "-getProperty:TargetFramework,TargetFrameworks");

        try
        {
            using var result = JsonDocument.Parse(stdout);
            var properties = result.RootElement.GetProperty("Properties");
            var targets = properties.GetProperty("TargetFrameworks").GetString()!
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (targets.Length > 1)
            {
                throw new InvalidOperationException(
                    $"Project '{projectPath}' targets multiple frameworks ({string.Join(", ", targets)}). {TargetHint}");
            }

            return targets.SingleOrDefault() ?? properties.GetProperty("TargetFramework").GetString()!;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException)
        {
            throw new InvalidOperationException(failure, ex);
        }
    }

    private static async Task<string> DiscoverAsync(
        string? targetFramework, IResource resource, CancellationToken cancellationToken)
    {
        var projectPath = resource.Annotations.OfType<IProjectMetadata>().SingleOrDefault()?.ProjectPath;
        var tool = await SelectToolAsync(targetFramework, projectPath, cancellationToken);
        var stdout = await RunDotnetAsync(Path.GetDirectoryName(projectPath),
            $"CSharpRepl hook discovery failed for {tool}. Check dotnet tool exec or set CSharpRepl:HookPath.",
            cancellationToken, "tool", "exec", tool, "--source", "https://api.nuget.org/v3/index.json",
            "--", "connect", "init", "--shell", "pwsh");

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

    private static async Task<string> RunDotnetAsync(
        string? directory, string failure, CancellationToken cancellationToken, params string[] arguments)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var startInfo = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = directory ?? Environment.CurrentDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        try
        {
            process.Start();
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException($"{failure} Could not start dotnet. {ex.Message}", ex);
        }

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
                $"{failure} dotnet {arguments[0]} exited with code {process.ExitCode}. {stderr.Trim()} {stdout.Trim()}".TrimEnd());
        }

        return stdout;
    }
}

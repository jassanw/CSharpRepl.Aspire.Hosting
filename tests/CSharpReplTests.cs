using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CSharpRepl.Aspire.Hosting.Tests;

public sealed class CSharpReplTests
{
    private const string Hooks = "DOTNET_STARTUP_HOOKS";
    private const string Assemblies = "ASPNETCORE_HOSTINGSTARTUPASSEMBLIES";

    [Theory]
    [InlineData("Development", false, false)]
    [InlineData("Production", true, false)]
    [InlineData("Local", true, true)]
    public async Task InactiveRunsNeverResolveOrInjectTheHook(string environment, bool enable, bool publish)
    {
        // Arrange
        List<string> args = ["--environment", environment];
        if (publish)
        {
            args.AddRange(["--publisher", "manifest"]);
        }

        var builder = DistributedApplication.CreateBuilder(args.ToArray());
        builder.Configuration["CSharpRepl:HookPath"] = "invalid";
        if (enable)
        {
            builder.Configuration["CSharpRepl:Enabled"] = "true";
        }

        // Act
        var app = builder.AddExecutable("web", "dotnet", ".").WithCSharpRepl();
        await PublishBeforeStartAsync(builder);
        var variables = await EnvironmentForAsync(app);

        // Assert
        Assert.DoesNotContain(Hooks, variables.Keys);
        Assert.DoesNotContain(Assemblies, variables.Keys);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyTheSelectedResourceGetsTheHookWhenCallbacksAreCopied(bool toolFirst)
    {
        // Arrange
        var builder = DistributedApplication.CreateBuilder(["--environment", "Local"]);
        builder.Configuration["CSharpRepl:Enabled"] = "true";
        using var directory = new TemporaryHook();
        builder.Configuration["CSharpRepl:HookPath"] = directory.Path;
        var app = builder.AddExecutable("web", "dotnet", ".")
            .WithEnvironment(Hooks, "ExistingHook")
            .WithEnvironment(Assemblies, "ExistingAssembly")
            .WithCSharpRepl()
            .WithCSharpRepl();
        var tool = builder.AddExecutable("migration", "dotnet", ".");
        foreach (var callback in app.Resource.Annotations.OfType<EnvironmentCallbackAnnotation>())
        {
            tool.Resource.Annotations.Add(callback);
        }

        // Act
        await PublishBeforeStartAsync(builder);
        var first = await EnvironmentForAsync(toolFirst ? tool : app);
        var second = await EnvironmentForAsync(toolFirst ? app : tool);

        var (selected, inherited) = toolFirst ? (second, first) : (first, second);

        // Assert
        Assert.Equal($"ExistingHook{System.IO.Path.PathSeparator}{directory.Path}", selected[Hooks]);
        Assert.Equal("ExistingAssembly;CSharpRepl.InjectedHook", selected[Assemblies]);
        Assert.Equal("ExistingHook", inherited[Hooks]);
        Assert.Equal("ExistingAssembly", inherited[Assemblies]);
    }

    [Fact]
    public async Task ExplicitPathRejectsAnAdditionalStartupHook()
    {
        // Arrange
        using var directory = new TemporaryHook();
        var builder = DistributedApplication.CreateBuilder(["--environment", "Development"]);
        var app = builder.AddExecutable("web", "dotnet", ".").WithCSharpRepl(options =>
        {
            options.Enabled = true;
            options.HookPath = directory.Path + System.IO.Path.PathSeparator + directory.Path;
        });

        // Act
        await PublishBeforeStartAsync(builder);
        var error = await Record.ExceptionAsync(() => EnvironmentForAsync(app));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    private static async Task PublishBeforeStartAsync(IDistributedApplicationBuilder builder)
    {
        // The startup event validates DCP paths even though these tests never start a process.
        builder.Configuration["DcpPublisher:CliPath"] = Environment.ProcessPath;
        builder.Configuration["DcpPublisher:DashboardPath"] = Environment.ProcessPath;
        await using var services = builder.Services.BuildServiceProvider();
        var model = new DistributedApplicationModel(builder.Resources.ToList());
        await builder.Eventing.PublishAsync(new BeforeStartEvent(services, model), TestContext.Current.CancellationToken);
    }

    private static async Task<Dictionary<string, string>> EnvironmentForAsync(IResourceBuilder<ExecutableResource> app)
    {
        var result = await ExecutionConfigurationBuilder.Create(app.Resource)
            .WithEnvironmentVariablesConfig()
            .BuildAsync(app.ApplicationBuilder.ExecutionContext, NullLogger.Instance, TestContext.Current.CancellationToken);

        return result.EnvironmentVariables.ToDictionary();
    }

    private sealed class TemporaryHook : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();

        public TemporaryHook()
        {
            Path = System.IO.Path.Combine(directory.FullName, "CSharpRepl.InjectedHook.dll");
            File.Create(Path).Dispose();
        }

        public string Path { get; }

        public void Dispose()
        {
            File.Delete(Path);
            directory.Delete();
        }
    }
}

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
    [InlineData("Development", null, false)]
    [InlineData("Production", "false", false)]
    [InlineData("Local", "true", true)]
    [InlineData("Integration", "true", true)]
    public async Task DisabledAndPublishRunsSkipHookDiscovery(string environment, string? enabled, bool publish)
    {
        // Arrange
        List<string> args = ["--environment", environment];
        if (publish)
        {
            args.AddRange(["--publisher", "manifest"]);
        }

        var builder = DistributedApplication.CreateBuilder(args.ToArray());
        builder.Configuration["CSharpRepl:HookPath"] = "invalid";
        builder.Configuration["CSharpRepl:Enabled"] = enabled;

        // Act
        var app = builder.AddExecutable("web", "dotnet", ".").WithCSharpRepl();
        await PublishBeforeStartAsync(builder);
        var variables = await EnvironmentForAsync(app);

        // Assert
        Assert.DoesNotContain(Hooks, variables.Keys);
        Assert.DoesNotContain(Assemblies, variables.Keys);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Local")]
    [InlineData("Production")]
    [InlineData("Integration")]
    public async Task EnabledRunsInjectTheHookRegardlessOfAppHostEnvironment(string environment)
    {
        // Arrange
        using var directory = new TemporaryHook();
        var builder = DistributedApplication.CreateBuilder(["--environment", environment]);
        builder.Configuration["CSharpRepl:Enabled"] = "true";
        builder.Configuration["CSharpRepl:HookPath"] = directory.Path;

        // Act
        var app = builder.AddExecutable("web", "dotnet", ".").WithCSharpRepl();
        await PublishBeforeStartAsync(builder);
        var variables = await EnvironmentForAsync(app);

        // Assert
        Assert.Equal(directory.Path, variables[Hooks]);
        Assert.Equal("CSharpRepl.InjectedHook", variables[Assemblies]);
    }

    [Fact]
    public async Task ResourceOptionsCanEnableOrDisableTheConnectorInACustomEnvironment()
    {
        // Arrange
        using var directory = new TemporaryHook();
        var builder = DistributedApplication.CreateBuilder(["--environment", "Testing"]);
        builder.Configuration["CSharpRepl:HookPath"] = directory.Path;
        builder.Configuration["CSharpRepl:Enabled"] = "false";
        var selected = builder.AddExecutable("selected", "dotnet", ".")
            .WithCSharpRepl(options => options.Enabled = true);
        builder.Configuration["CSharpRepl:Enabled"] = "true";
        var excluded = builder.AddExecutable("excluded", "dotnet", ".")
            .WithCSharpRepl(options => options.Enabled = false);

        // Act
        await PublishBeforeStartAsync(builder);
        var enabled = await EnvironmentForAsync(selected);
        var disabled = await EnvironmentForAsync(excluded);

        // Assert
        Assert.Equal(directory.Path, enabled[Hooks]);
        Assert.Equal("CSharpRepl.InjectedHook", enabled[Assemblies]);
        Assert.DoesNotContain(Hooks, disabled.Keys);
        Assert.DoesNotContain(Assemblies, disabled.Keys);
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
        builder.Configuration["CSharpRepl:TargetFramework"] = "unsupported";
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

    [Theory]
    [InlineData("TargetFramework", "net10.0-windows", "CSharpRepl@0.9.2")]
    [InlineData("TargetFrameworks", "net11.0", "CSharpRepl@0.9.4")]
    public async Task SelectsConnectorForTheEvaluatedProject(string property, string target, string expected)
    {
        // Arrange
        using var project = new TemporaryProject(property, target);

        // Act
        var tool = await CSharpReplHook.SelectToolAsync(null, project.Path, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expected, tool);
    }

    [Theory]
    [InlineData("net10.0;net11.0")]
    [InlineData("net9.0")]
    [InlineData("")]
    public async Task RequiresAnOverrideWhenThereIsNoSingleSupportedTarget(string targets)
    {
        // Arrange
        using var project = new TemporaryProject("TargetFrameworks", targets);

        // Act
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CSharpReplHook.SelectToolAsync(null, project.Path, TestContext.Current.CancellationToken));

        // Assert
        Assert.Contains(project.Path, error.Message);
        Assert.Contains("CSharpRepl:TargetFramework", error.Message);
    }

    [Fact]
    public async Task ExplicitTargetBypassesFailedProjectEvaluation()
    {
        // Arrange
        var missing = System.IO.Path.Combine(AppContext.BaseDirectory, "missing.csproj");
        var cancellation = TestContext.Current.CancellationToken;

        // Act
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CSharpReplHook.SelectToolAsync(null, missing, cancellation));
        var tool = await CSharpReplHook.SelectToolAsync("net10.0", missing, cancellation);

        // Assert
        Assert.Contains("CSharpRepl:TargetFramework", error.Message);
        Assert.Equal("CSharpRepl@0.9.2", tool);
    }

    [Theory]
    [InlineData(null, "CSharpRepl@0.9.4")]
    [InlineData("net10.0", "CSharpRepl@0.9.2")]
    public async Task ExecutablesDefaultToNet11UnlessOverridden(string? target, string expected)
    {
        // Act
        var tool = await CSharpReplHook.SelectToolAsync(target, null, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expected, tool);
    }

    [Fact]
    public async Task ResourceOverrideTakesPrecedenceOverConfiguredTarget()
    {
        // Arrange
        var builder = DistributedApplication.CreateBuilder(["--environment", "Development"]);
        builder.Configuration["CSharpRepl:Enabled"] = "true";
        builder.Configuration["CSharpRepl:TargetFramework"] = "net8.0";
        var first = builder.AddExecutable("first", "dotnet", ".").WithCSharpRepl();
        var second = builder.AddExecutable("second", "dotnet", ".")
            .WithCSharpRepl(options => options.TargetFramework = "net9.0");

        // Act
        await PublishBeforeStartAsync(builder);
        var configured = await Assert.ThrowsAsync<InvalidOperationException>(() => EnvironmentForAsync(first));
        var overridden = await Assert.ThrowsAsync<InvalidOperationException>(() => EnvironmentForAsync(second));

        // Assert
        Assert.Contains("net8.0", configured.Message);
        Assert.Contains("net9.0", overridden.Message);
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

    private sealed class TemporaryProject : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();

        public TemporaryProject(string property, string target)
        {
            Path = System.IO.Path.Combine(directory.FullName, "Sample App.csproj");
            File.WriteAllText(Path, """<Project Sdk="Microsoft.NET.Sdk" />""");
            File.WriteAllText(System.IO.Path.Combine(directory.FullName, "Directory.Build.props"),
                $"<Project><PropertyGroup><{property}>{target}</{property}></PropertyGroup></Project>");
        }

        public string Path { get; }

        public void Dispose() => directory.Delete(recursive: true);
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

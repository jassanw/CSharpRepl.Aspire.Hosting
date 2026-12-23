# CSharpRepl.Aspire.Hosting

[![NuGet version](https://img.shields.io/nuget/v/CSharpRepl.Aspire.Hosting?logo=nuget&color=004880)](https://www.nuget.org/packages/CSharpRepl.Aspire.Hosting/)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](https://github.com/jassanw/CSharpRepl.Aspire.Hosting/blob/main/LICENSE)

Connect [CSharpRepl](https://github.com/waf/CSharpRepl) to a local .NET app that Aspire starts. Your AppHost locates the connector with `dotnet tool exec`. You don't need a global tool installation.

This is an independent community integration. The package contains no CSharpRepl binaries. CSharpRepl is available under [MPL 2.0](https://github.com/waf/CSharpRepl).

> **Use only on a trusted development machine.** A connected client can run arbitrary C# with the app's privileges and access its data and credentials. Never enable it for production workloads.

> **Upgrading to 1.2.0?** The AppHost now honors `Enabled = true` in every environment, including `Production`. Earlier versions restricted it to `Development` and `Local`. Review shared settings and code overrides before upgrading. The connector stays off by default and Aspire always skips it during publish.

## Connect to your app

Use an Aspire 17 AppHost and local apps targeting .NET 10 or .NET 11. Install the SDK that can build your solution and the runtime for each app. A solution containing a .NET 11 project needs the .NET 11 SDK. The connector requires a local file path, so containers and remote hosts are unsupported.

1. In the **AppHost** directory, install the package from NuGet.org or [use a local package](#install-a-local-package).

   ```shell
   dotnet package add CSharpRepl.Aspire.Hosting
   ```

2. Call `WithCSharpRepl()` on each project you want to inspect. This marks the project for inspection. The connector stays off until you enable it.

   ```csharp
   var builder = DistributedApplication.CreateBuilder(args);

   builder.AddDotnetProject("api", "../Api/Api.csproj")
       .WithCSharpRepl();

   builder.Build().Run();
   ```

3. From the AppHost directory, enable the connector for this run.

   ```shell
   aspire start -- --CSharpRepl:Enabled=true
   ```

4. Use the CSharpRepl version for the **app you want to inspect**. Replace `1234` with its process ID.

   **.NET 10**

   ```shell
   dotnet tool exec CSharpRepl@0.9.2 -- connect list
   dotnet tool exec CSharpRepl@0.9.2 -- connect 1234
   ```

   **.NET 11**

   ```shell
   dotnet tool exec CSharpRepl@0.9.4 -- connect list
   dotnet tool exec CSharpRepl@0.9.4 -- connect 1234
   ```

5. Evaluate `Environment.ProcessId` in the REPL. Type `exit` to detach. If you enabled the connector only with the command-line flag, restart the AppHost without it to disable the connector.

## Run .NET 10 and .NET 11 apps together

The AppHost asks MSBuild for each project's target framework, including settings inherited from `Directory.Build.props`. A single AppHost can start both apps with the same call.

```csharp
builder.AddDotnetProject("api", "../Api/Api.csproj").WithCSharpRepl();
builder.AddDotnetProject("worker", "../Worker/Worker.csproj").WithCSharpRepl();
```

If the API targets .NET 10 and the worker targets .NET 11, connect to the API with CSharpRepl 0.9.2 and the worker with 0.9.4.

For a project that targets multiple frameworks, set `TargetFramework` to match the framework Aspire will launch. This option only selects the connector. It leaves the project's build and launch settings unchanged.

```csharp
builder.AddDotnetProject("api", "../Api/Api.csproj")
    .WithCSharpRepl(options => options.TargetFramework = "net10.0");
```

For executables without project metadata, the default stays at .NET 11. Use the same override for a .NET 10 executable.

## Configure the connector

| AppHost setting | Default | Effect |
| --- | --- | --- |
| `CSharpRepl:Enabled` | `false` | Enables marked resources in run mode regardless of the AppHost environment. Publish mode always skips the hook. |
| `CSharpRepl:TargetFramework` | Automatic | Sets `net10.0` or `net11.0` for all marked resources. Per-resource options take precedence. |
| `CSharpRepl:HookPath` | Unset | Skips framework detection and tool discovery. Overrides the hook with an absolute path to a trusted `CSharpRepl.InjectedHook.dll`. Keep the complete connector directory together. |

To opt in for development runs, put this setting in the AppHost's `appsettings.Development.json` and leave it out of shared `appsettings.json`.

```json
{
  "CSharpRepl": {
    "Enabled": true
  }
}
```

You can also set `Enabled` on one resource. This overrides configuration for that resource on every run, even when the AppHost setting is `false`. Use `options.Enabled = false` to exclude a resource when the AppHost setting is `true`.

```csharp
builder.AddDotnetProject("api", "../Api/Api.csproj")
    .WithCSharpRepl(options => options.Enabled = true);
```

## How the AppHost finds the connector

The AppHost runs the matching CSharpRepl version from NuGet.org. The first run needs network access. The integration reads the hook path from `connect init --shell pwsh` without executing its output. You don't need PowerShell.

This release pins the tool version because it depends on the command output and loads the connector into your process. Use the same version for `connect`. If you supply your own hook path, use the tool version that provided that hook.

The integration appends the connector to existing string values of `DOTNET_STARTUP_HOOKS` and `ASPNETCORE_HOSTINGSTARTUPASSEMBLIES`. It rejects unresolved values for those two variables.

Aspire caches the environment on each callback. If resources share a callback, the selected resource evaluates its own copy. This keeps the connector out of other processes and preserves their startup settings.

## Build the package

To build this repository, install the .NET 11 SDK and both runtimes. Run these commands at the repository root.

```shell
dotnet build -c Release
dotnet test -c Release
dotnet pack src/CSharpRepl.Aspire.Hosting -c Release -o artifacts
```

## Install a local package

Build the package or download the `.nupkg` from [GitHub Releases](https://github.com/jassanw/CSharpRepl.Aspire.Hosting/releases). Run these commands in your AppHost directory. Replace `<version>` with the version in the package filename and `/path/to/artifacts` with its directory.

```shell
dotnet package add CSharpRepl.Aspire.Hosting --version "<version>" --no-restore
dotnet restore "-p:RestoreAdditionalProjectSources=/path/to/artifacts"
```

## License

The [MIT license](https://github.com/jassanw/CSharpRepl.Aspire.Hosting/blob/main/LICENSE) covers this integration.

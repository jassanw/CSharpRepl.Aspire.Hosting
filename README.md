# CSharpRepl.Aspire.Hosting

Connect [CSharpRepl](https://github.com/waf/CSharpRepl) to a local .NET app that Aspire starts. Your AppHost locates the connector with `dotnet tool exec`. You don't need a global tool installation.

This is an independent community integration. The package contains no CSharpRepl binaries. CSharpRepl is available under [MPL 2.0](https://github.com/waf/CSharpRepl).

> **Use only on a trusted development machine.** A connected client can run arbitrary C# with the app's privileges and access its data and credentials. Never enable it for production workloads.

## Connect to your app

Use the .NET 11 SDK, an Aspire 17 AppHost targeting .NET 11, and a local .NET 11 target process. The connector needs a local filesystem path. Use the connector with local processes only. Containers and remote hosts are unsupported.

1. In the **AppHost** directory, install the package from NuGet.org or [use a local package](#install-a-local-package).

   ```shell
   dotnet package add CSharpRepl.Aspire.Hosting --version 1.0.0
   ```

2. Call `WithCSharpRepl()` on each project you want to inspect. This marks the project for inspection. The connector stays off until you enable it.

   ```csharp
   var builder = DistributedApplication.CreateBuilder(args);

   builder.AddDotnetProject("api", "../Api/Api.csproj")
       .WithCSharpRepl();

   builder.Build().Run();
   ```

3. Start the AppHost in the `Development` or `Local` environment. Opt in for this run from the AppHost directory.

   ```shell
   aspire start -- --CSharpRepl:Enabled=true
   ```

4. List the available processes. Replace `1234` with the target app's process ID.

   ```shell
   dotnet tool exec CSharpRepl@0.9.4 -- connect list
   dotnet tool exec CSharpRepl@0.9.4 -- connect 1234
   ```

5. Evaluate `Environment.ProcessId` in the REPL. Type `exit` to detach. Restart the AppHost without the opt-in flag to disable the connector.

## Configure the connector

| AppHost setting | Default | Effect |
| --- | --- | --- |
| `CSharpRepl:Enabled` | `false` | Enables marked resources for local runs only. Publish mode always skips the hook. |
| `CSharpRepl:HookPath` | Unset | Overrides discovery with an absolute path to a trusted `CSharpRepl.InjectedHook.dll`. Keep the complete connector directory together. |

To enable the connector on every local run of one app, set `Enabled` in code. This overrides the configuration setting for everyone who runs this AppHost in `Development` or `Local`.

```csharp
builder.AddDotnetProject("api", "../Api/Api.csproj")
    .WithCSharpRepl(options => options.Enabled = true);
```

## How the AppHost finds the connector

The AppHost runs CSharpRepl 0.9.4 from NuGet.org. The first run needs network access. The integration reads the hook path from `connect init --shell pwsh` without executing its output. You don't need PowerShell.

This release pins the tool version because it depends on the command output and loads the connector into your process. Use the same version for `connect`. If you supply your own hook path, use the tool version that provided that hook.

The integration appends the connector to existing string values of `DOTNET_STARTUP_HOOKS` and `ASPNETCORE_HOSTINGSTARTUPASSEMBLIES`. It rejects unresolved values for those two variables.

Aspire caches the environment on each callback. If resources share a callback, the selected resource evaluates its own copy. This keeps the connector out of other processes and preserves their startup settings.

## Build the package

Run these commands at the repository root.

```shell
dotnet build -c Release
dotnet test -c Release
dotnet pack src/CSharpRepl.Aspire.Hosting -c Release -o artifacts
```

## Install a local package

Build the package or download the `.nupkg` from [GitHub Releases](https://github.com/jassanw/CSharpRepl.Aspire.Hosting/releases). Run these commands in your AppHost directory. Replace the example path with the directory that contains the package.

```shell
dotnet package add CSharpRepl.Aspire.Hosting --version 1.0.0 --no-restore
dotnet restore "-p:RestoreAdditionalProjectSources=/path/to/artifacts"
```

## License

The [MIT license](https://github.com/jassanw/CSharpRepl.Aspire.Hosting/blob/main/LICENSE) covers this integration.

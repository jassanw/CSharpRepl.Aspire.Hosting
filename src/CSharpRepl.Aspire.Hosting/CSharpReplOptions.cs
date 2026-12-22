namespace Aspire.Hosting;

/// <summary>Settings for connecting CSharpRepl to a local .NET resource.</summary>
public sealed class CSharpReplOptions
{
    /// <summary>Opt in to running code with the permissions of the target process. Defaults to CSharpRepl:Enabled or false.</summary>
    public bool Enabled { get; set; }

    /// <summary>Target process framework (net10.0 or net11.0). Defaults to CSharpRepl:TargetFramework,
    /// then the project's framework or net11.0 for executables without project metadata. Ignored with HookPath.</summary>
    public string? TargetFramework { get; set; }

    /// <summary>Absolute path to CSharpRepl.InjectedHook.dll. Defaults to CSharpRepl:HookPath or automatic discovery.</summary>
    public string? HookPath { get; set; }
}

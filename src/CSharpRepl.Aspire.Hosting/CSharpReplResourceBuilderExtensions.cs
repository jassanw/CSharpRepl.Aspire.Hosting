using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Aspire.Hosting;

/// <summary>Configures local Aspire resources for CSharpRepl.</summary>
public static class CSharpReplResourceBuilderExtensions
{
    /// <summary>
    /// Adds the CSharpRepl startup hook to this resource when enabled in a Development or Local AppHost run.
    /// </summary>
    /// <param name="builder">The .NET resource to connect to.</param>
    /// <param name="configure">Optional overrides for the AppHost's CSharpRepl configuration.</param>
    public static IResourceBuilder<T> WithCSharpRepl<T>(
        this IResourceBuilder<T> builder,
        Action<CSharpReplOptions>? configure = null)
        where T : IResourceWithEnvironment
    {
        var host = builder.ApplicationBuilder;
        if (!host.ExecutionContext.IsRunMode ||
            !(host.Environment.IsDevelopment() || host.Environment.IsEnvironment("Local")))
        {
            return builder;
        }

        var options = new CSharpReplOptions
        {
            Enabled = host.Configuration.GetValue<bool>("CSharpRepl:Enabled"),
            TargetFramework = host.Configuration["CSharpRepl:TargetFramework"],
            HookPath = host.Configuration["CSharpRepl:HookPath"]
        };
        configure?.Invoke(options);

        if (!options.Enabled)
        {
            return builder;
        }

        host.OnBeforeStart((startup, _) =>
        {
            // Aspire caches the resolved environment on each callback instance.
            // Isolate shared callbacks so only the selected resource gets the startup hook.
            var shared = startup.Model.Resources
                .Where(resource => !ReferenceEquals(resource, builder.Resource))
                .SelectMany(resource => resource.Annotations.OfType<EnvironmentCallbackAnnotation>())
                .ToHashSet(ReferenceEqualityComparer.Instance);

            var annotations = builder.Resource.Annotations;
            for (var i = 0; i < annotations.Count; i++)
            {
                if (annotations[i] is EnvironmentCallbackAnnotation callback && shared.Contains(callback))
                {
                    annotations[i] = new EnvironmentCallbackAnnotation(callback.Callback);
                }
            }

            builder.WithEnvironment(ConfigureEnvironmentAsync);
            return Task.CompletedTask;
        });

        return builder;

        async Task ConfigureEnvironmentAsync(EnvironmentCallbackContext context)
        {
            if (!context.ExecutionContext.IsRunMode || !ReferenceEquals(context.Resource, builder.Resource))
            {
                return;
            }

            var hook = await CSharpReplHook.ResolveAsync(options, builder.Resource, context.CancellationToken);
            var variables = context.EnvironmentVariables;
            const string hooks = "DOTNET_STARTUP_HOOKS";
            const string assemblies = "ASPNETCORE_HOSTINGSTARTUPASSEMBLIES";

            var startupHooks = Append(hooks, hook, Path.PathSeparator,
                OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            var startupAssemblies = Append(assemblies, "CSharpRepl.InjectedHook", ';', StringComparer.OrdinalIgnoreCase);

            variables[hooks] = startupHooks;
            variables[assemblies] = startupAssemblies;

            string Append(string name, string value, char separator, StringComparer comparer)
            {
                if (!variables.TryGetValue(name, out var existing) || existing is "")
                {
                    return value;
                }

                if (existing is not string list)
                {
                    throw new InvalidOperationException(
                        $"WithCSharpRepl cannot append to {name} on '{builder.Resource.Name}'. Configure it as a string.");
                }

                return list.Split(separator).Contains(value, comparer) ? list : list + separator + value;
            }
        }
    }
}

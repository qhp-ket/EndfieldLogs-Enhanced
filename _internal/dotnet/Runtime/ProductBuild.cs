using System.Reflection;

namespace EndfieldLogs.Runtime;

public static class ProductBuild
{
    // Retain prerelease labels, exclude the SDK's source revision.
    public static string Version { get; } = typeof(ProductBuild).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";
}

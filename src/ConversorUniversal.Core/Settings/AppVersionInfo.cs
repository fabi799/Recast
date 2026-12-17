using System.Reflection;

namespace ConversorUniversal.Core.Settings;

public static class AppVersionInfo
{
    public static string Current { get; } = ResolveVersion();

    public static string CurrentTag => "v" + Current;

    private static string ResolveVersion()
    {
        var assembly = typeof(AppVersionInfo).Assembly;
        var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            var plusIndex = info.IndexOf('+');
            return (plusIndex >= 0 ? info[..plusIndex] : info).TrimStart('v', 'V');
        }

        var version = assembly.GetName().Version;
        return version is not null ? $"{version.Major}.{version.Minor}.{version.Build}" : "0.0.0";
    }
}

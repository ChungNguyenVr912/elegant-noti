using System.Reflection;

namespace ElegantNoti.Helpers;

/// <summary>
/// App metadata read from the assembly attributes generated from the .csproj
/// (Product, Company, Copyright, Description, Version) — the single source of truth.
/// </summary>
public static class AppInfo
{
    private static readonly Assembly Asm = typeof(App).Assembly;

    public static string Product =>
        Asm.GetCustomAttribute<AssemblyProductAttribute>()?.Product ?? "ElegantNoti";

    public static string Company =>
        Asm.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company ?? "";

    public static string Copyright =>
        Asm.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright ?? "";

    public static string Description =>
        Asm.GetCustomAttribute<AssemblyDescriptionAttribute>()?.Description ?? "";

    /// <summary>Informational version without the "+commit" suffix the SDK may append.</summary>
    public static string Version
    {
        get
        {
            var v = Asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                    ?? Asm.GetName().Version?.ToString() ?? "";
            int plus = v.IndexOf('+');
            return plus >= 0 ? v[..plus] : v;
        }
    }
}

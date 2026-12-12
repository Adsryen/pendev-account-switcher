using System.Reflection;

namespace PenAccounts;

/// <summary>
/// 构建标识：版本号以 GitHub release 为准，后面跟一个每次构建递增的轮换号，
/// 例如 v0.0.4-r9。轮换号由 packaging/build-release.ps1 写入 InformationalVersion。
/// </summary>
internal static class BuildInfo
{
    internal static string Text => "v" + Informational;

    internal static string Informational
    {
        get
        {
            var assembly = typeof(BuildInfo).Assembly;
            var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(informational)) return informational.Split('+')[0];
            return assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        }
    }

    /// <summary>仅版本号部分，例如 0.0.4，用于和 release 对齐。</summary>
    internal static string Version => Informational.Split('-')[0];

    /// <summary>轮换号，例如 r9；没有构建轮换号时返回空字符串。</summary>
    internal static string Rotation
    {
        get
        {
            var parts = Informational.Split('-');
            return parts.Length > 1 ? parts[^1] : "";
        }
    }
}

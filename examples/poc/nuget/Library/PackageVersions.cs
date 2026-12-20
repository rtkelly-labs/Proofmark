using NuGet.Versioning;

namespace Examples.PackageVersionsDemo;

/// <summary>Example consumer of NuGet.Versioning.</summary>
public static class PackageVersions
{
    /// <summary>Formats a NuGet version for package identity, omitting build metadata.</summary>
    /// <remarks>
    /// <code>
    /// "1.0" -- Normalize() --> "1.0.0"
    /// "1.2.3.0" -- Normalize() --> "1.2.3"
    /// "1.2.3.4+build.7" -- Normalize() --> "1.2.3.4"
    /// "1.2.3-Beta.1+sha.abc" -- Normalize() --> "1.2.3-Beta.1"
    /// "1.0.0.0.0" -- Normalize() --> throws ArgumentException
    /// </code>
    /// </remarks>
    public static string Normalize(string version) => NuGetVersion.Parse(version).ToNormalizedString();

    /// <summary>Returns the sign of the precedence comparison, ignoring build metadata.</summary>
    /// <remarks>
    /// <code>
    /// "1.0.0-alpha+build1" -- Compare("1.0.0-ALPHA+build2") --> 0
    /// "1.0.0-beta.2" -- Compare("1.0.0-beta.10") --> -1
    /// "2.0.0" -- Compare("1.9.9") --> 1
    /// </code>
    /// </remarks>
    public static int Compare(string left, string right) =>
        Math.Sign(VersionComparer.VersionRelease.Compare(NuGetVersion.Parse(left), NuGetVersion.Parse(right)));
}

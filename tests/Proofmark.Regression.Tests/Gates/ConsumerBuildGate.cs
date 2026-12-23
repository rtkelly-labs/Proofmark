using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Proofmark.Regression.Tests.Gates;

/// <summary>
/// What the Proofmark.Testing package runs in a consumer's build (docs/16-security.md, surface 6): its MSBuild files only
/// declare items and call the consumer's own <c>&lt;ProofmarkDocProject&gt;</c> projects. No task runs a command,
/// downloads, writes, copies or deletes a file, and a new element must be added here, in review, before it can ship.
/// </summary>
public sealed partial class ConsumerBuildGate
{
    private static readonly string[] Allowed =
        ["Project", "PropertyGroup", "WarningsAsErrors", "ItemGroup", "Target", "MSBuild", "Output", "CompilerVisibleItemMetadata", "CompilerVisibleProperty", "AdditionalFiles", "_ProofmarkCompile",
            "_ProofmarkTargetFramework", "RemoveDuplicates", "_ProofmarkClaimCodes", "WarningsNotAsErrors", "EditorConfigFiles"];

    private static readonly string Build = Path.Combine(Repo.Root, "src", "Proofmark.Testing", "build");

    [Fact]
    public void The_packed_build_files_declare_items_and_call_only_the_consumers_projects()
    {
        var files = Directory.GetFiles(Path.Combine(Repo.Root, "src", "Proofmark.Testing", "build"), "*.*")
            .Where(static path => path.EndsWith(".targets", StringComparison.Ordinal) || path.EndsWith(".props", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(["Proofmark.Testing.targets", "ProofmarkDocProject.targets"], files.Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Empty(files.SelectMany(static path => XDocument.Load(path).Descendants()
            .Select(static element => element.Name.LocalName)
            .Where(static name => !Allowed.Contains(name))
            .Select(name => $"{Path.GetFileName(path)}: <{name}>")));
        // The package's targets call the opted-in libraries; the file imported into a library calls only that library.
        Assert.Equal(
            ["Proofmark.Testing.targets: @(ProofmarkDocProject)", "ProofmarkDocProject.targets: $(MSBuildProjectFullPath)"],
            files.SelectMany(static path => XDocument.Load(path).Descendants("MSBuild")
                .Select(call => $"{Path.GetFileName(path)}: {(string?)call.Attribute("Projects")}")));
        Assert.False(Directory.Exists(Path.Combine(Repo.Root, "src", "Proofmark.Testing", "buildTransitive")));
    }

    [Fact]
    public void A_generator_that_throws_fails_the_consumers_build_and_keeps_its_own_warnings_as_errors()
    {
        // CS8785 alone would drop every generated test and let the run pass with no claim checked.
        var properties = XDocument.Load(Path.Combine(Build, "Proofmark.Testing.targets"))
            .Descendants("PropertyGroup").Elements()
            .Where(static property => property.Name.LocalName.StartsWith("Warnings", StringComparison.Ordinal))
            .Select(static property => $"{property.Name.LocalName}={property.Value}{(string?)property.Attribute("Condition")}");

        Assert.Equal(
            [
                "WarningsAsErrors=$(WarningsAsErrors);CS8785",
                "WarningsNotAsErrors=$(WarningsNotAsErrors);$([System.Text.RegularExpressions.Regex]::Replace($(_ProofmarkClaimCodes), '\\s', ''))'$(ProofmarkClaimSeverity)' == 'warning'",
            ],
            properties);
    }

    /// <summary>
    /// <c>&lt;ProofmarkClaimSeverity&gt;warning&lt;/ProofmarkClaimSeverity&gt;</c> demotes exactly the catalogue's codes a claim's own text
    /// can cause: PM01xx, PM02xx and PM04xx (a claim's CEL), PM0510–PM0534 but PM0526 (a projection's shape, wrong for every
    /// claim) and PM06xx. The globalconfig makes each a warning and the targets keep each a warning under
    /// TreatWarningsAsErrors, so a code added to the catalogue in those ranges fails here until both lists name it.
    /// </summary>
    [Fact]
    public void Claim_severity_warning_demotes_every_code_a_claim_s_text_can_cause_and_nothing_else()
    {
        var catalogue = CodeRow().Matches(File.ReadAllText(Path.Combine(Repo.Root, "docs", "12-errors.md")))
            .Select(static m => m.Groups[1].Value)
            .Where(static code => int.Parse(code[2..], System.Globalization.CultureInfo.InvariantCulture) is < 300 or (>= 400 and < 500) or (>= 510 and <= 534 and not 526) or (>= 600 and < 700))
            .ToList();
        var config = File.ReadAllLines(Path.Combine(Build, "ProofmarkClaims.warning.globalconfig"))
            .Where(static line => line.Length > 0 && line[0] != '#')
            .ToList();
        var codes = XDocument.Load(Path.Combine(Build, "Proofmark.Testing.targets")).Descendants("_ProofmarkClaimCodes").Single().Value
            .Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(["is_global = true", "global_level = -1", .. catalogue.Select(static code => $"dotnet_diagnostic.{code}.severity = warning")], config);
        Assert.Equal(catalogue, codes);
    }

    [GeneratedRegex(@"^\| (PM\d{4}) \|", RegexOptions.Multiline)]
    private static partial Regex CodeRow();
}

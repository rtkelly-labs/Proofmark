using System.Xml.Linq;
using Xunit;

namespace Proofmark.Regression.Tests.Gates;

/// <summary>
/// What the Proofmark.Testing package runs in a consumer's build (docs/security.md, surface 6): its MSBuild files only
/// declare items and call the consumer's own <c>&lt;ProofmarkDocProject&gt;</c> projects. No task runs a command,
/// downloads, writes, copies or deletes a file, and a new element must be added here, in review, before it can ship.
/// </summary>
public sealed class ConsumerBuildGate
{
    private static readonly string[] Allowed =
        ["Project", "PropertyGroup", "WarningsAsErrors", "ItemGroup", "Target", "MSBuild", "Output", "CompilerVisibleItemMetadata", "AdditionalFiles", "_ProofmarkCompile",
            "_ProofmarkTargetFramework", "RemoveDuplicates"];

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
        var properties = XDocument.Load(Path.Combine(Repo.Root, "src", "Proofmark.Testing", "build", "Proofmark.Testing.targets"))
            .Descendants("PropertyGroup").Elements()
            .Select(static property => $"{property.Name.LocalName}={property.Value}");

        Assert.Equal(["WarningsAsErrors=$(WarningsAsErrors);CS8785"], properties);
    }
}

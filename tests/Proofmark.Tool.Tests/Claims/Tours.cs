using Proofmark.Backends.Protocol;
using Proofmark.Tool.Claims;
using Xunit;

namespace Proofmark.Tool.Tests.Claims;

/// <summary>
/// Each language's tour (<c>backends/*/example/tour.*</c>), read as its comments hold it. Each backend's own check runs its
/// claims; this needs no toolchain but .NET, and holds the tours to one set of claims, so none loses one unseen.
/// </summary>
public sealed class Tours
{
    private static readonly string[] Claims =
    [
        "\"Hello, World\" -- slug() --> \"hello-world\"",
        "\"  two   words  \" -- slug() --> \"two-words\"",
        "\"\" -- slug() --> \"\"",
        "(bill = 100)",
        "bill, 4 -- share() --> [25, 25, 25, 25]",
        "bill, 3 -- share() --> [34, _, 33]",
        "bill, 3 -- share().size() --> 3",
        "bill, 0 -- share() --> throws NoShares",
        "cents: 11, ways: 4 -- share() --> [3, 3, 3, 2]",
        "3 -- retry(attempt => true) --> 1",
        "3 -- retry(attempt => attempt == 2) --> 2",
        "3 -- retry(attempt => false) --> throws GaveUp",
        "[\"ada\", \"bob\"] -- notify(send) --> send(\"bob\") runs",
        "[] -- notify(send) --> runs    (send not called)",
        "(ada = Account(\"ada\", 100))",
        "ada -- withdraw(30) --> Account(\"ada\", 70)",
        "ada -- withdraw(30).withdraw(70).balance --> 0",
        "ada -- withdraw(101) --> throws Overdrawn",
        "fails (ada = Account(\"ada\", 100))",
        "fails ada -- withdraw(30) --> ada",
    ];

    private static readonly CommentBlock Tag = new("@example", null, null);
    private static readonly CommentBlock Doxygen = new("@code{.claims}", "@endcode", null);

    /// <summary>Each tour, and the form its language's claims take besides a fence.</summary>
    public static TheoryData<string> Files =>
    [
        "blood/example/tour.blood", "c/example/tour.c", "cpp/example/tour.cpp", "go/example/tour.go", "java/src/test/java/Tour.java", "javascript/example/tour.mjs",
        "php/example/tour.php", "python/example/tour.py", "ruby/example/tour.rb", "rust/example/tour.rs", "typescript/example/tour.ts",
    ];

    [Theory]
    [MemberData(nameof(Files))]
    public async Task Every_tour_makes_the_same_claims(string file)
    {
        CommentBlock[] forms = file.Split('/')[0] switch
        {
            "c" or "cpp" => [CommentStyle.Fence, Doxygen],
            "go" => [CommentStyle.Fence, new(null, null, "\t")],
            "java" => [CommentStyle.Fence, new("{@snippet lang=\"claims\" :", "}", null)],
            "javascript" or "typescript" => [CommentStyle.Fence, Tag],
            "ruby" => [CommentStyle.Fence, Tag, new(null, null, "   ")],
            _ => [CommentStyle.Fence],
        };
        var text = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "backends", file), TestContext.Current.CancellationToken);

        var blocks = ClaimsBlocks.Source(file, text, new CommentStyle([], forms, Above: file.EndsWith(".py", StringComparison.Ordinal), null));

        Assert.All(blocks, static block => Assert.Null(block.Unclosed));
        Assert.Equal(Claims, blocks.SelectMany(static block => block.Read(null).Text.Split('\n')
            .Select(static line => line.Trim()).Where(static line => line.Length > 0).Select(line => block.Fails ? $"fails {line}" : line)));
    }

    /// <summary>A backend with no tour in <see cref="Files"/> fails here.</summary>
    [Fact]
    public void Every_backend_has_a_tour() =>
        Assert.Equal(
            Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "backends"), "check.txt", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1 }).Select(static file => Path.GetFileName(Path.GetDirectoryName(file)!)).Order(StringComparer.Ordinal),
            Files.Select(static row => row.Data.Split('/')[0]).Order(StringComparer.Ordinal));
}

using Microsoft.CodeAnalysis;
using Proofmark.Expressions;
using ArchLoader = ArchUnitNET.Loader.ArchLoader;
using LoadedArchitecture = ArchUnitNET.Domain.Architecture;

namespace Proofmark.Architecture.Tests
{
    /// <summary>
    /// Types that break the rules on purpose, in this suite's own assembly, so each rule is shown to fail and to name
    /// the type and the dependency; a rule run on them reads only those under <see cref="Prefix"/>.
    /// </summary>
    internal static class FixtureTypes
    {
        public const string Prefix = "Proofmark.Architecture.Tests.Fixtures.";

        public static readonly LoadedArchitecture Loaded = new ArchLoader().LoadAssemblies(typeof(FixtureTypes).Assembly).Build();

        /// <summary>Asserts a rule's faults hold one, showing them all when they don't.</summary>
        public static void AssertHas(string expected, IEnumerable<string> faults)
        {
            var all = faults.ToList();
            Xunit.Assert.True(all.Contains(expected), $"Expected:\n{expected}\nFaults:\n{string.Join("\n", all)}");
        }

        /// <summary>Asserts a rule's faults are exactly these, showing them all when they aren't.</summary>
        public static void AssertExactly(string[] expected, IEnumerable<string> faults)
        {
            var all = faults.ToList();
            Xunit.Assert.True(all.SequenceEqual(expected), $"Expected:\n{string.Join("\n", expected)}\nFaults:\n{string.Join("\n", all)}");
        }
    }
}

namespace Proofmark.Architecture.Tests.Fixtures
{
    public static class UsesClaims
    {
        public static Proofmark.Claims.Claim? Hold(Proofmark.Claims.Claim? claim) => claim;
    }

    public static class UsesEngine
    {
        public static object Tokens(string text) => Lexer.Tokenize(new Source(text));

        public static object Parsed(string text) => Parser.Parse(text);
    }

    public static class UsesHttp
    {
        public static System.Net.Http.HttpClient? Hold(System.Net.Http.HttpClient? client) => client;
    }

    public static class UsesOwnNamespace
    {
        public static Layering? Hold(Layering? layering) => layering;
    }

    public static class UsesRoslyn
    {
        public static SyntaxNode? Hold(SyntaxNode? node) => node;
    }

    public static class SaysCodes
    {
        public const string Loop = "Proofmark has no loops";

        public static string Code(bool syntax) => syntax ? "PM0103 expected a value" : "PM0201";
    }

    public static class ProofmarkNamed
    {
    }
}

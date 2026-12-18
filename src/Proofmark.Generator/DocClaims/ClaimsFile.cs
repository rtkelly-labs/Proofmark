using Microsoft.CodeAnalysis.Text;
using Proofmark.Claims;
using Proofmark.Claims.Headers;
using Proofmark.Expressions;
using Proofmark.Generator.Model;

namespace Proofmark.Generator.DocClaims;

/// <summary>
/// Reads a standalone <c>.claims</c> file, which <c>&lt;ProofmarkClaimsFile&gt;</c> forwards as an AdditionalFile:
/// claims about members of a library the test project references but does not own (a NuGet package, the BCL). A line
/// at the margin names a member (<c>Calc.Add</c>, <see cref="ClaimsHeader"/>), or is its documentation ID (<c>M:</c>
/// or <c>P:</c>), which tooling writes; the indented lines under it are its claims,
/// one block; a blank line or a <c>#</c> comment is skipped. A <c>using NodaTime.Text</c> line above the first member
/// imports that namespace for the file's claims. A claims file has no prose: an indented line that is
/// neither a claim nor a definition is PM0530. Each member binds as a doc claim does, by
/// its ID, and every position is the file's own, so a diagnostic or a failure points at the <c>.claims</c> line.
/// <code>
/// M:Lib.Calc.Add(System.Int32,System.Int32)
///     2, 3 -- Add() --> 5                   ──▶ DocMember("M:Lib.Calc.Add(System.Int32,System.Int32)", Method, "Add", …)
/// </code>
/// </summary>
internal static class ClaimsFile
{
    /// <summary>The AdditionalFiles metadata the <c>.targets</c> set on a forwarded <c>.claims</c> file.</summary>
    public const string Metadata = "build_metadata.AdditionalFiles.ProofmarkClaimsFile";

    private const string Example = "such as Calc.Add";

    /// <summary>
    /// The members of <paramref name="path"/> with their claims, in file order, and a PM0529 at each line that names no
    /// member: a header for a type, field or event, a header that is no documentation ID, or a claim line above every
    /// header. It never throws for any text.
    /// </summary>
    /// <param name="path">The file's full path, which diagnostics name.</param>
    /// <param name="text">The file's text.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <param name="name">The file relative to its project, which its claims' keys name; its path when not known.</param>
    /// <returns>The members, the problems and the imports.</returns>
    public static ClaimsFileRead Read(string path, SourceText text, CancellationToken cancellationToken, string? name = null)
    {
        var source = (name ?? path).Replace('\\', '/');
        var headers = 0;
        var claims = 0;
        var members = new List<DocMember>();
        var problems = new List<ClaimsFileProblem>();
        var imports = new List<ClaimsImport>();
        var imported = EquatableArray<string>.Empty;
        (string DocId, SourceSpot Spot, List<DocLine> Lines)? member = null;
        var headed = false;
        void Flush()
        {
            if (member is { } done)
            {
                var (kind, name) = KindAndName(done.DocId);
                members.Add(new DocMember(done.DocId, kind, name, done.Spot, EquatableArray.Of(new DocBlock(null, EquatableArray.From(done.Lines)))) { Imports = imported, Source = $"{source}#{++headers}" });
            }

            member = null;
        }

        foreach (var textLine in text.Lines)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var line = textLine.ToString();
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed[0] == '#')
            {
                continue;
            }

            var number = textLine.LineNumber + 1;
            if (char.IsWhiteSpace(line[0]))
            {
                var column = line.Length - line.TrimStart().Length + 1;
                var spot = new SourceSpot(path, number, column);
                if (member is { } open)
                {
                    // A claim or a definition is the binder's to read; a line the claim parser reads as prose checks
                    // nothing, so it is an error here rather than a test that silently isn't there.
                    var read = ClaimParser.ParseLine(trimmed, new Position(1, 1)).Line;
                    if (read is ClaimProse)
                    {
                        problems.Add(new ClaimsFileProblem(
                            ClaimsFileProblemKind.NotAClaim,
                            $"'{trimmed}' is not a claim, and a claims file has no prose; write a claim with its arrows, such as 2, 3 -- Add() --> 5, a definition such as (two = 2), or a # comment",
                            spot));
                    }
                    else
                    {
                        open.Lines.Add(new DocLine(trimmed, trimmed, spot) { Ordinal = read is ClaimDefinition ? 0 : ++claims });
                    }
                }
                else if (!headed)
                {
                    problems.Add(new ClaimsFileProblem(
                        ClaimsFileProblemKind.NoMember,
                        $"'{trimmed}' is under no member; put the member's name above it at the margin, {Example}",
                        spot));
                }

                continue;
            }

            if (trimmed.StartsWith("using ", StringComparison.Ordinal))
            {
                var import = trimmed.Substring("using ".Length).Trim();
                var at = new SourceSpot(path, number, 1);
                if (headed)
                {
                    problems.Add(new ClaimsFileProblem(ClaimsFileProblemKind.NoMember, $"'{trimmed}' comes after the first member; put each using line above it", at));
                }
                else
                {
                    imports.Add(new ClaimsImport(import, at));
                }

                continue;
            }

            Flush();
            headed = true;
            imported = EquatableArray.From(imports.Select(import => import.Namespace).ToList());
            if (Refusal(trimmed) is { } refusal)
            {
                problems.Add(new ClaimsFileProblem(ClaimsFileProblemKind.NoMember, refusal, new SourceSpot(path, number, 1)));
                continue;
            }

            member = (trimmed, new SourceSpot(path, number, 1), new List<DocLine>());
            claims = 0;
        }

        Flush();
        return new ClaimsFileRead(EquatableArray.From(members), EquatableArray.From(problems)) { Imports = EquatableArray.From(imports) };
    }

    /// <summary>
    /// Why a header names no member a claim can call, or null for a member's name (<see cref="ClaimsHeader"/>) or a
    /// method or property ID, which tooling still writes.
    /// </summary>
    private static string? Refusal(string header)
    {
        if (ClaimsHeader.Names(header))
        {
            return ClaimsHeader.Parse(header, out var error) is null ? $"'{header}' is not a member's name: {error}" : null;
        }

        return (header[0], header.Length > 2) switch
        {
            ('M' or 'P', true) => null,
            ('T', _) => $"'{header}' names a type; a claims file names a member, the type then its name, {Example}",
            ('F' or 'E', _) => $"'{header}' names a field or an event, which a claim can't call; name a method or a property, {Example}",
            _ => $"'{header}' is not a member's documentation ID; write the member's name at the margin, {Example}",
        };
    }

    /// <summary>What a method or property ID names, and its name in a claim: a constructor by its type's name; a property with parameters is an indexer.</summary>
    private static (DocMemberKind Kind, string Name) KindAndName(string docId)
    {
        // A member's name is resolved by the binder, which gives each member it names its own kind and name.
        if (ClaimsHeader.Names(docId))
        {
            return (DocMemberKind.Method, docId);
        }

        var parts = docId.Substring(2).Split('(')[0].Split('.');
        var last = parts[parts.Length - 1].Split('`')[0];
        var type = parts.Length > 1 ? parts[parts.Length - 2].Split('`')[0] : "";
        return docId[0] switch
        {
            'P' when docId.Contains('(') => (DocMemberKind.Indexer, "this[]"),
            'P' => (DocMemberKind.Property, last),
            _ when last is "#ctor" or "#cctor" => (DocMemberKind.Constructor, type),
            _ when last.StartsWith("op_", StringComparison.Ordinal) => (DocMemberKind.Operator, last),
            _ => (DocMemberKind.Method, last),
        };
    }
}

/// <summary>A <c>.claims</c> file, read: its members with their claims, and each line that names no member.</summary>
/// <param name="Members">Each member, in file order, its claims one block.</param>
/// <param name="Problems">Each line that names no member (PM0529) or is no claim (PM0530).</param>
internal sealed record ClaimsFileRead(EquatableArray<DocMember> Members, EquatableArray<ClaimsFileProblem> Problems)
{
    /// <summary>Each namespace a <c>using</c> line above the first member imports, where it is: the binder checks it names one.</summary>
    public EquatableArray<ClaimsImport> Imports { get; init; } = EquatableArray<ClaimsImport>.Empty;

    /// <summary>A file with no text: nothing read.</summary>
    public static ClaimsFileRead Empty { get; } = new(EquatableArray<DocMember>.Empty, EquatableArray<ClaimsFileProblem>.Empty);
}

/// <summary>A namespace a <c>.claims</c> file imports with a <c>using</c> line, and where the line is.</summary>
/// <param name="Namespace">The namespace as written, such as <c>NodaTime.Text</c>.</param>
/// <param name="Spot">The line.</param>
internal sealed record ClaimsImport(string Namespace, SourceSpot Spot);

/// <summary>A <c>.claims</c> file line the binder can't read: what is wrong, its whole message, and where it is.</summary>
/// <param name="Kind">What is wrong, which the generator reports as its code.</param>
/// <param name="Message">The whole message.</param>
/// <param name="Spot">The line, and the column its text starts at.</param>
internal sealed record ClaimsFileProblem(ClaimsFileProblemKind Kind, string Message, SourceSpot Spot);

/// <summary>What is wrong with a <c>.claims</c> file line.</summary>
internal enum ClaimsFileProblemKind
{
    /// <summary>The line names no member: a type, field or event header, a margin line that is no ID, a claim under no header (PM0529).</summary>
    NoMember,

    /// <summary>An indented line that is neither a claim nor a definition: a claims file has no prose (PM0530).</summary>
    NotAClaim,
}

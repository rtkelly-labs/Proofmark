namespace Proofmark.Backends.Running;

/// <summary>A claims file as the engine takes it, split into lines by whoever read it.</summary>
/// <param name="Path">The file, for results.</param>
/// <param name="Usings">What each <c>using</c> line names.</param>
/// <param name="Blocks">Each member's block.</param>
internal sealed record ClaimsSource(string Path, IReadOnlyList<string> Usings, IReadOnlyList<ClaimsSourceBlock> Blocks);

/// <summary>A member's header and the claims and definitions under it.</summary>
internal sealed record ClaimsSourceBlock(string Header, IReadOnlyList<ClaimsSourceLine> Lines)
{
    /// <summary>The parameter types of the declaration its comment is on, each in every way it may be read, since only the
    /// language knows whether <c>unsigned size</c> names its parameter; null for a claims file or a page.</summary>
    public IReadOnlyList<IReadOnlyList<string>>? Declared { get; init; }
}

/// <summary>One claim or definition.</summary>
/// <param name="Number">Its line in the file, from 1.</param>
/// <param name="Column">The column its text starts at, from 1.</param>
/// <param name="Text">Its text.</param>
/// <param name="Refused">Whether its syntax is already refused, so it is not run.</param>
internal sealed record ClaimsSourceLine(int Number, int Column, string Text, bool Refused);

/// <summary>What became of a claim.</summary>
internal enum ClaimOutcome
{
    /// <summary>It ran and holds.</summary>
    Passed,

    /// <summary>It ran and does not hold.</summary>
    Failed,

    /// <summary>It can't be run as written.</summary>
    Refused,
}

/// <summary>One claim's result.</summary>
/// <param name="Path">The file.</param>
/// <param name="Line">The claim's line.</param>
/// <param name="Column">The claim's column.</param>
/// <param name="Member">The header it is under.</param>
/// <param name="Claim">Its text.</param>
/// <param name="Outcome">What became of it.</param>
/// <param name="Code">The <c>PMxxxx</c> code, when it did not pass.</param>
/// <param name="Message">Why, when it did not pass.</param>
internal sealed record ClaimResult(string Path, int Line, int Column, string Member, string Claim, ClaimOutcome Outcome, string? Code, string? Message);

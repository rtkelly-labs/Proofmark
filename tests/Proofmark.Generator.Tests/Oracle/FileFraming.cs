extern alias ClaimOracleTests;

using ClaimOracleTests::Proofmark.Claims.Tests.Oracle;
using Microsoft.CodeAnalysis.Text;
using Proofmark.Expressions;
using Proofmark.Generator.DocClaims;
using Proofmark.Generator.Model;

namespace Proofmark.Generator.Tests.Oracle;

internal sealed class FileFraming : IFramingParser
{
    private readonly ProductionFraming _production = new();

    public Frame Parse(string text, Host host)
    {
        if (host != Host.Claims)
        {
            return _production.Parse(text, host);
        }

        var frame = Frame.Empty();
        var source = SourceText.From(text);
        var file = ClaimsFile.Read("sample.claims", source, default);
        static Position At(SourceSpot spot) => new(spot.Line, spot.Column);
        foreach (var import in file.Imports)
        {
            frame.Slices.Add(new("using", import.Namespace, At(import.Spot)));
        }

        foreach (var member in file.Members)
        {
            frame.Slices.Add(new("header", member.DocId, At(member.Spot)));
            foreach (var line in member.Blocks.Single().Lines)
            {
                frame.Slices.Add(new("line", line.Text, At(line.Spot)));
            }
        }
        foreach (var problem in file.Problems)
        {
            int p = source.Lines[problem.Spot.Line - 1].Start + problem.Spot.Column - 1;
            frame.Diagnostics.Add(new(problem.Kind == ClaimsFileProblemKind.NoMember ? "PM0529" : "PM0530",
                new(p, p), At(problem.Spot)));
        }
        return frame;
    }
}

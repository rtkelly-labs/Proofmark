using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Proofmark.Tool.Claims;
using Proofmark.Tool.Shell;

namespace Proofmark.Tool.Commands;

/// <summary>What <c>proofmark check --format json</c> writes.</summary>
/// <param name="Diagnostics">Each diagnostic, in file and line order.</param>
/// <param name="Errors">How many are errors.</param>
/// <param name="Warnings">How many are warnings.</param>
/// <param name="Built">Each project built to bind its claims, as shown.</param>
/// <param name="Parsed">Each file only parsed, never bound, as shown.</param>
internal sealed record CheckReport(IReadOnlyList<CheckDiagnostic> Diagnostics, int Errors, int Warnings, IReadOnlyList<string> Built, IReadOnlyList<string> Parsed);

/// <summary>One diagnostic of <see cref="CheckReport"/>, its file as shown.</summary>
internal sealed record CheckDiagnostic(string File, int Line, int Column, string Severity, string Code, string Message, bool Bound)
{
    public static CheckDiagnostic Of(ToolDiagnostic diagnostic, ToolContext context) =>
        new(context.Show(diagnostic.File), diagnostic.Line, diagnostic.Column, diagnostic.Severity, diagnostic.Code, diagnostic.Message, diagnostic.Bound);
}

/// <summary>The tool's JSON, generated at compile time: no reflection, so NativeAOT keeps it.</summary>
[JsonSerializable(typeof(CheckReport))]
internal sealed partial class ToolJson : JsonSerializerContext
{
    /// <summary>Indented, camel-cased, and with quotes and arrows written as themselves (<c>'</c>, <c>--&gt;</c>), not
    /// <c>\u0027</c>: the output is read by people and parsers, never embedded in HTML.</summary>
    public static ToolJson Readable { get; } = new(new JsonSerializerOptions
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });
}

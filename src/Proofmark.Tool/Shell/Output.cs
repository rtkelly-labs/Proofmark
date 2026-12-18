namespace Proofmark.Tool.Shell;

/// <summary>How commands write: their results to the output, a usage error to the error stream with exit code 2.</summary>
internal static class Output
{
    /// <summary>Writes a usage error and the help it concerns to the error stream, and gives exit code 2.</summary>
    public static int Usage(ToolContext context, string error, string help)
    {
        context.Error.WriteLine($"proofmark: {error}");
        context.Error.WriteLine();
        context.Error.WriteLine(help);
        return 2;
    }

    /// <summary>Writes <paramref name="text"/> and a line ending to the output.</summary>
    public static async Task Write(ToolContext context, string text, CancellationToken cancellationToken) =>
        await context.Out.WriteAsync((text + "\n").AsMemory(), cancellationToken).ConfigureAwait(false);
}

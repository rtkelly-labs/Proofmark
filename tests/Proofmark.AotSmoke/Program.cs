using Proofmark;

// The exit code is the result: Console.WriteLine is a banned API, and success needs no output.
if (!string.Equals(ProofmarkInfo.Name, "Proofmark", StringComparison.Ordinal))
{
    Console.Error.WriteLine($"Unexpected product name: {ProofmarkInfo.Name}");
    return 1;
}

return 0;

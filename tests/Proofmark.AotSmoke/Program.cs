using Proofmark;

if (!string.Equals(ProofmarkInfo.Name, "Proofmark", StringComparison.Ordinal))
{
    Console.Error.WriteLine($"Unexpected product name: {ProofmarkInfo.Name}");
    return 1;
}

Console.WriteLine($"{ProofmarkInfo.Name} NativeAOT smoke check passed.");
return 0;

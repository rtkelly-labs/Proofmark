using System.Text;
using Proofmark.Fuzz;
using SharpFuzz;

// Proofmark.Fuzz <target>                      one libFuzzer target, run by libfuzzer-dotnet --target_arg=<target>
// Proofmark.Fuzz replay <target> <path>...     runs files (or every file in a folder) through a target's oracle
// Proofmark.Fuzz seed <repo> <out>             writes the seed corpus of every target from the vendored data and suites
if (args is [var name] && Targets.Find(name) is { } target)
{
    Fuzzer.LibFuzzer.Run(bytes => target.Check(bytes));
    return 0;
}

if (args is ["replay", var replayed, .. var paths] && paths.Length > 0 && Targets.Find(replayed) is { } replay)
{
    return Replay.Run(replay, paths);
}

if (args is ["seed", var repo, var output])
{
    return Seeds.Write(repo, output);
}

var usage = new StringBuilder()
    .AppendLine("usage: Proofmark.Fuzz <target> | replay <target> <path>... | seed <repo> <out>")
    .Append("targets: ").AppendJoin(", ", Targets.All.Select(static t => t.Name))
    .ToString();
await Console.Error.WriteLineAsync(usage).ConfigureAwait(false);
return 2;

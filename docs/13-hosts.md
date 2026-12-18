# Hosts

A host reads claims out of another file format, through `Proofmark.Hosting`: it maps each piece of claim text back to
its place in the document.

## A host

A host names the files it reads, and writes their claims into fragments with a `FragmentWriter`, which keeps each
line's place; a `HostCatalog` picks the host for a document:

```csharp
using System;
using System.Linq;
using System.Threading;
using Proofmark.Expressions;
using Proofmark.Hosting;

namespace Notes;

/// <summary>Reads every line of a .lines file as a claim, but # lines.</summary>
public sealed class LinesHost : IHost
{
    public string Name => "lines";

    public bool Reads(string path) => path.EndsWith(".lines", StringComparison.Ordinal);

    public HostReading Read(HostDocument document, CancellationToken cancellationToken)
    {
        var writer = new FragmentWriter(document.Path, new Position(1, 1));
        foreach (var (line, i) in document.Text.Split('\n').Select((line, i) => (line, i)).Where(static l => !l.line.StartsWith('#')))
        {
            writer.Write(line, new Position(i + 1, 1)).NewLine();
        }

        return new HostReading([writer.ToFragment(FragmentKind.Claims)], []);
    }
}

public static class Reading
{
    /// <code>
    /// "add.lines", "1 --> 1" -- Read() --> "Claims: 1 --> 1\n"
    /// "notes.txt", "1 --> 1" -- Read() --> "PM0901 no host reads 'notes.txt'; the hosts are lines"
    /// </code>
    public static string Read(string path, string text)
    {
        var reading = new HostCatalog([new LinesHost()]).Read(new HostDocument(path, text));
        return reading.Diagnostics.Count > 0
            ? reading.Diagnostics[0].Code + " " + reading.Diagnostics[0].Message
            : reading.Fragments[0].Kind + ": " + reading.Fragments[0].Text;
    }

    /// <code>
    /// "add.lines", "# prices\n1 --> 1", 1 -- Locate() --> "add.lines:2:1"
    /// </code>
    public static string Locate(string path, string text, int line) =>
        new HostCatalog([new LinesHost()]).Read(new HostDocument(path, text)).Fragments[0].Locate(line, 1).ToString();
}
```

## A host that misbehaves

| Code | Cause |
|---|---|
| PM0901 | no host reads the file |
| PM0902 | two hosts read it |
| PM0903 | the host throws |
| PM0904 | the host maps text into another file |

The catalog reports a second host for the same file, a host that throws, and text mapped into another file, each at the
document's first line ([Errors](./12-errors.md)):

```csharp
using System;
using System.Threading;
using Proofmark.Expressions;
using Proofmark.Hosting;

namespace Notes;

public sealed class MoreLines : IHost
{
    public string Name => "more-lines";

    public bool Reads(string path) => path.EndsWith(".lines", StringComparison.Ordinal);

    public HostReading Read(HostDocument document, CancellationToken cancellationToken) => new([], []);
}

public sealed class Broken : IHost
{
    public string Name => "broken";

    public bool Reads(string path) => true;

    public HostReading Read(HostDocument document, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("bug");
}

public sealed class Elsewhere : IHost
{
    public string Name => "elsewhere";

    public bool Reads(string path) => true;

    public HostReading Read(HostDocument document, CancellationToken cancellationToken) =>
        new([new FragmentWriter("other.lines", new Position(1, 1)).Write("1 --> 1", new Position(1, 1)).ToFragment(FragmentKind.Claims)], []);
}

public static class Refusals
{
    /// <code>
    /// "two" -- Refused() --> "PM0902 lines and more-lines each read 'add.lines'; a document has one host, so narrow what all but one of them read"
    /// "broken" -- Refused() --> "PM0903 the broken host failed on 'add.lines'; the fault is in the host, not in the document"
    /// "elsewhere" -- Refused() --> "PM0904 the elsewhere host mapped text to 'other.lines' while reading 'add.lines'; a host maps text into the document it read"
    /// </code>
    public static string Refused(string hosts)
    {
        IHost[] catalog = hosts switch
        {
            "two" => [new LinesHost(), new MoreLines()],
            "broken" => [new Broken()],
            _ => [new Elsewhere()],
        };
        var reading = new HostCatalog(catalog).Read(new HostDocument("add.lines", "1 --> 1"));
        return reading.Diagnostics[0].Code + " " + reading.Diagnostics[0].Message;
    }
}
```

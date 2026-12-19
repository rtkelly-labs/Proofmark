using Proofmark.Expressions;
using Xunit;

namespace Proofmark.Hosting.Tests;

/// <summary>Hosting values snapshot the collections they receive.</summary>
public sealed class Snapshots
{
    private sealed class StubHost : IHost
    {
        public StubHost(string name) => Name = name;

        public string Name { get; }

        public bool Reads(string path) => false;

        public HostReading Read(HostDocument document, CancellationToken cancellationToken) => HostReading.Empty;
    }

    [Fact]
    public void A_reading_copies_fragments_and_diagnostics()
    {
        var fragment = new FragmentWriter("add.yaml", new Position(1, 1))
            .Write("1 ──▶ 1", new Position(1, 1))
            .ToFragment(FragmentKind.Claims);
        var diagnostic = new HostDiagnostic("YH00", "message", new SourceLocation("add.yaml", 1, 1));
        var fragments = new List<HostedFragment> { fragment };
        var diagnostics = new List<HostDiagnostic> { diagnostic };
        var reading = new HostReading(fragments, diagnostics);
        fragments.Clear();
        diagnostics.Clear();

        Assert.Same(fragment, Assert.Single(reading.Fragments));
        Assert.Same(diagnostic, Assert.Single(reading.Diagnostics));
        Assert.True(reading.Fragments is ICollection<HostedFragment> { IsReadOnly: true });
        Assert.True(reading.Diagnostics is ICollection<HostDiagnostic> { IsReadOnly: true });
    }

    [Fact]
    public void A_catalogue_copies_its_hosts()
    {
        var hosts = new List<IHost> { new StubHost("h1") };
        var catalog = new HostCatalog(hosts);
        hosts.Clear();

        Assert.Equal(["h1"], catalog.Hosts.Select(static host => host.Name));
        Assert.True(catalog.Hosts is ICollection<IHost> { IsReadOnly: true });
    }

    [Fact]
    public void A_source_map_copies_its_segments()
    {
        var segments = new List<SourceMap.Segment> { new(1, 1, 10, 5, 3) };
        var map = new SourceMap("add.yaml", new Position(1, 1), segments);
        segments.Clear();

        Assert.Equal(new SourceLocation("add.yaml", 10, 7), map.Locate(1, 3));
    }
}

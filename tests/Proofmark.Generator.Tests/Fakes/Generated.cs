using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Proofmark.Generator.Fakes;
using Proofmark.Generator.Model;
using Proofmark.Generator.Tests.Wiring;
using Proofmark.Generator.Wiring;
using Proofmark.Testing.Fakes;
using Xunit;

namespace Proofmark.Generator.Tests.Fakes;

/// <summary>Builds fakes the way the generator does, then compiles, loads and makes them.</summary>
internal static class Generated
{
    private static readonly Compilation Shop = Sources.Compile([], MetadataReference.CreateFromFile(typeof(Generated).Assembly.Location));

    /// <summary>The shape of one of this assembly's interfaces.</summary>
    public static FakeShape Shape<T>(string name) =>
        FakeShape.Read(Shop.GetTypeByMetadataName(typeof(T).FullName!)!, name, CancellationToken.None);

    /// <summary><c>Stock("tea") == 0</c>, bound to the shape's <c>Stock</c>.</summary>
    public static FakeAnswer Given(FakeShape shape, string member, string value, params string[] arguments) =>
        new(
            shape.Members.Single(candidate => candidate.Name == member),
            EquatableArray.From(arguments),
            value,
            shape.Members.Single(candidate => candidate.Name == member).Accessor == FakeAccessor.Get ? member : $"{member}({string.Join(", ", arguments)})",
            value,
            null);

    public static FakeOutput Emit(FakeShape shape, string name, params FakeAnswer[] answers) =>
        FakeEmitter.Emit(new FakeSpec("Shop.Tests", "Fake", name, shape, EquatableArray.From(answers)));

    /// <summary>Compiles the fake with warnings as errors, loads it and makes one.</summary>
    public static T Make<T>(FakeOutput output)
    {
        Assert.Empty(output.Diagnostics);
        var compilation = Sources.Compile([output.Source!], MetadataReference.CreateFromFile(typeof(Generated).Assembly.Location));
        using var image = new MemoryStream();
        var result = compilation.Emit(image);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        image.Position = 0;
        var type = AssemblyLoadContext.Default.LoadFromStream(image).GetTypes().Single();
        return (T)Activator.CreateInstance(type)!;
    }

    public static FakeRecord Calls(object fake) => (FakeRecord)fake.GetType().GetProperty("Calls")!.GetValue(fake)!;
}

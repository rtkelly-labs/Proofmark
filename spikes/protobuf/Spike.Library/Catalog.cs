using Google.Protobuf;
using Google.Protobuf.Reflection;
using Google.Protobuf.WellKnownTypes;

namespace Spike;

/// <summary>Every descriptor the spike knows: the well-known types, plus cel-spec's test messages once generated.</summary>
public static partial class Catalog
{
    static Catalog()
    {
        var files = new List<FileDescriptor>
        {
            AnyReflection.Descriptor, StructReflection.Descriptor, WrappersReflection.Descriptor,
            TimestampReflection.Descriptor, DurationReflection.Descriptor, EmptyReflection.Descriptor,
            FieldMaskReflection.Descriptor, DescriptorReflection.Descriptor,
        };
        AddTestTypes(files);
        Files = files;
        Registry = TypeRegistry.FromFiles(files.ToArray());
        Extensions = new ExtensionRegistry();
        foreach (var extension in files.SelectMany(AllExtensions))
        {
            Extensions.Add(extension.Extension);
        }
    }

    public static IReadOnlyList<FileDescriptor> Files { get; }

    public static TypeRegistry Registry { get; }

    public static ExtensionRegistry Extensions { get; }

    public static bool HasTestTypes => Registry.Find("cel.expr.conformance.proto3.TestAllTypes") is not null;

    public static MessageDescriptor? Find(string fullName) => Registry.Find(fullName);

    /// <summary>A new, empty message of a type known only by its descriptor.</summary>
    public static IMessage New(MessageDescriptor descriptor) =>
        descriptor.Parser.WithExtensionRegistry(Extensions).ParseFrom(ByteString.Empty);

    public static IEnumerable<FieldDescriptor> AllExtensions(FileDescriptor file) =>
        file.Extensions.UnorderedExtensions.Concat(Nested(file.MessageTypes).SelectMany(m => m.Extensions.UnorderedExtensions));

    private static IEnumerable<MessageDescriptor> Nested(IEnumerable<MessageDescriptor> messages) =>
        messages.SelectMany(m => new[] { m }.Concat(Nested(m.NestedTypes)));

    static partial void AddTestTypes(List<FileDescriptor> files);
}

using Google.Protobuf.Reflection;

namespace Spike;

/// <summary>The only place that names generated types: everything else finds them by descriptor.</summary>
public static partial class Catalog
{
    static partial void AddTestTypes(List<FileDescriptor> files)
    {
        files.Add(Cel.Expr.Conformance.Proto3.TestAllTypesReflection.Descriptor);
        files.Add(Cel.Expr.Conformance.Proto2.TestAllTypesReflection.Descriptor);
        files.Add(Cel.Expr.Conformance.Proto2.TestAllTypesExtensionsReflection.Descriptor);
    }
}

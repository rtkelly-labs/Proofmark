using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Proofmark.Tool.Optimising;

/// <summary>
/// What each source line of a compiled assembly binds, read from its IL and its portable PDB: every member and type an
/// instruction names (a call, a constructor, a field, a <c>typeof</c>, a cast), credited to the line its sequence point
/// gives. A generated test carries <c>#line</c> directives, so its instructions, those of its lambdas and of its async
/// state machine included, are credited to the claim's own line in its <c>.claims</c> file. The methods and fields of
/// compiler-generated types (closures, lambdas, state machines) are how C# compiled a claim, not what it binds, so they
/// are left out.
/// <code>
/// Period.claims:6   NodaTime.LocalDateTime::.ctor(Int32, Int32, …)  NodaTime.Period::Between(…)  NodaTime.Period::FromDays(…)  …
/// </code>
/// </summary>
internal static class AssemblyFacts
{
    // The opcodes whose operand is a metadata token naming a member or a type.
    private static readonly HashSet<ILOpCode> Tokens =
    [
        ILOpCode.Call, ILOpCode.Callvirt, ILOpCode.Newobj, ILOpCode.Ldtoken, ILOpCode.Ldftn, ILOpCode.Ldvirtftn, ILOpCode.Jmp,
        ILOpCode.Ldfld, ILOpCode.Ldsfld, ILOpCode.Ldflda, ILOpCode.Ldsflda, ILOpCode.Stfld, ILOpCode.Stsfld,
        ILOpCode.Box, ILOpCode.Unbox, ILOpCode.Unbox_any, ILOpCode.Castclass, ILOpCode.Isinst, ILOpCode.Newarr, ILOpCode.Initobj,
        ILOpCode.Constrained, ILOpCode.Ldobj, ILOpCode.Stobj, ILOpCode.Cpobj, ILOpCode.Ldelema, ILOpCode.Ldelem, ILOpCode.Stelem,
        ILOpCode.Sizeof, ILOpCode.Mkrefany, ILOpCode.Refanyval,
    ];

    // The size of every other opcode's operand; switch's is a count and that many targets.
    private static readonly Dictionary<ILOpCode, int> OperandSizes = new[]
    {
        (1, new[]
        {
            ILOpCode.Ldarg_s, ILOpCode.Ldarga_s, ILOpCode.Starg_s, ILOpCode.Ldloc_s, ILOpCode.Ldloca_s, ILOpCode.Stloc_s,
            ILOpCode.Ldc_i4_s, ILOpCode.Unaligned, ILOpCode.Br_s, ILOpCode.Brfalse_s, ILOpCode.Brtrue_s,
            ILOpCode.Beq_s, ILOpCode.Bge_s, ILOpCode.Bgt_s, ILOpCode.Ble_s, ILOpCode.Blt_s, ILOpCode.Bne_un_s, ILOpCode.Bge_un_s,
            ILOpCode.Bgt_un_s, ILOpCode.Ble_un_s, ILOpCode.Blt_un_s, ILOpCode.Leave_s,
        }),
        (2, [ILOpCode.Ldarg, ILOpCode.Ldarga, ILOpCode.Starg, ILOpCode.Ldloc, ILOpCode.Ldloca, ILOpCode.Stloc]),
        (4, [
            ILOpCode.Ldc_i4, ILOpCode.Ldc_r4, ILOpCode.Ldstr, ILOpCode.Calli, ILOpCode.Br, ILOpCode.Brfalse, ILOpCode.Brtrue,
            ILOpCode.Beq, ILOpCode.Bge, ILOpCode.Bgt, ILOpCode.Ble, ILOpCode.Blt, ILOpCode.Bne_un, ILOpCode.Bge_un, ILOpCode.Bgt_un,
            ILOpCode.Ble_un, ILOpCode.Blt_un, ILOpCode.Leave,
        ]),
        (8, [ILOpCode.Ldc_i8, ILOpCode.Ldc_r8]),
    }.SelectMany(static sized => sized.Item2.Select(op => (op, sized.Item1))).ToDictionary(static pair => pair.op, static pair => pair.Item2);

    /// <summary>
    /// Each source line the assembly at <paramref name="assembly"/> has code for, keyed by its document's path and line,
    /// with what that code names, in order. Its portable PDB is the file beside it with the extension .pdb.
    /// </summary>
    public static IReadOnlyDictionary<(string Document, int Line), IReadOnlyList<string>> Read(string assembly)
    {
        using var file = File.OpenRead(assembly);
        using var pe = new PEReader(file);
        using var pdbFile = File.OpenRead(Path.ChangeExtension(assembly, ".pdb"));
        using var symbols = MetadataReaderProvider.FromPortablePdbStream(pdbFile, MetadataStreamOptions.LeaveOpen);
        var metadata = pe.GetMetadataReader();
        var pdb = symbols.GetMetadataReader();
        var names = new SignatureNames(metadata);
        var facts = new Dictionary<(string, int), List<string>>();
        foreach (var handle in metadata.MethodDefinitions)
        {
            var method = metadata.GetMethodDefinition(handle);
            var points = pdb.GetMethodDebugInformation(handle.ToDebugInformationHandle()).GetSequencePoints().ToList();
            if (points.Count == 0)
            {
                continue;
            }

            var il = pe.GetMethodBody(method.RelativeVirtualAddress).GetILReader();
            var (next, at) = (0, ((string, int)?)null);
            while (il.RemainingBytes > 0)
            {
                for (; next < points.Count && points[next].Offset <= il.Offset; next++)
                {
                    at = points[next].IsHidden ? null : (pdb.GetString(pdb.GetDocument(points[next].Document).Name), points[next].StartLine);
                }

                var op = OpCode(ref il);
                string? named;
                if (op == ILOpCode.Switch)
                {
                    il.Offset += 4 * il.ReadInt32();
                    continue;
                }

                if (!Tokens.Contains(op))
                {
                    var literal = Literal(op, ref il, metadata);
                    if (literal is null)
                    {
                        il.Offset += OperandSizes.GetValueOrDefault(op);
                    }

                    named = literal;
                }
                else
                {
                    named = names.Of(MetadataTokens.EntityHandle(il.ReadInt32()));
                }

                if (at is { } line && named is not null)
                {
                    facts[line] = [.. facts.GetValueOrDefault(line) ?? [], named];
                }
            }
        }

        return facts.ToDictionary(static pair => pair.Key, static pair => (IReadOnlyList<string>)pair.Value);
    }

    /// <summary>The constant an instruction loads, as its text, reading its operand: a const field or an enum member is
    /// compiled to its value, so a rewrite that named another constant shows only here. Null for any other instruction,
    /// whose operand is left unread.</summary>
    private static string? Literal(ILOpCode op, ref BlobReader il, MetadataReader metadata) => op switch
    {
        >= ILOpCode.Ldc_i4_m1 and <= ILOpCode.Ldc_i4_8 => FormattableString.Invariant($"ldc {(int)op - (int)ILOpCode.Ldc_i4_0}"),
        ILOpCode.Ldc_i4_s => FormattableString.Invariant($"ldc {il.ReadSByte()}"),
        ILOpCode.Ldc_i4 => FormattableString.Invariant($"ldc {il.ReadInt32()}"),
        ILOpCode.Ldc_i8 => FormattableString.Invariant($"ldc {il.ReadInt64()}L"),
        ILOpCode.Ldc_r4 => FormattableString.Invariant($"ldc {il.ReadSingle():R}f"),
        ILOpCode.Ldc_r8 => FormattableString.Invariant($"ldc {il.ReadDouble():R}d"),
        ILOpCode.Ldstr => $"ldstr \"{metadata.GetUserString(MetadataTokens.UserStringHandle(il.ReadInt32() & 0xFFFFFF))}\"",
        ILOpCode.Ldnull => "ldnull",
        _ => null,
    };

    private static ILOpCode OpCode(ref BlobReader il)
    {
        var first = il.ReadByte();
        return first == 0xFE ? (ILOpCode)(0xFE00 | il.ReadByte()) : (ILOpCode)first;
    }

    /// <summary>The names of what tokens point at: a type with its namespace and nesting, a member as its type, name and
    /// signature; null for a method or field the compiler made up.</summary>
    internal sealed class SignatureNames(MetadataReader metadata) : ISignatureTypeProvider<string, object?>
    {
        public string? Of(EntityHandle handle) => handle.Kind switch
        {
            HandleKind.TypeDefinition => Definition((TypeDefinitionHandle)handle),
            HandleKind.TypeReference => Reference((TypeReferenceHandle)handle),
            HandleKind.TypeSpecification => Specification((TypeSpecificationHandle)handle),
            HandleKind.MethodDefinition => Method((MethodDefinitionHandle)handle),
            HandleKind.FieldDefinition => Field((FieldDefinitionHandle)handle),
            HandleKind.MemberReference => Member((MemberReferenceHandle)handle),
            _ => Instantiated((MethodSpecificationHandle)handle),
        };

        private string? Method(MethodDefinitionHandle handle)
        {
            var method = metadata.GetMethodDefinition(handle);
            var name = metadata.GetString(method.Name);
            return Generated(method.GetDeclaringType()) || name.StartsWith('<')
                ? null
                : $"{Definition(method.GetDeclaringType())}::{name}{Signature(method.DecodeSignature(this, null))}";
        }

        private string? Field(FieldDefinitionHandle handle)
        {
            var field = metadata.GetFieldDefinition(handle);
            var name = metadata.GetString(field.Name);
            return Generated(field.GetDeclaringType()) || name.StartsWith('<')
                ? null
                : $"{Definition(field.GetDeclaringType())}::{name}:{field.DecodeSignature(this, null)}";
        }

        private string Member(MemberReferenceHandle handle)
        {
            var member = metadata.GetMemberReference(handle);
            var shape = member.GetKind() == MemberReferenceKind.Method
                ? Signature(member.DecodeMethodSignature(this, null))
                : $":{member.DecodeFieldSignature(this, null)}";
            return $"{Of(member.Parent)}::{metadata.GetString(member.Name)}{shape}";
        }

        private string? Instantiated(MethodSpecificationHandle handle)
        {
            var specification = metadata.GetMethodSpecification(handle);
            return Of(specification.Method) is { } method
                ? $"{method}<{string.Join(", ", specification.DecodeSignature(this, null))}>"
                : null;
        }

        private string Specification(TypeSpecificationHandle handle) => metadata.GetTypeSpecification(handle).DecodeSignature(this, null);

        private static string Signature(MethodSignature<string> signature) =>
            $"{(signature.GenericParameterCount > 0 ? $"`{signature.GenericParameterCount}" : "")}({string.Join(", ", signature.ParameterTypes)}):{signature.ReturnType}";

        // A closure, a lambda's class, a state machine, or a type inside one: its name or an enclosing one's starts with '<'.
        private bool Generated(TypeDefinitionHandle handle) => Definition(handle).Contains('<', StringComparison.Ordinal);

        private string Definition(TypeDefinitionHandle handle)
        {
            var type = metadata.GetTypeDefinition(handle);
            var declaring = type.GetDeclaringType();
            var name = metadata.GetString(type.Name);
            return declaring.IsNil ? Qualified(metadata.GetString(type.Namespace), name) : $"{Definition(declaring)}+{name}";
        }

        private string Reference(TypeReferenceHandle handle)
        {
            var type = metadata.GetTypeReference(handle);
            var name = metadata.GetString(type.Name);
            return type.ResolutionScope.Kind == HandleKind.TypeReference
                ? $"{Reference((TypeReferenceHandle)type.ResolutionScope)}+{name}"
                : Qualified(metadata.GetString(type.Namespace), name);
        }

        private static string Qualified(string ns, string name) => ns.Length == 0 ? name : $"{ns}.{name}";

        public string GetArrayType(string elementType, ArrayShape shape) => $"{elementType}[{new string(',', shape.Rank - 1)}]";

        public string GetByReferenceType(string elementType) => $"{elementType}&";

        public string GetFunctionPointerType(MethodSignature<string> signature) => $"delegate*{Signature(signature)}";

        public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) => $"{genericType}<{string.Join(", ", typeArguments)}>";

        public string GetGenericMethodParameter(object? genericContext, int index) => $"!!{index}";

        public string GetGenericTypeParameter(object? genericContext, int index) => $"!{index}";

        public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => $"{unmodifiedType} {(isRequired ? "modreq" : "modopt")}({modifier})";

        public string GetPinnedType(string elementType) => $"{elementType} pinned";

        public string GetPointerType(string elementType) => $"{elementType}*";

        // Every primitive is a System type: named as a type reference names it, System.Int32.
        public string GetPrimitiveType(PrimitiveTypeCode typeCode) => $"System.{typeCode}";

        public string GetSZArrayType(string elementType) => $"{elementType}[]";

        public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => Definition(handle);

        public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) => Reference(handle);

        public string GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind) => Specification(handle);
    }
}

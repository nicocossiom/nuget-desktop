using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace NuGetDesktop;

public record TypeEntry(string Namespace, string Name, int Row, bool Visible, string Kind);
public record ResourceEntry(string Name, long Offset)
{
    public override string ToString() => Name;
}

public static partial class BinaryBrowser
{
    static PEReader Open(Archive archive, string path) => new(new MemoryStream(archive.Read(path, 32 << 20)));

    public static TypeEntry[] Types(Archive archive, string path)
    {
        using var pe = Open(archive, path);
        var md = pe.GetMetadataReader();
        return md.TypeDefinitions.Take(20000).Select(h =>
        {
            var t = md.GetTypeDefinition(h);
            var parent = t;
            for (int i = 0; i < 32 && !parent.GetDeclaringType().IsNil; i++)
                parent = md.GetTypeDefinition(parent.GetDeclaringType());
            return new TypeEntry(md.GetString(parent.Namespace), md.GetString(t.Name), MetadataTokens.GetRowNumber(h), Visible(md, h), Kind(md, t));
        }).ToArray();
    }

    public static IEnumerable<string> Members(Archive archive, string path, int row)
    {
        using var pe = Open(archive, path);
        var md = pe.GetMetadataReader();
        var t = md.GetTypeDefinition(MetadataTokens.TypeDefinitionHandle(row));
        var names = new Names();
        string Name(EntityHandle h) => h.Kind switch
        {
            HandleKind.TypeDefinition => names.GetTypeFromDefinition(md, (TypeDefinitionHandle)h, 0),
            HandleKind.TypeReference => names.GetTypeFromReference(md, (TypeReferenceHandle)h, 0),
            HandleKind.TypeSpecification => names.GetTypeFromSpecification(md, 0, (TypeSpecificationHandle)h, 0),
            _ => "?"
        };
        yield return t.Attributes.ToString();
        if (!t.BaseType.IsNil) yield return ": " + Name(t.BaseType);
        foreach (var h in t.GetInterfaceImplementations()) yield return ": " + Name(md.GetInterfaceImplementation(h).Interface);
        string Access(MethodDefinitionHandle h) => h.IsNil ? "" :
            (md.GetMethodDefinition(h).Attributes & MethodAttributes.MemberAccessMask) switch
            {
                MethodAttributes.Assembly => "internal ",
                MethodAttributes.Family => "protected ",
                MethodAttributes.FamORAssem => "protected internal ",
                MethodAttributes.FamANDAssem => "private protected ",
                MethodAttributes.Public => "public ",
                _ => "private "
            };
        foreach (var h in t.GetProperties())
        {
            var p = md.GetPropertyDefinition(h);
            var a = p.GetAccessors();
            var sig = p.DecodeSignature(names, 0);
            var index = sig.ParameterTypes.Length == 0 ? "" : "[" + string.Join(", ", sig.ParameterTypes) + "]";
            yield return $"{sig.ReturnType} {md.GetString(p.Name)}{index} {{ " +
                (a.Getter.IsNil ? "" : Access(a.Getter) + "get; ") + (a.Setter.IsNil ? "" : Access(a.Setter) + "set; ") + "}";
        }
        foreach (var h in t.GetMethods())
        {
            var m = md.GetMethodDefinition(h);
            var sig = m.DecodeSignature(names, 0);
            var generic = sig.GenericParameterCount == 0 ? "" : "<" + string.Join(", ", m.GetGenericParameters().Select(x => md.GetString(md.GetGenericParameter(x).Name))) + ">";
            yield return Access(h) + (m.Attributes.HasFlag(MethodAttributes.Static) ? "static " : "") +
                $"{sig.ReturnType} {md.GetString(m.Name)}{generic}({string.Join(", ", sig.ParameterTypes)})";
        }
    }

    public static ResourceEntry[] Resources(Archive archive, string path)
    {
        using var pe = Open(archive, path);
        var md = pe.GetMetadataReader();
        return md.ManifestResources.Select(md.GetManifestResource).Where(r => r.Implementation.IsNil)
            .Take(4096).Select(r => new ResourceEntry(md.GetString(r.Name), r.Offset)).ToArray();
    }

    public static byte[] Resource(Archive archive, string path, ResourceEntry entry)
    {
        using var pe = Open(archive, path);
        var dir = pe.PEHeaders.CorHeader!.ResourcesDirectory;
        int offset = checked((int)entry.Offset);
        if (offset < 0 || offset > dir.Size - 4) throw new InvalidDataException();
        var blob = pe.GetSectionData(dir.RelativeVirtualAddress).GetReader(offset, dir.Size - offset);
        int size = blob.ReadInt32();
        if (size < 0 || size > blob.RemainingBytes || size > 32 << 20) throw new InvalidDataException();
        return blob.ReadBytes(size);
    }

    sealed class Names(bool qualified = false, bool csharp = false) : ISignatureTypeProvider<string, int>
    {
        public string GetTypeFromReference(MetadataReader md, TypeReferenceHandle h, byte k)
        {
            var r = md.GetTypeReference(h);
            var name = md.GetString(r.Name);
            if (!qualified) return name;
            for (int i = 0; i < 64 && r.ResolutionScope.Kind == HandleKind.TypeReference; i++)
            {
                r = md.GetTypeReference((TypeReferenceHandle)r.ResolutionScope);
                name = md.GetString(r.Name) + "." + name;
            }
            return r.Namespace.IsNil ? name : md.GetString(r.Namespace) + "." + name;
        }
        public string GetTypeFromDefinition(MetadataReader md, TypeDefinitionHandle h, byte k) => qualified ? Full(md, h) : md.GetString(md.GetTypeDefinition(h).Name);
        public string GetTypeFromSpecification(MetadataReader md, int depth, TypeSpecificationHandle h, byte k) =>
            depth >= 12 ? "…" : md.GetTypeSpecification(h).DecodeSignature(this, depth + 1);
        public string GetPrimitiveType(PrimitiveTypeCode c) => !csharp ? (qualified ? "System." : "") + c : c switch
        {
            PrimitiveTypeCode.Int32 => "int",
            PrimitiveTypeCode.UInt32 => "uint",
            PrimitiveTypeCode.Int64 => "long",
            PrimitiveTypeCode.Int16 => "short",
            PrimitiveTypeCode.Boolean => "bool",
            PrimitiveTypeCode.Single => "float",
            PrimitiveTypeCode.UInt16 => "ushort",
            PrimitiveTypeCode.UInt64 => "ulong",
            _ => c.ToString().ToLowerInvariant()
        };
        public string GetArrayType(string t, ArrayShape s) => t + "[" + new string(',', Math.Clamp(s.Rank - 1, 0, 32)) + "]";
        public string GetByReferenceType(string t) => qualified ? t + "&" : "ref " + t;
        public string GetFunctionPointerType(MethodSignature<string> s) => "delegate*";
        public string GetGenericInstantiation(string t, ImmutableArray<string> args) => qualified ? t.Split('`')[0] + "{" + string.Join(",", args) + "}" : t.Split('`')[0] + "<" + string.Join(", ", args) + ">";
        public string[] MethodParameters { get; set; } = [];
        public string[] TypeParameters { get; set; } = [];
        public string GetGenericMethodParameter(int c, int i) => MethodParameters.ElementAtOrDefault(i) ?? (qualified ? "``" : "!!") + i;
        public string GetGenericTypeParameter(int c, int i) => TypeParameters.ElementAtOrDefault(i) ?? (qualified ? "`" : "!") + i;
        public string GetModifiedType(string m, string t, bool required) => t;
        public string GetPinnedType(string t) => t;
        public string GetPointerType(string t) => t + "*";
        public string GetSZArrayType(string t) => t + "[]";
    }
}

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Xml;
using System.Xml.Linq;

namespace NuGetDesktop;

public record ApiItem(string Kind, string Name, string Signature, string DocId, bool Visible, string Contract);

public static partial class BinaryBrowser
{
    static string Full(MetadataReader md, TypeDefinitionHandle handle, int depth = 0)
    {
        if (depth > 64) throw new InvalidDataException();
        var type = md.GetTypeDefinition(handle);
        var parent = type.GetDeclaringType();
        var prefix = parent.IsNil ? md.GetString(type.Namespace) : Full(md, parent, depth + 1);
        return (prefix.Length == 0 ? "" : prefix + ".") + md.GetString(type.Name);
    }

    static bool Visible(MetadataReader md, TypeDefinitionHandle h, int depth = 0)
    {
        if (depth > 64) return false;
        var t = md.GetTypeDefinition(h);
        if (md.GetString(t.Name).StartsWith('<')) return false;
        return (t.Attributes & TypeAttributes.VisibilityMask) switch
        {
            TypeAttributes.Public => true,
            TypeAttributes.NestedPublic or TypeAttributes.NestedFamily or TypeAttributes.NestedFamORAssem =>
                Visible(md, t.GetDeclaringType(), depth + 1),
            _ => false
        };
    }

    static string Kind(MetadataReader md, TypeDefinition t)
    {
        if (t.Attributes.HasFlag(TypeAttributes.Interface)) return "interface";
        if (t.BaseType.Kind != HandleKind.TypeReference) return "class";
        return md.GetString(md.GetTypeReference((TypeReferenceHandle)t.BaseType).Name) switch
        {
            "Enum" => "enum",
            "ValueType" => "struct",
            "MulticastDelegate" => "delegate",
            _ => "class"
        };
    }

    public static Dictionary<string, string> Documentation(Archive archive, string path)
    {
        var result = new Dictionary<string, string>();
        var xml = archive.Files.FirstOrDefault(x => x.Equals(Path.ChangeExtension(path, ".xml"), StringComparison.OrdinalIgnoreCase));
        if (xml == null) return result;
        try
        {
            using var input = new MemoryStream(archive.Read(xml, 8 << 20));
            using var reader = XmlReader.Create(input, new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 8 << 20 });
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element || reader.Name != "member" || reader.GetAttribute("name") is not string key) continue;
                using var subtree = reader.ReadSubtree();
                var member = XElement.Load(subtree);
                foreach (var tag in member.Descendants().Where(x => x.Name.LocalName is "see" or "paramref" or "typeparamref").ToList())
                    tag.ReplaceWith(new XText((string?)tag.Attribute("name") ?? (string?)tag.Attribute("cref") ?? tag.Value));
                result[key] = string.Join("\n", member.Elements().Where(x => x.Name.LocalName is "summary" or "param" or "returns" or "value" or "typeparam")
                    .Select(x => (x.Attribute("name")?.Value is string name ? name + " · " : x.Name == "returns" ? "Returns · " : "") +
                        string.Join(" ", x.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))));
            }
        }
        catch (Exception e) when (e is XmlException or InvalidDataException) { result.Clear(); }
        return result;
    }

    public static ApiItem[] Items(Archive archive, string path, int row, bool only = false)
    {
        using var pe = Open(archive, path);
        return Items(pe.GetMetadataReader(), MetadataTokens.TypeDefinitionHandle(row)).Where(i => !only || i.Visible).Take(1002).ToArray();
    }

    static IEnumerable<ApiItem> Items(MetadataReader md, TypeDefinitionHandle h)
    {
        var t = md.GetTypeDefinition(h);
        var full = Full(md, h);
        var names = new Names(true);
        var display = new Names(false, true) { TypeParameters = t.GetGenericParameters().Select(x => md.GetString(md.GetGenericParameter(x).Name)).ToArray() };
        string Base(EntityHandle b) => b.Kind switch
        {
            HandleKind.TypeDefinition when !b.IsNil => Full(md, (TypeDefinitionHandle)b),
            HandleKind.TypeReference => names.GetTypeFromReference(md, (TypeReferenceHandle)b, 0),
            HandleKind.TypeSpecification => names.GetTypeFromSpecification(md, 0, (TypeSpecificationHandle)b, 0),
            _ => ""
        };
        var bases = t.GetInterfaceImplementations().Select(i => Base(md.GetInterfaceImplementation(i).Interface)).Prepend(Base(t.BaseType))
            .Where(s => s is not ("" or "System.Object" or "System.ValueType" or "System.Enum" or "System.MulticastDelegate"));
        string parent = string.Join(", ", bases);
        string kind = Kind(md, t);
        string declaration = kind + " " + full + (parent.Length > 0 ? " : " + parent : "");
        yield return new(kind, full, declaration, "T:" + full, Visible(md, h), declaration + " · " + (t.Attributes & (TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.VisibilityMask)));
        static string Access(int flags) => (flags & 7) switch { 6 => "public", 5 => "protected internal", 4 => "protected", 3 => "internal", 2 => "private protected", _ => "private" };
        static bool External(int flags) => (flags & 7) is 4 or 5 or 6;
        static string Args(IEnumerable<string> args) => string.Join(",", args).Replace("&", "@");
        static string Suffix(string args) => args.Length == 0 ? "" : "(" + args + ")";
        int Flags(MethodDefinitionHandle a) => a.IsNil ? 0 : (int)md.GetMethodDefinition(a).Attributes;
        string Prefix(int flags) => Access(flags) + ((flags & 16) != 0 ? " static " : " ");
        var accessors = new HashSet<MethodDefinitionHandle>();
        foreach (var ph in t.GetProperties())
        {
            var p = md.GetPropertyDefinition(ph);
            var a = p.GetAccessors();
            accessors.Add(a.Getter); accessors.Add(a.Setter);
            var name = md.GetString(p.Name);
            int g = Flags(a.Getter), s = Flags(a.Setter);
            int main = (g & 7) >= (s & 7) ? g : s;
            var sig = p.DecodeSignature(display, 0);
            var raw = p.DecodeSignature(names, 0);
            string Part(int f, string label) => f == 0 ? "" : (Access(f) == Access(main) ? "" : Access(f) + " ") + label + "; ";
            var index = sig.ParameterTypes.Length == 0 ? name : "this[" + string.Join(", ", sig.ParameterTypes) + "]";
            var id = "P:" + full + "." + name + Suffix(Args(raw.ParameterTypes));
            yield return new("property", full + "." + name, Prefix(main) + sig.ReturnType + " " + index + " { " + Part(g, "get") + Part(s, "set") + "}", id,
                External(main), id + " : " + raw.ReturnType + " " + (External(g) ? Access(g) + " get " : "") + (External(s) ? Access(s) + " set" : "") + ((main & 16) != 0 ? " static" : ""));
        }
        foreach (var eh in t.GetEvents())
        {
            var e = md.GetEventDefinition(eh);
            var a = e.GetAccessors();
            accessors.Add(a.Adder); accessors.Add(a.Remover);
            int f = Flags(a.Adder);
            var name = full + "." + md.GetString(e.Name);
            var text = Prefix(f) + "event " + Base(e.Type) + " " + md.GetString(e.Name);
            yield return new("event", name, text, "E:" + name, External(f), name + " · " + text);
        }
        foreach (var fh in t.GetFields())
        {
            var field = md.GetFieldDefinition(fh);
            var name = md.GetString(field.Name);
            if (name == "value__") continue;
            int f = (int)field.Attributes;
            var prefix = field.Attributes.HasFlag(FieldAttributes.Literal) ? Access(f) + " const " : Prefix(f) + (field.Attributes.HasFlag(FieldAttributes.InitOnly) ? "readonly " : "");
            yield return new("field", full + "." + name, prefix + field.DecodeSignature(display, 0) + " " + name, "F:" + full + "." + name, External(f),
                prefix + field.DecodeSignature(names, 0) + " " + full + "." + name);
        }
        foreach (var mh in t.GetMethods())
        {
            if (accessors.Contains(mh)) continue;
            var m = md.GetMethodDefinition(mh);
            var name = md.GetString(m.Name);
            var raw = m.DecodeSignature(names, 0);

            var generic = m.GetGenericParameters().Select(x => md.GetString(md.GetGenericParameter(x).Name)).ToArray();
            display.MethodParameters = generic;
            var sig = m.DecodeSignature(display, 0);
            string arity = generic.Length > 0 ? "``" + generic.Length : "";
            var id = "M:" + full + "." + name.Replace('.', '#') + arity + Suffix(Args(raw.ParameterTypes));
            if (name is "op_Implicit" or "op_Explicit") id += "~" + raw.ReturnType;
            var pars = m.GetParameters().Select(md.GetParameter).Where(p => p.SequenceNumber > 0).ToDictionary(p => p.SequenceNumber);
            string ParameterText(string type, int i)
            {
                if (!pars.TryGetValue(i + 1, out var parameter)) return type;
                if (type.StartsWith("ref "))
                {
                    if (parameter.Attributes.HasFlag(ParameterAttributes.Out)) type = "out " + type[4..];
                    else if (parameter.Attributes.HasFlag(ParameterAttributes.In)) type = "in " + type[4..];
                }
                return type + " " + md.GetString(parameter.Name);
            }
            var args = string.Join(", ", sig.ParameterTypes.Select(ParameterText));
            string title = name is ".ctor" or ".cctor" ? md.GetString(t.Name).Split('`')[0] : sig.ReturnType + " " + name;
            if (generic.Length > 0) title += "<" + string.Join(", ", generic) + ">";
            var prefix = Prefix(Flags(mh)) + (m.Attributes.HasFlag(MethodAttributes.Abstract) ? "abstract " : "");
            yield return new("method", full + "." + name, prefix + title + "(" + args + ")", id, External(Flags(mh)) && !name.StartsWith('<'), prefix + id + " : " + raw.ReturnType);
        }
    }

    public static IEnumerable<string> Surface(Archive archive, CancellationToken ct)
    {
        long budget = 128L << 20;
        int count = 0;
        foreach (var (path, size) in PackageFiles.Sizes(archive))
        {
            if (!(path.StartsWith("lib/") || path.StartsWith("ref/")) || !path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) continue;
            if ((budget -= size) < 0) throw new InvalidDataException("API comparison size limit reached.");
            using var pe = Open(archive, path);
            if (!pe.HasMetadata) continue;
            var md = pe.GetMetadataReader();
            foreach (var h in md.TypeDefinitions)
            {
                ct.ThrowIfCancellationRequested();
                if (!Visible(md, h)) continue;
                foreach (var item in Items(md, h).Where(i => i.Visible))
                {
                    if (++count > 100000) throw new InvalidDataException("API comparison entry limit reached.");
                    yield return path + " · " + item.Contract;
                }
            }
        }
    }
}

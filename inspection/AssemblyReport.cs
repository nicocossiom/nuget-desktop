using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;

namespace NuGetDesktop;

public sealed record AssemblyReport(Dictionary<string,string> Sections, bool Managed, bool Deterministic,
    bool Symbols, bool SourceLink, bool CompilerFlags)
{
    public List<SourceDocument> Documents { get; init; } = [];
    static readonly Guid SourceLinkId = new("CC110556-A091-4D38-9FEC-25AB9A351A6A");
    static readonly Guid OptionsId = new("B5FEEC05-8CD0-4A83-96DA-466284BB4BD8");

    public static AssemblyReport Read(Archive package, string path, Archive? companion = null, bool details = true)
    {
        using var stream = new MemoryStream(package.Read(path, 32 << 20));
        return ReadStream(package,path,companion,details,stream);
    }

    internal static AssemblyReport ReadStream(Archive package,string path,Archive? companion,bool details,Stream stream)
    {
        var sources = new List<SourceDocument>();
        var sections = new Dictionary<string,string>();
        if (path.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase))
        {
            using var provider = MetadataReaderProvider.FromPortablePdbStream(stream);
            var (link, flags) = Debug(provider.GetMetadataReader(), sections, "Portable PDB", details,sources);
            return new(sections, false, false, true, link, flags) { Documents = sources };
        }
        using var pe = new PEReader(stream);
        var debug = pe.ReadDebugDirectory();
        bool deterministic = debug.Any(e => e.Type == DebugDirectoryEntryType.Reproducible);
        string info = $"Machine   {pe.PEHeaders.CoffHeader.Machine}\nFormat   {pe.PEHeaders.PEHeader?.Magic}\nDeterministic marker   {deterministic}";
        if (!pe.HasMetadata)
        {
            sections["Overview"] = $"Native binary\n{info}";
            if(details) sections["Signing"]=AssemblySigning.Describe(pe,stream);
            return new(sections, false, deterministic, false, false, false);
        }
        var md = pe.GetMetadataReader();
        if (details)
        {
            var a = md.GetAssemblyDefinition();
            sections["Overview"] = $"{md.GetString(a.Name)}   {a.Version}\nMetadata   {md.MetadataVersion}\nCLR flags   {pe.PEHeaders.CorHeader?.Flags}\n{info}";
            sections["Signing"]=AssemblySigning.Describe(pe,stream);
            string TypeName(EntityHandle handle)
            {
                if (handle.Kind == HandleKind.TypeReference)
                {
                    var r = md.GetTypeReference((TypeReferenceHandle)handle);
                    return md.GetString(r.Namespace) + "." + md.GetString(r.Name);
                }
                if (handle.Kind == HandleKind.TypeDefinition)
                {
                    var t = md.GetTypeDefinition((TypeDefinitionHandle)handle);
                    return md.GetString(t.Namespace) + "." + md.GetString(t.Name);
                }
                return handle.Kind.ToString();
            }
            string Attribute(CustomAttributeHandle h)
            {
                var attr = md.GetCustomAttribute(h);
                var ctor = attr.Constructor;
                var type = TypeName(ctor.Kind == HandleKind.MemberReference
                    ? md.GetMemberReference((MemberReferenceHandle)ctor).Parent
                    : md.GetMethodDefinition((MethodDefinitionHandle)ctor).GetDeclaringType());
                var blob = md.GetBlobReader(attr.Value);
                if (blob.ReadUInt16() != 1) return type;
                if (type is "System.Runtime.Versioning.TargetFrameworkAttribute" or "System.Reflection.AssemblyCompanyAttribute"
                    or "System.Reflection.AssemblyProductAttribute" or "System.Reflection.AssemblyFileVersionAttribute"
                    or "System.Reflection.AssemblyInformationalVersionAttribute" or "System.Reflection.AssemblyTitleAttribute"
                    or "System.Reflection.AssemblyDescriptionAttribute" or "System.Reflection.AssemblyCopyrightAttribute")
                    return type + "   " + blob.ReadSerializedString();
                if (type == "System.Reflection.AssemblyMetadataAttribute")
                    return type + "   " + blob.ReadSerializedString() + " = " + blob.ReadSerializedString();
                return type + "   0x" + Convert.ToHexString(blob.ReadBytes(Math.Min(64, blob.RemainingBytes))) + (blob.RemainingBytes > 0 ? "…" : "");
            }
            sections["Attributes"] = Lines(a.GetCustomAttributes().Select(Attribute));
            sections["References"] = Lines(md.AssemblyReferences.Select(md.GetAssemblyReference)
                .Select(r => $"{md.GetString(r.Name)}   {r.Version}   {AssemblySigning.Token(md.GetBlobBytes(r.PublicKeyOrToken),r.Flags.HasFlag(System.Reflection.AssemblyFlags.PublicKey))}"));
            IEnumerable<string> Members()
            {
                foreach (var h in md.TypeDefinitions)
                {
                    var t = md.GetTypeDefinition(h);
                    yield return TypeName(h);
                    foreach (var p in t.GetProperties()) yield return "    property  " + md.GetString(md.GetPropertyDefinition(p).Name);
                    foreach (var m in t.GetMethods()) yield return "    method    " + md.GetString(md.GetMethodDefinition(m).Name);
                }
            }
            sections["Types"] = Lines(Members());
            sections["Resources"] = Lines(md.ManifestResources.Select(md.GetManifestResource)
                .Select(r => $"{md.GetString(r.Name)}   {r.Attributes}   {(r.Implementation.IsNil ? "embedded" : "linked")}"));
        }
        var code = debug.FirstOrDefault(e => e.Type == DebugDirectoryEntryType.CodeView);
        var embedded = debug.FirstOrDefault(e => e.Type == DebugDirectoryEntryType.EmbeddedPortablePdb);
        var pdb = Path.ChangeExtension(path, ".pdb").Replace('\\','/');
        Archive? source = package.Files.Contains(pdb) ? package :
            companion?.Identity.Equals(package.Identity) == true && companion.Files.Contains(pdb) ? companion : null;
        if (embedded.DataSize == 0 && source == null)
        {
            sections["Debug"] = code.DataSize == 0 ? "No debug information." : $"External PDB requested · {pdb}\nNo matching file in this selection.";
            return new(sections, true, deterministic, false, false, false);
        }
        if (embedded.DataSize > 0 && (embedded.DataSize < 8 ||
            (uint)pe.GetSectionData(embedded.DataRelativeVirtualAddress).GetReader(4,4).ReadInt32() > 32 << 20))
            throw new InvalidDataException("Embedded symbols exceed the inspection limit.");
        using var symbols = embedded.DataSize > 0 ? pe.ReadEmbeddedPortablePdbDebugDirectoryData(embedded)
            : MetadataReaderProvider.FromPortablePdbStream(new MemoryStream(source!.Read(pdb, 32 << 20)));
        var reader = symbols.GetMetadataReader();
        var id = new BlobContentId(reader.DebugMetadataHeader!.Id);
        if (code.DataSize == 0 || pe.ReadCodeViewDebugDirectoryData(code).Guid != id.Guid || code.Stamp != id.Stamp)
            throw new InvalidDataException("PDB identity does not match the assembly.");
        var result = Debug(reader, sections, embedded.DataSize > 0 ? "Embedded portable PDB" : pdb, details,sources);
        return new(sections, true, deterministic, true, result.link, result.flags) { Documents = sources };
    }

    static string Lines(IEnumerable<string> lines)
    {
        var text = new StringBuilder();
        foreach (var line in lines)
        {
            if (text.Length + line.Length > 256 * 1024) return text.Append("… Preview truncated").ToString();
            text.AppendLine(line);
        }
        return text.Length == 0 ? "None" : text.ToString();
    }

    static (bool link, bool flags) Debug(MetadataReader md, Dictionary<string,string> sections, string kind, bool details,List<SourceDocument> sources)
    {
        string? link = null;
        string[] options = [];
        foreach (var h in md.CustomDebugInformation)
        {
            var entry = md.GetCustomDebugInformation(h);
            if (entry.Parent.Kind != HandleKind.ModuleDefinition) continue;
            var id = md.GetGuid(entry.Kind);
            if (id != OptionsId && id != SourceLinkId) continue;
            if (md.GetBlobReader(entry.Value).Length > 512 * 1024) throw new InvalidDataException("Debug metadata too large.");
            var value = Encoding.UTF8.GetString(md.GetBlobBytes(entry.Value));
            if (id == SourceLinkId) link = value;
            else options = value.Split('\0');
        }
        var mappings = new Dictionary<string,string>();
        bool valid = link != null;
        if (link != null)
        {
            try
            {
                using var json = JsonDocument.Parse(link);
                if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("documents", out var docs)
                    || docs.ValueKind != JsonValueKind.Object) valid = false;
                else foreach (var pair in docs.EnumerateObject())
                {
                    if (pair.Value.ValueKind != JsonValueKind.String || mappings.Count >= 128) { valid = false; break; }
                    var url = pair.Value.GetString()!;
                    if (pair.Name.Length == 0 || pair.Name.TrimEnd('*').Contains('*') || pair.Name.Count(c => c == '*') > 1 ||
                        url.Count(c => c == '*') != (pair.Name.EndsWith('*') ? 1 : 0) ||
                        !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.UserInfo.Length != 0 ||
                        !mappings.TryAdd(pair.Name,url)) valid = false;
                }
            }
            catch (JsonException) { valid = false; }
        }
        valid &= mappings.Count > 0 && md.Documents.Count > 0;
        var documents = md.Documents.Select(h => md.GetString(md.GetDocument(h).Name));
        if (valid) valid = documents.All(d => mappings.Keys.Any(k => k.EndsWith('*') ? d.StartsWith(k[..^1], StringComparison.Ordinal) : d == k));
        if (details)
        {
            int budget = 16 << 20;
            foreach (var handle in md.Documents)
            {
                var document = md.GetDocument(handle);
                var path = md.GetString(document.Name);
                if (sources.Count >= 20000 || (budget -= path.Length * 2 + 128) < 0)
                    throw new InvalidDataException("Source index exceeds preview limit.");
                byte[]? embedded = null;
                foreach (var h in md.GetCustomDebugInformation(handle))
                {
                    var item = md.GetCustomDebugInformation(h);
                    if (md.GetGuid(item.Kind) != new Guid("0e8a571b-6926-466e-b4ad-8ab04611f5fe")) continue;
                    int length = md.GetBlobReader(item.Value).Length;
                    if ((budget -= length) < 0) throw new InvalidDataException("Embedded sources exceed preview limit.");
                    embedded = md.GetBlobBytes(item.Value);
                    break;
                }
                var hash = md.GetBlobReader(document.Hash).Length <= 64 ? md.GetBlobBytes(document.Hash) : [];
                sources.Add(new(path,SourceDocument.Resolve(path,mappings),md.GetGuid(document.HashAlgorithm),hash,embedded));
            }
            var flags = Enumerable.Range(0, options.Length / 2).Select(i => $"{options[2*i]}   {options[2*i+1]}");
            sections["Debug"] = $"{kind}\n{md.Documents.Count} documents · {md.MethodDebugInformation.Count} method records\n\nCompiler flags\n{Lines(flags)}";
            sections["Sources"] = (valid ? "HTTPS mappings cover the recorded paths" : link == null ? "No Source Link map" : "Invalid or incomplete HTTPS mappings")
                + " · URLs not fetched\n" + Lines(mappings.Select(p => $"{p.Key} → {p.Value}")) + "\nDocuments\n" + Lines(documents);
        }
        return (valid, options.Length >= 2);
    }
}

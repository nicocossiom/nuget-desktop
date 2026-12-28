using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using NuGet.Frameworks;
using NuGet.Packaging;
using NuGet.Packaging.Core;

namespace NuGetDesktop;

public sealed class Archive
{
    public const int MaxBytes = 128 * 1024 * 1024;
    readonly byte[] data;
    readonly string? inspectPath;
    readonly DateTime modified;

    // Only the read-only local inspector uses this path. Uploads always use a byte snapshot.
    internal static Archive InspectFile(string path)
    {
        var file = new FileInfo(path);
        if (file.Length > MaxBytes) throw new InvalidDataException("Package exceeds 128 MiB.");
        return new Archive([],file.Extension.Equals(".snupkg",StringComparison.OrdinalIgnoreCase),
            (int)file.Length,file.FullName,file.LastWriteTimeUtc);
    }
    public PackageIdentity Identity { get; }
    public NuspecReader Manifest { get; }
    public string[] Files { get; }
    public NuGetFramework[] Targets { get; }
    public bool IsType(string type)
    {
        var types = Manifest.GetPackageTypes();
        return types.Count == 0 ? type == "Dependency" : types.Any(t => t.Name.Equals(type, StringComparison.OrdinalIgnoreCase));
    }
    public int Length { get; }
    internal int Capacity => data.Length;
    public bool Symbols { get; }
    public string FileName => $"{Identity.Id}.{Identity.Version.ToNormalizedString()}." + (Symbols ? "snupkg" : "nupkg");

    public static async Task<Archive> Load(string path, CancellationToken token)
    {
        var symbols = path.EndsWith(".snupkg", StringComparison.OrdinalIgnoreCase);
        if (!symbols && !path.EndsWith(".nupkg", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Choose a .nupkg or .snupkg file.");
        return await ReadArchive(path, symbols, token);
    }

    internal static async Task<Archive> ReadArchive(string path, bool symbols, CancellationToken token)
    {
        await using var file = File.OpenRead(path);
        if (file.Length > MaxBytes) throw new InvalidDataException("Package exceeds 128 MiB.");
        var bytes = GC.AllocateUninitializedArray<byte>((int)file.Length);
        await file.ReadExactlyAsync(bytes, token);
        return new(bytes, symbols);
    }

    internal Archive(byte[] bytes, bool symbols = false, int? length = null, string? inspectPath = null, DateTime modified = default)
    {
        this.inspectPath = inspectPath;
        this.modified = modified;
        Symbols = symbols; data = bytes; Length = length ?? bytes.Length;
        using var reader = new PackageArchiveReader(Open());
        Files = reader.GetFiles().Order().ToArray();
        if (Files.Length > 20000 || Files.Any(f => f.Count(c => c == '/') > 64 ||
            f.StartsWith('/') || f.Contains('\\') || f.Contains(':') || f.Split('/').Contains("..")))
            throw new InvalidDataException("Unsupported archive layout.");
        if (symbols && !Files.Any(f => f.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException("This symbol archive has no PDB files.");
        Read(reader, reader.GetNuspecFile(), 1024 * 1024);
        Manifest = reader.NuspecReader;
        Identity = Manifest.GetIdentity();
        if (!PackageIdValidator.IsValidPackageId(Identity.Id) || Identity.Id.Length > 100 ||
            // dotnet pack omits authors in the companion .snupkg manifest.
            (!symbols && string.IsNullOrWhiteSpace(Manifest.GetAuthors())) || string.IsNullOrWhiteSpace(Manifest.GetDescription()))
            throw new InvalidDataException("Check the package ID, authors and description in the nuspec.");
        Targets = reader.GetSupportedFrameworks().Where(f => !f.IsUnsupported).Distinct().ToArray();
    }

    public Stream Open()
    {
        if (inspectPath == null) return new MemoryStream(data,0,Length,false);
        var file = File.OpenRead(inspectPath);
        try
        {
            if (file.Length != Length || File.GetLastWriteTimeUtc(file.SafeFileHandle) != modified)
                throw new IOException("Package changed. Reopen it to continue.");
            return file;
        }
        catch { file.Dispose(); throw; }
    }
    public async Task Save(string path, CancellationToken token)
    {
        await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        using var input = Open();
        await input.CopyToAsync(output, token);
    }

    public byte[] Read(string path, int limit)
    {
        using var reader = new PackageArchiveReader(Open());
        return Read(reader, path, limit);
    }

    internal static byte[] Read(PackageArchiveReader reader, string path, int limit)
    {
        using var input = reader.GetStream(path);
        using var output = new MemoryStream();
        var buffer = new byte[16384];
        int n;
        while ((n = input.Read(buffer)) > 0)
        {
            if (output.Length + n > limit) throw new InvalidDataException("File exceeds preview limit.");
            output.Write(buffer, 0, n);
        }
        return output.ToArray();
    }

    public string Preview(string path)
    {
        if (path.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase))
        {
            using var stream = new MemoryStream(Read(path, 32 * 1024 * 1024));
            if (stream.ReadByte() != 66) return "Native PDB · Portable metadata unavailable";
            stream.Position = 0;
            using var provider = MetadataReaderProvider.FromPortablePdbStream(stream);
            var pdb = provider.GetMetadataReader();
            return $"Portable PDB · {pdb.Documents.Count} documents · {pdb.MethodDebugInformation.Count} methods\n" + string.Join("\n", pdb.Documents.Take(500).Select(h => pdb.GetString(pdb.GetDocument(h).Name)));
        }
        if (Path.GetExtension(path).ToLowerInvariant() is ".dll" or ".exe")
        {
            using var pe = new PEReader(new MemoryStream(Read(path, 16 * 1024 * 1024)));
            if (!pe.HasMetadata) return "Native binary";
            var metadata = pe.GetMetadataReader();
            var assembly = metadata.GetAssemblyDefinition();
            var references = metadata.AssemblyReferences.Select(h => metadata.GetAssemblyReference(h))
                .Select(r => $"{metadata.GetString(r.Name)}  {r.Version}");
            return $"{metadata.GetString(assembly.Name)}  {assembly.Version}\n{metadata.MetadataVersion}\n\nReferences\n{string.Join("\n", references)}";
        }
        var text = Encoding.UTF8.GetString(Read(path, 256 * 1024));
        return text.Contains('\0') ? "Binary file" : text;
    }

    public bool Compatible(string target) => Targets.Any(f =>
        DefaultCompatibilityProvider.Instance.IsCompatible(NuGetFramework.ParseFolder(target), f));
}

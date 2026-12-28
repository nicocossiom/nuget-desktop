using System.IO.Compression;

namespace NuGetDesktop;

public static class PackageFiles
{
    public static Dictionary<string,long> Sizes(Archive package)
    {
        using var zip = new ZipArchive(package.Open());
        var result = new Dictionary<string,long>(StringComparer.Ordinal);
        foreach (var entry in zip.Entries)
            if (entry.Name.Length > 0 && !result.TryAdd(entry.FullName, entry.Length))
                throw new InvalidDataException("Duplicate archive entry.");
        return result;
    }

    // Always write into a fresh directory. Never merge package paths into an existing tree.
    public static async Task<string> ExtractFolder(Archive package, string prefix, string destination, CancellationToken ct)
    {
        if (prefix.Length != 0 && !prefix.EndsWith('/')) throw new ArgumentException("Expected a folder.");
        using var zip = new ZipArchive(package.Open());
        var entries = zip.Entries.Where(e => e.FullName.StartsWith(prefix,StringComparison.Ordinal) && e.Name.Length != 0).ToArray();
        if (entries.Length == 0) throw new InvalidDataException("Empty folder.");
        long left = 256L << 20;
        var buffer = new byte[81920];
        foreach (var entry in entries)
        {
            if ((left -= entry.Length) < 0) throw new InvalidDataException("Extraction exceeds 256 MiB.");
            foreach (var part in entry.FullName.Split('/'))
                if (part is "" or "." or ".." || part.EndsWith('.') || part.EndsWith(' ') || part.Contains(':') ||
                    part.Contains('\\') || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    throw new InvalidDataException("Unsafe file path.");
        }
        ct.ThrowIfCancellationRequested();
        var root = Path.Combine(Path.GetFullPath(destination), package.Identity.Id + "-" + Guid.NewGuid().ToString("N")[..10]);
        if (Directory.Exists(root)) throw new IOException("Destination exists.");
        Directory.CreateDirectory(root);
        foreach (var entry in entries)
        {
            ct.ThrowIfCancellationRequested();
            var path = Path.GetFullPath(Path.Combine(root,entry.FullName[prefix.Length..]));
            if (!path.StartsWith(root + Path.DirectorySeparatorChar,StringComparison.Ordinal)) throw new InvalidDataException("Unsafe path.");
            var folder = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            for (var dir = folder; dir != null && dir.FullName.Length >= root.Length; dir = dir.Parent)
                if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Cannot extract through a link.");
            await using var output = new FileStream(path,FileMode.CreateNew,FileAccess.Write);
            using var input = entry.Open();
            long remaining = entry.Length;
            int read;
            while ((read = await input.ReadAsync(buffer,ct)) > 0)
            {
                if ((remaining -= read) < 0) throw new InvalidDataException("Incorrect archive entry size.");
                await output.WriteAsync(buffer.AsMemory(0,read),ct);
            }
            if (remaining != 0) throw new InvalidDataException("Incomplete archive entry.");
        }
        return root;
    }
}

using System.IO.Compression;
using System.Security.Cryptography;

namespace NuGetDesktop;

public sealed record SourceDocument(string Path, Uri? Url, Guid Algorithm, byte[] Hash, byte[]? Embedded)
{
    public const int Limit = 2 << 20;
    public override string ToString() => Path;
    public bool? Matches(byte[] bytes)
    {
        if (Algorithm == new Guid("8829d00f-11b8-4213-878b-770e8597ac16")) return Hash.SequenceEqual(SHA256.HashData(bytes));
        if (Algorithm == new Guid("ff1816ec-aa5e-4d10-87f7-6f4963833460")) return Hash.SequenceEqual(SHA1.HashData(bytes));
        return null;
    }

    public bool MatchesWithOtherLineEndings(byte[] bytes)
    {
        if (bytes.Length > Limit || bytes.Contains((byte)0)) return false;
        // Keep every byte including any BOM. Only substitute line separators.
        using var normalized = new MemoryStream();
        foreach (bool crlf in new[] { false,true })
        {
            normalized.SetLength(0);
            for (int i = 0; i < bytes.Length; i++)
            {
                if (bytes[i] == 13 && i+1 < bytes.Length && bytes[i+1] == 10) continue;
                if (bytes[i] == 10 && crlf) normalized.WriteByte(13);
                normalized.WriteByte(bytes[i]);
            }
            if (Matches(normalized.ToArray()) == true) return true;
        }
        return false;
    }

    public byte[] ReadEmbedded()
    {
        using var buffer = new MemoryStream(Embedded ?? throw new InvalidDataException());
        using var reader = new BinaryReader(buffer);
        int size = reader.ReadInt32();
        if (size == 0 && buffer.Length <= Limit + 4) return reader.ReadBytes((int)buffer.Length - 4);
        if (size is <= 0 or > Limit) throw new InvalidDataException();
        using var inflater = new DeflateStream(buffer,CompressionMode.Decompress);
        var bytes = new byte[size];
        inflater.ReadExactly(bytes);
        if (inflater.ReadByte() != -1) throw new InvalidDataException();
        return bytes;
    }

    internal static Uri? Resolve(string path, Dictionary<string,string> mappings)
    {
        foreach (var (key,pattern) in mappings.OrderByDescending(x => x.Key.Length))
        {
            string url = pattern;
            if (key.EndsWith('*') && path.StartsWith(key[..^1],StringComparison.Ordinal))
            {
                var parts = path[(key.Length-1)..].Replace('\\','/').Split('/');
                if (parts.Any(p => p is "." or "..")) return null;
                url = pattern.Replace("*",string.Join("/",parts.Select(Uri.EscapeDataString)));
            }
            else if (key != path) continue;
            if (Uri.TryCreate(url,UriKind.Absolute,out var uri) && uri.Scheme == "https" && uri.UserInfo == "" &&
                uri.Fragment == "" && Uri.TryCreate(pattern.Replace("*","marker"),UriKind.Absolute,out var template)
                && uri.Authority == template.Authority) return uri;
        }
        return null;
    }
}

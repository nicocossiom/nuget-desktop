using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;

namespace NuGetDesktop;

internal static class AssemblySigning
{
    internal static string Token(byte[] key, bool full)
    {
        if (key.Length == 0) return "—";
        // CLR public key tokens use the reversed low eight bytes of SHA-1.
        return Convert.ToHexString(full ? SHA1.HashData(key).TakeLast(8).Reverse().ToArray() : key).ToLowerInvariant();
    }

    internal static string Describe(PEReader pe, Stream input)
    {
        var lines = new List<string>();
        var headers = pe.PEHeaders;
        if (pe.HasMetadata)
        {
            var md = pe.GetMetadataReader();
            var key = md.GetBlobBytes(md.GetAssemblyDefinition().PublicKey);
            lines.Add("Public key token   " + Token(key, true));
            lines.Add("Strong name flag   " + headers.CorHeader!.Flags.HasFlag(CorFlags.StrongNameSigned));
            lines.Add("Strong name slot   " + headers.CorHeader.StrongNameSignatureDirectory.Size + " B");
        }
        var dir = headers.PEHeader?.CertificateTableDirectory ?? default;
        if (dir.Size == 0) lines.Add("Authenticode   No embedded certificate");
        else
        {
            try
            {
                using var reader = new BinaryReader(input, System.Text.Encoding.UTF8, true);
                input.Position = dir.RelativeVirtualAddress;
                int size = reader.ReadInt32();
                reader.ReadUInt16();
                if (reader.ReadUInt16() != 2 || size < 8 || size > dir.Size || size > 4 << 20) throw new InvalidDataException();
                var cms = new SignedCms();
                cms.Decode(reader.ReadBytes(size - 8));
                lines.Add("Authenticode   Embedded signature");
                foreach (SignerInfo signer in cms.SignerInfos)
                {
                    if (signer.Certificate is not { } cert) continue;
                    lines.Add("Signer   " + cert.Subject);
                    lines.Add("Issuer   " + cert.Issuer);
                    lines.Add($"Certificate dates   {cert.NotBefore:u} – {cert.NotAfter:u}");
                    lines.Add("SHA-256   " + cert.GetCertHashString(HashAlgorithmName.SHA256));
                }
            }
            catch (Exception ex) when (ex is CryptographicException or IOException or InvalidDataException or PlatformNotSupportedException)
            { lines.Add("Authenticode   Certificate unavailable"); }
        }
        return string.Join("\n", lines);
    }
}

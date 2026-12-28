using NuGet.Packaging;
using NuGet.Packaging.Signing;
using System.Security.Cryptography;

namespace NuGetDesktop;

public record Finding(string Check, string Detail, bool? Passed);

public static class PackageHealth
{
    public static IEnumerable<Finding> Metadata(Archive package)
    {
        if (package.Symbols) yield break;
        var m = package.Manifest;
        bool Present(string? path) => !string.IsNullOrWhiteSpace(path) && package.Files.Contains(path.TrimStart('/'));
        foreach (var (name,ok,fix) in new[] {
            ("README", Present(m.GetReadme()), "Include the file and set PackageReadmeFile."),
            ("embedded icon", Present(m.GetIcon()), "Include the image and set PackageIcon."),
            ("license", m.GetLicenseMetadata() != null || !string.IsNullOrWhiteSpace(m.GetLicenseUrl()), "Set PackageLicenseExpression or PackageLicenseFile."),
            ("repository", !string.IsNullOrWhiteSpace(m.GetRepositoryMetadata()?.Url), "Set RepositoryUrl to the source repository."),
            ("description", !string.IsNullOrWhiteSpace(m.GetDescription()), "Set Description in the project.") })
            yield return new(name, ok ? "Present" : "Missing " + name + ". " + fix, ok);
    }

    public static async Task<List<Finding>> Analyze(Archive package, Archive? companion, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var report = Metadata(package).ToList();
        using var input = package.Open();
        report.Add(new("SHA-256", Convert.ToHexString(SHA256.HashData(input)), null));
        if (OperatingSystem.IsBrowser()) report.Add(new("Signature unavailable", "Use the desktop app to verify signatures.", null));
        else await SignatureChecks(package, report, ct).ConfigureAwait(false);
        using var zip = new System.IO.Compression.ZipArchive(package.Open());
        byte[] scratch = [];
        long budget = 128L << 20;
        int scanned = 0;
        var managed = new List<(string Path, AssemblyReport Report)>();
        foreach (var entry in zip.Entries)
        {
            string path = entry.FullName;
            long size = entry.Length;
            ct.ThrowIfCancellationRequested();
            if (Path.GetExtension(path).ToLowerInvariant() is not (".dll" or ".exe" or ".pdb")) continue;
            if (++scanned > 256 || (budget -= size) < 0)
            {
                report.Add(new("Partial analysis","Analysis limit reached. Inspect remaining binaries individually.",false));
                break;
            }
            try
            {
                if (size > 32 << 20) throw new InvalidDataException("Binary exceeds the 32 MiB inspection limit.");
                if (scratch.Length < size) scratch = GC.AllocateUninitializedArray<byte>((int)size);
                using (var binary = entry.Open())
                {
                    binary.ReadExactly(scratch.AsSpan(0,(int)size));
                    if (binary.ReadByte() != -1) throw new InvalidDataException("Invalid entry size.");
                }
                using var stream = new MemoryStream(scratch,0,(int)size,false);
                var item = AssemblyReport.ReadStream(package,path,companion,false,stream);
                if (item.Managed) managed.Add((path,item));
                if (package.Symbols && item.Symbols)
                    report.Add(new(path, item.SourceLink ? "Portable PDB with HTTPS mappings" : "Portable PDB. Check Source Link mappings.", item.SourceLink));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                report.Add(new(path, "Could not inspect binary or symbols. " + ex.Message, false));
            }
        }
        if (managed.Count > 0)
        {
            void Check(string title, Func<AssemblyReport,bool> test, string advice, bool needsSymbols = false)
            {
                var eligible = managed.Where(a => !needsSymbols || a.Report.Symbols).ToArray();
                if (eligible.Length == 0)
                {
                    report.Add(new(title,"Not checked. No matching portable symbols were available.",null));
                    return;
                }
                var missing = eligible.Where(a => !test(a.Report)).Select(a => a.Path).ToArray();
                string detail = $"{eligible.Length - missing.Length} of {eligible.Length} " +
                    (needsSymbols ? "assemblies with symbols." : "managed assemblies.");
                if (missing.Length > 0) detail += " " + advice + "\n" + string.Join("\n",missing);
                report.Add(new(title,detail,missing.Length == 0));
            }
            Check("Deterministic marker", a => a.Deterministic, "Enable deterministic builds. The marker alone does not prove reproducibility.");
            Check("Matching portable symbols", a => a.Symbols, "Embed portable symbols or include the matching .snupkg in this selection.");
            Check("Compiler flags", a => a.CompilerFlags, "Use a recent compiler and include portable PDBs.",true);
            Check("Source Link · local checks", a => a.SourceLink, "Check HTTPS mappings for all document paths. URLs are not fetched.",true);
        }
        else if (scanned == 0) report.Add(new("Assemblies","No binaries or symbols to inspect.",null));
        return report;
    }

    static async Task SignatureChecks(Archive package, List<Finding> report, CancellationToken ct)
    {
        try
        {
            using var reader = new PackageArchiveReader(package.Open());
            var signature = await reader.GetPrimarySignatureAsync(ct).ConfigureAwait(false);
            if (signature == null)
            {
                report.Add(new("Signature","Unsigned. Consider signing release packages.",null));
                return;
            }
            void Describe(Signature sig)
            {
                var cert = sig.SignerInfo.Certificate;
                report.Add(new(sig.Type + " certificate", cert == null ? "Unavailable" :
                    $"{cert.Subject}\nIssuer · {cert.Issuer}\nValid {cert.NotBefore:u} – {cert.NotAfter:u}\nSHA-256 · {cert.GetCertHashString(HashAlgorithmName.SHA256)}",null));
                foreach (var stamp in sig.Timestamps)
                    report.Add(new("Timestamp", $"{stamp.GeneralizedTime:u} · {stamp.SignerInfo.Certificate?.Subject}",null));
            }
            Describe(signature);
            if (signature.Type == SignatureType.Author && RepositoryCountersignature.GetRepositoryCountersignature(signature) is { } repository)
                Describe(repository);
            var verifier = new PackageSignatureVerifier([new IntegrityVerificationProvider(),new SignatureTrustAndValidityVerificationProvider()]);
            var result = await verifier.VerifySignaturesAsync(reader, SignedPackageVerifierSettings.GetVerifyCommandDefaultPolicy(),ct,Guid.NewGuid()).ConfigureAwait(false);
            bool ok = result.IsSigned && result.IsValid;
            report.Add(new("NuGet signature verification",ok ? "Passed NuGet integrity and certificate policy checks." :
                "Verification failed. Check the original package, certificate chain and trust store.",ok));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            report.Add(new("Signature unavailable","Unable to verify this package. " + ex.Message,false));
        }
    }
}

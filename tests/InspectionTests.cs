using System.IO.Compression;
using NuGetDesktop;
using Xunit;

public class InspectionTests
{
    static Archive WithFile(Archive package,string path,byte[] data,bool symbols = false)
    {
        using var buffer = new MemoryStream();
        using (var original = package.Open()) original.CopyTo(buffer);
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, true))
        {
            if (symbols) zip.GetEntry("lib/net8.0/Example.dll")!.Delete();
            using var file = zip.CreateEntry(path).Open();
            file.Write(data);
        }
        return new Archive(buffer.ToArray(), symbols);
    }

    [Fact]
    public async Task ManagedMetadataAndMatchingSymbols()
    {
        var package = Workflow.Fixture("1.0.0");
        var symbols = WithFile(package,"lib/net8.0/Example.pdb",
            File.ReadAllBytes(Path.ChangeExtension(typeof(Archive).Assembly.Location,".pdb")),true);
        var report = AssemblyReport.Read(package,"lib/net8.0/Example.dll",symbols);
        Assert.True(report.Symbols);
        Assert.Contains(report.Documents,d => d.Path.EndsWith("Archive.cs") && d.Hash.Length > 0);
        Assert.True(report.Deterministic);
        Assert.True(report.CompilerFlags);
        Assert.Contains("Archive.cs",report.Sections["Sources"]);
        Assert.Contains("NuGetDesktop.Archive",report.Sections["Types"]);
        Assert.Contains("NuGet.Packaging",report.Sections["References"]);
        Assert.Contains("AssemblyTitle",report.Sections["Attributes"]);
        var findings = await PackageHealth.Analyze(package,symbols,default);
        Assert.Contains(findings,f => f.Check == "Matching portable symbols" && f.Passed == true);
        Assert.Contains(findings,f => f.Check == "Signature" && f.Detail.Contains("Unsigned"));
        Assert.Contains(findings,f => f.Check == "license" && f.Passed == false);
        Assert.Contains(findings,f => f.Check == "README" && f.Passed == true);
    }

    [Fact]
    public async Task InvalidSymbolsAndMalformedBinariesAreReported()
    {
        var package = Workflow.Fixture("1.0.0");
        var symbols = WithFile(package,"lib/net8.0/Example.pdb",
            File.ReadAllBytes(Path.ChangeExtension(typeof(InspectionTests).Assembly.Location,".pdb")),true);
        Assert.Throws<InvalidDataException>(() => AssemblyReport.Read(package,"lib/net8.0/Example.dll",symbols));
        var broken = WithFile(package,"bad.dll",[1,2,3]);
        var findings = await PackageHealth.Analyze(broken,null,default);
        Assert.Contains(findings,f => f.Check == "bad.dll" && f.Passed == false);
        Assert.Contains(findings,f => f.Check == "Matching portable symbols" && f.Detail.Contains("Example.dll") && f.Passed == false);
        Assert.Contains(findings,f => f.Check == "Compiler flags" && f.Passed == null);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PackageHealth.Analyze(broken,null,new CancellationToken(true)));
    }

    [Fact]
    public async Task LocalInspectorDetectsChangedArchive()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var package = Workflow.Fixture("1.0.0");
            var path = Path.Combine(folder.FullName,package.FileName);
            await package.Save(path,default);
            var view = Archive.InspectFile(path);
            Assert.Equal(0,view.Capacity);
            Assert.Equal(package.Preview("README.md"),view.Preview("README.md"));
            await File.AppendAllTextAsync(path,"changed");
            Assert.Throws<IOException>(() => view.Open());
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public async Task FolderExtractionIsScopedAndDoesNotOverwrite()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var package = Workflow.Fixture("1.0.0");
            var path = await PackageFiles.ExtractFolder(package,"lib/",folder.FullName,default);
            Assert.True(File.Exists(Path.Combine(path,"net8.0","Example.dll")));
            Assert.False(File.Exists(Path.Combine(path,"README.md")));
            Assert.NotEqual(path,await PackageFiles.ExtractFolder(package,"lib/",folder.FullName,default));
            var invalid = WithFile(package,"lib/./bad",[1]);
            await Assert.ThrowsAsync<InvalidDataException>(() => PackageFiles.ExtractFolder(invalid,"lib/",folder.FullName,default));
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void BrowseTypesAndReadEmbeddedResource()
    {
        var package = WithFile(Workflow.Fixture("1.0.0"),"test.dll",File.ReadAllBytes(typeof(InspectionTests).Assembly.Location));
        var type = BinaryBrowser.Types(package,"test.dll").Single(t => t.Name == nameof(InspectionTests));
        var members = BinaryBrowser.Members(package,"test.dll",type.Row).ToArray();
        Assert.Contains(members,m => m.Contains("public Void BrowseTypesAndReadEmbeddedResource()"));
        Assert.Contains(": Object",members);
        var entry = BinaryBrowser.Resources(package,"test.dll").Single(r => r.Name == "Example.txt");
        Assert.Contains("MIT",System.Text.Encoding.UTF8.GetString(BinaryBrowser.Resource(package,"test.dll",entry)));
    }

    [Fact]
    public void SourceMappingsAndChecksums()
    {
        var mappings = new Dictionary<string,string> { ["/src/*"]="https://example.org/*", ["/src/a/*"]="https://example.org/x/*" };
        Assert.Equal("https://example.org/x/a%20b.cs",SourceDocument.Resolve("/src/a/a b.cs",mappings)?.AbsoluteUri);
        Assert.Null(SourceDocument.Resolve("/src/../file",mappings));
        byte[] source = [10,20,30];
        var doc = new SourceDocument("example.cs",null,new Guid("8829d00f-11b8-4213-878b-770e8597ac16"),
            System.Security.Cryptography.SHA256.HashData(source),[0,0,0,0,..source]);
        Assert.True(doc.Matches(doc.ReadEmbedded()));
        Assert.False(doc.Matches([30]));
        Assert.True(doc.MatchesWithOtherLineEndings([13,10,20,30]));
        Assert.False(doc.MatchesWithOtherLineEndings([13,10,20,31]));
        Assert.Null((doc with { Algorithm = Guid.Empty }).Matches(source));
        using var buffer = new MemoryStream();
        buffer.Write(BitConverter.GetBytes(source.Length));
        using (var zip = new DeflateStream(buffer,CompressionMode.Compress,true)) zip.Write(source);
        Assert.Equal(source,(doc with { Embedded = buffer.ToArray() }).ReadEmbedded());
    }

    [Fact]
    public void AccountRequestsStayOnProviderAndUseCommit()
    {
        var sha = new string('a',40);
        var hub = new Uri("https://api.github.com");
        var lab = new Uri("https://example.org");
        var source = new Uri($"https://raw.githubusercontent.com/user/repo/{sha}/file.cs");
        Assert.Equal($"https://api.github.com/repos/user/repo/contents/file.cs?ref={sha}",Shell.SourceApi(source,hub)?.AbsoluteUri);
        Assert.Null(Shell.SourceApi(source,lab));
        Assert.Null(Shell.SourceApi(new Uri("https://raw.githubusercontent.com/user/repo/main/file.cs"),hub));
        var raw = new Uri($"https://example.org/group/repo/-/raw/{sha}/a/file.cs");
        Assert.Equal($"https://example.org/api/v4/projects/group%2Frepo/repository/files/a%2Ffile.cs/raw?ref={sha}",Shell.SourceApi(raw,lab)?.AbsoluteUri);
        Assert.Null(Shell.SourceApi(raw,hub));
    }
}

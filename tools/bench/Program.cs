using System.Diagnostics;
using System.IO.Compression;
using NuGetDesktop;
var folder = Directory.CreateTempSubdirectory("NugetPerf");
try
{
    var bytes = new byte[1024 * 1024];
    new Random(7).NextBytes(bytes);
    for (int i = 0; i < 50; i++)
    {
        var id = "Fixture." + i;
        using var zip = ZipFile.Open(Path.Combine(folder.FullName, id + ".1.0.0.nupkg"), ZipArchiveMode.Create);
        using (var writer = new StreamWriter(zip.CreateEntry(id + ".nuspec").Open())) writer.Write($"<package><metadata><id>{id}</id><version>1.0.0</version><authors>Test</authors><description>Example</description></metadata></package>");
        using var stream = zip.CreateEntry("lib/net8.0/Fixture.dll", CompressionLevel.NoCompression).Open();
        stream.Write(bytes);
    }
    var catalog = new Catalog(new Feed("Fixture", folder.FullName));
    async Task Run(string name, Func<Task> test)
    {
        await test();
        List<double> times = [];
        var alloc = GC.GetTotalAllocatedBytes(true);
        for (int i = 0; i < 7; i++)
        {
            var watch = Stopwatch.StartNew();
            await test();
            times.Add(watch.Elapsed.TotalMilliseconds);
        }
        Console.WriteLine($"{name} {times.Order().ElementAt(3):F1}ms median, {(GC.GetTotalAllocatedBytes(true) - alloc) / 7.0 / 1048576:F2} MiB mean allocated");
    }
    await Run("Browse", () => catalog.Search("", false, null, 0, 25, default));
    await Run("Framework", () => catalog.Search("", false, new FrameworkFilter(["net8.0"]), 0, 25, default));
    await Run("Load archive", () => Archive.Load(Path.Combine(folder.FullName, "Fixture.1.1.0.0.nupkg"), default));
}
finally { folder.Delete(true); }

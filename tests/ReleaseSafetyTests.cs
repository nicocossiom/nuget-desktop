using NuGetDesktop;
using Xunit;

public class ReleaseSafetyTests
{
    [Theory]
    [InlineData("https://registry.test/symbols", false)]
    [InlineData("https://registry.test:8443/package", true)]
    [InlineData("https://other.test/package", true)]
    public void ChecksEveryPublishOrigin(string url, bool expected) =>
        Assert.Equal(expected, Shell.CrossOrigin("https://registry.test/index.json", url));

    [Theory]
    [InlineData("https://github.com/account/repo", true)]
    [InlineData("https://user@host/releases", false)]
    [InlineData("http://host/releases", false)]
    [InlineData("https://host/releases?query=1", false)]
    [InlineData("https://host/releases#anchor", false)]
    public void ValidatesReleaseFeed(string input, bool valid) =>
        Assert.Equal(valid, Shell.ReleaseSource(input) != null);

    [Fact]
    public async Task CancelledSavePreservesOriginal()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "saved");
            File.WriteAllText(path, "original");
            using var cancel = new CancellationTokenSource();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Shell.ReplaceLocalFile(path, s =>
            {
                s.WriteByte(42);
                cancel.Cancel();
                return Task.CompletedTask;
            }, cancel.Token));
            Assert.Equal("original", File.ReadAllText(path));
            Assert.Single(dir.GetFiles());
            await Shell.ReplaceLocalFile(path, s => s.WriteAsync(new byte[] { 42 }).AsTask(), default);
            Assert.Equal(42, Assert.Single(File.ReadAllBytes(path)));
        }
        finally { dir.Delete(true); }
    }
}

using NuGet.Configuration;

namespace NuGetDesktop;

internal static class NuGetAccess
{
    const string Name = "CredentialProvider.NuGetDesktop";

    internal static void Install(string path)
    {
        var home = path == GroupFeeds.ConfigPath
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget")
            : Path.GetDirectoryName(path)!;
        var target = Path.Combine(home, "plugins", "netcore", Name);
        var source = Path.Combine(AppContext.BaseDirectory, "provider");
        if (!File.Exists(Path.Combine(source, Name + ".dll"))) throw new IOException("Missing NuGet credential provider.");
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source).OrderBy(f => f.EndsWith(Name + ".dll", StringComparison.Ordinal)))
        {
            var destination = Path.Combine(target, Path.GetFileName(file));
            var temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.Copy(file, temp);
                File.Move(temp, destination, true);
            }
            finally { File.Delete(temp); }
        }
    }

    internal static SessionLogin? Read(string path, string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.UserInfo.Length == 0
            ? new CredentialVault(path).Load<SessionLogin>("nuget", uri.AbsoluteUri) : null;

    internal static void Save(string path, string address, SessionLogin login)
    {
        var uri = new Uri(address);
        if (uri.Scheme != "https" || uri.UserInfo.Length != 0 ||
            !new CredentialVault(path).Store("nuget", uri.AbsoluteUri, login))
            throw new IOException($"Could not save credentials in {CredentialVault.Name}.");
    }

    internal static void Attach(PackageSource source, SessionLogin login) =>
        source.Credentials = new PackageSourceCredential(source.Name, login.User, login.Password, true, "basic");
}

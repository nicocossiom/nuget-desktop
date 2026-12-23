using TextMateSharp.Grammars;
using TextMateSharp.Internal.Grammars.Reader;
using TextMateSharp.Internal.Types;
using TextMateSharp.Registry;
using TextMateSharp.Themes;

namespace NuGetDesktop.Markdown;

// Use one registry so embedded languages (e.g. JSON in HTTP) can use built-in scopes.
internal sealed class GrammarCatalog(RegistryOptions defaults) : IRegistryOptions
{
    static readonly Dictionary<string, string> Scopes = new()
    {
        ["kotlin"] = "source.kotlin",
        ["scala"] = "source.scala",
        ["graphql"] = "source.graphql",
        ["toml"] = "source.toml",
        ["terraform"] = "source.hcl.terraform",
        ["hcl"] = "source.hcl",
        ["bicep"] = "source.bicep",
        ["http"] = "source.http",
        ["proto"] = "source.proto",
        ["dotenv"] = "source.dotenv"
    };

    static readonly Dictionary<string, string> Resources = Scopes.ToDictionary(x => x.Value, x => $"grammars.{x.Key}.json");

    internal static string? Resolve(string name) => Scopes.GetValueOrDefault(name.TrimStart('.') switch
    {
        "kt" or "kts" => "kotlin",
        "sc" => "scala",
        "gql" or "graphqls" => "graphql",
        "tf" or "tfvars" => "terraform",
        "bicepparam" => "bicep",
        "rest" => "http",
        "protobuf" or "proto3" => "proto",
        "env" => "dotenv",
        var key => key
    });

    public IRawGrammar GetGrammar(string scopeName)
    {
        if (!Resources.TryGetValue(scopeName, out var resource)) return defaults.GetGrammar(scopeName);
        using var stream = typeof(GrammarCatalog).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidDataException($"Missing grammar {resource}");
        using var reader = new StreamReader(stream);
        return GrammarReader.ReadGrammarSync(reader);
    }

    public ICollection<string> GetInjections(string scopeName) => defaults.GetInjections(scopeName);
    public IRawTheme GetTheme(string scopeName) => defaults.GetTheme(scopeName);
    public IRawTheme GetDefaultTheme() => defaults.GetDefaultTheme();
}

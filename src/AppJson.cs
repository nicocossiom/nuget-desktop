using System.Text.Json;
using System.Text.Json.Serialization;

namespace NuGetDesktop;

[JsonSerializable(typeof(Preferences))]
[JsonSerializable(typeof(Shell.SavedGit))]
[JsonSerializable(typeof(SessionLogin))]
[JsonSerializable(typeof(GitLabOAuth.TokenResponse))]
[JsonSerializable(typeof(JsonElement))]
internal partial class AppJson : JsonSerializerContext { }

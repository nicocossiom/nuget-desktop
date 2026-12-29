using NuGet.Protocol.Plugins;
using NuGet.Common;
using NuGet.Configuration;
using NuGetDesktop;
using System.Text.Json.Serialization;

if (!args.Contains("-Plugin", StringComparer.OrdinalIgnoreCase)) return;
var handlers = new RequestHandlers();
void Register<T>(MessageMethod method, Func<Message, T> response) where T : class =>
    handlers.TryAdd(method, new Handler<T>(response));
Register(MessageMethod.Initialize, _ => new InitializeResponse(MessageResponseCode.Success));
Register(MessageMethod.SetLogLevel, _ => new SetLogLevelResponse(MessageResponseCode.Success));
Register(MessageMethod.GetOperationClaims, _ => new GetOperationClaimsResponse([OperationClaim.Authentication]));
Register(MessageMethod.GetAuthenticationCredentials, message =>
{
    var request = MessageUtilities.DeserializePayload<GetAuthenticationCredentialsRequest>(message);
    var path = Path.Combine(NuGetEnvironment.GetFolderPath(NuGetFolderPath.UserSettingsDirectory), Settings.DefaultSettingsFileName);
    // Only explicit grants for this exact HTTPS service index are visible to NuGet.
    var uri = request.Uri;
    var login = !request.IsRetry && uri.IsAbsoluteUri && uri.Scheme == "https" && uri.UserInfo.Length == 0
        ? new CredentialVault(path).Load<SessionLogin>("nuget", uri.AbsoluteUri) : null;
    return login == null
        ? new GetAuthenticationCredentialsResponse(null, null, null, null, MessageResponseCode.NotFound)
        : new GetAuthenticationCredentialsResponse(login.User, login.Password, null, ["Basic"], MessageResponseCode.Success);
});
var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
using var plugin = await PluginFactory.CreateFromCurrentProcessAsync(handlers,
    ConnectionOptions.CreateDefault(), CancellationToken.None);
plugin.Closed += (_, _) => done.TrySetResult();
await done.Task;

sealed class Handler<T>(Func<Message, T> respond) : IRequestHandler where T : class
{
    public CancellationToken CancellationToken => CancellationToken.None;
    public Task HandleResponseAsync(IConnection connection, Message message, IResponseHandler handler, CancellationToken ct) =>
        handler.SendResponseAsync(message, respond(message), ct);
}

namespace NuGetDesktop
{
    internal record SessionLogin(string User, string Password);
    [JsonSerializable(typeof(SessionLogin))]
    internal partial class AppJson : JsonSerializerContext { }
}

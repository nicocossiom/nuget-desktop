using Avalonia.Controls;
using Avalonia.Threading;
using System.Text.Json;

namespace NuGetDesktop;

internal sealed record RotationPlan(long Id, DateOnly Expires, int Days)
{
    internal static bool Rejected(Exception error) =>
        error is HttpRequestException { StatusCode: System.Net.HttpStatusCode.Unauthorized };
    internal bool IsExpired(DateOnly today) => today >= Expires;
    internal DateOnly Due => Expires.AddDays(-Math.Min(7, Days / 2));
    internal static async Task<RotationPlan> Inspect(HttpClient http, Uri server, string token, CancellationToken ct)
    {
        var info = await GitLabRegistry.Get(http, server, "personal_access_tokens/self", token, ct);
        if (!info.GetProperty("active").GetBoolean() || info.TryGetProperty("revoked", out var revoked) && revoked.GetBoolean())
            throw new HttpRequestException("Inactive token", null, System.Net.HttpStatusCode.Unauthorized);
        if (!info.GetProperty("scopes").EnumerateArray().Any(s => s.GetString() == "api"))
            throw new InvalidOperationException();
        var end = DateOnly.ParseExact(info.GetProperty("expires_at").GetString()!, "yyyy-MM-dd",
            System.Globalization.CultureInfo.InvariantCulture);
        var start = DateOnly.FromDateTime(info.GetProperty("created_at").GetDateTimeOffset().UtcDateTime);
        var days = Math.Min(365, end.DayNumber - start.DayNumber);
        if (days < 1) throw new InvalidOperationException();
        return new(info.GetProperty("id").GetInt64(), end, days);
    }

    internal async Task<(string Token, RotationPlan Plan)> Rotate(HttpClient http, Uri server, string token, DateOnly today, int? manualDays = null)
    {
        var lifetime = manualDays ?? Days;
        if (lifetime is < 2 or > 365 || manualDays == null && today < Due || IsExpired(today)) throw new InvalidOperationException();
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(server, "/api/v4/personal_access_tokens/self/rotate"));
        request.Headers.Add("PRIVATE-TOKEN", token);
        request.Content = new FormUrlEncodedContent(new Dictionary<string,string> {
            ["expires_at"] = today.AddDays(lifetime).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
        });
        using var response = await http.SendAsync(request);
        response.EnsureSuccessStatusCode();
        using var result = JsonDocument.Parse(await response.Content.ReadAsStreamAsync());
        var root = result.RootElement;
        var replacement = root.GetProperty("token").GetString();
        if (string.IsNullOrEmpty(replacement)) throw new InvalidOperationException();
        return (replacement, new(root.GetProperty("id").GetInt64(),
            DateOnly.ParseExact(root.GetProperty("expires_at").GetString()!, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), lifetime));
    }
}

public sealed partial class Shell
{
    readonly DispatcherTimer renewalTimer = new() { Interval = TimeSpan.FromHours(6) };
    bool rotating;
    void StartRenewals()
    {
        renewalTimer.Tick += (_, _) => CheckRenewals();
#if !BROWSER
        Closed += (_, _) => renewalTimer.Stop();
        Closing += (_, e) => { if (rotating) { e.Cancel = true; status.Text = "Finishing GitLab token rotation. Please close again shortly."; } };
#endif
        renewalTimer.Start();
        RefreshNotices();
        CheckRenewals();
    }

    readonly StackPanel tokenNotices = Stack(4);
    Uri? reconnectServer;
    static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    void RefreshNotices()
    {
        tokenNotices.Children.Clear();
        foreach (var (server, account) in accounts)
        {
            if (account.Session != null) continue;
            var text = account.RotationWarning;
            if (text == null && account.Plan == null && account.Info is { } info && info.Expires <= Today.AddDays(7))
                text = $"Token expires {info.Expires:yyyy-MM-dd} UTC.";
            if (text == null) continue;
            tokenNotices.Children.Add(Columns("*,Auto", Label($"{server.Authority} · {text}", 14, account.Reconnect ? "Fail" : "Ink"),
                Button(account.Reconnect ? "Reconnect GitLab" : "Manage token", () =>
                {
                    reconnectServer = server;
                    OpenSettings("Integrations");
                    reconnectServer = null;
                })));
        }
    }

    Control RotationSettings(Uri server, GitAccount account, Action reconnect)
    {
        if (account.Session != null) return Label("Reconnect with a personal access token for NuGet access.", 13, "Muted");
        var box = Stack(6);
        void Draw()
        {
            box.Children.Clear();
            if (account.RotationWarning != null) box.Children.Add(Label(account.RotationWarning, 13, "Fail"));
            if (account.Info is { } info)
                box.Children.Add(Label($"Expires {info.Expires:yyyy-MM-dd} at 00:00 UTC", 14));
            if (account.LastRotation is { } last)
                box.Children.Add(Label($"Last renewed {last:yyyy-MM-dd} UTC", 13, "Muted"));
            if (account.Reconnect)
            {
                box.Children.Add(Button("Set up a new token", reconnect, true));
                return;
            }
            if (!state.RememberedGitLab.Contains(server.AbsoluteUri))
            {
                box.Children.Add(Label(L("Remember this account to enable renewal."), 13, "Muted"));
                return;
            }
            if (account.Info == null || account.RotationWarning == VerificationFailed)
            {
                box.Children.Add(Button("Check token", () => CheckRenewals(server)));
                return;
            }
            var plan = account.Plan;
            if (plan != null)
                box.Children.Add(Label($"Automatic renewal from {plan.Due:yyyy-MM-dd} UTC · {plan.Days} days per renewal", 13));
            else if (account.Info.Days < 2)
                box.Children.Add(Label("Choose a longer lifetime to enable automatic renewal.", 13, "Muted"));
            else
                box.Children.Add(Label(L("Automatic renewal is off. Only enable it for a dedicated token. All other copies will stop working."), 13, "Muted"));
            var actions = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 };
            box.Children.Add(actions);
            if (account.Info.Days >= 2)
                actions.Children.Add(Button(plan == null ? "Enable automatic renewal" : "Disable automatic renewal", () =>
                {
                    if (!account.Refresh.Wait(0)) return;
                    try
                    {
                        var next = plan == null ? account.Info : null;
                        if (!SavePlan(server, account, next)) throw new InvalidOperationException();
                        account.Plan = next;
                        account.RotationWarning = null;
                    }
                    catch { account.RotationWarning = "Could not save renewal settings. Check secure storage."; }
                    finally { account.Refresh.Release(); Draw(); RefreshNotices(); }
                    if (account.Plan != null) CheckRenewals(server);
                }));
            actions.Children.Add(Button("Renew now…", () =>
            {
                actions.Children.Clear();
                var days = new[] { account.Info.Days, 30, 90, 180, 365 }.Where(d => d >= 2).Distinct().ToArray();
                var duration = new ComboBox { ItemsSource = days.Select(d => $"{d} days").ToArray(), SelectedIndex = 0 };
                box.Children.Add(Label("Other copies stop working immediately. The selected lifetime also applies to future renewals. Your server may limit it.", 13, "Muted"));
                box.Children.Add(Row(duration, Button("Renew now", () =>
                {
                    if (duration.SelectedIndex >= 0) CheckRenewals(server, days[duration.SelectedIndex]);
                }, true), Button("Cancel", Draw)));
            }));
        }
        box.AttachedToVisualTree += (_, _) => { account.RefreshRotation = Draw; Draw(); };
        box.DetachedFromVisualTree += (_, _) => { if (account.RefreshRotation == Draw) account.RefreshRotation = null; };
        Draw();
        return box;
    }

    bool SavePlan(Uri server, GitAccount account, RotationPlan? plan, bool reconnect = false) =>
        vault.Store("gitlab", server.AbsoluteUri, new SavedGit(account.User, account.Token, null, "", plan, account.Info, account.LastRotation, reconnect));

    void UpdateWindowsToken(Uri server, GitAccount account, string old)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            foreach (var source in GroupFeeds.ReplaceToken(GroupFeeds.ConfigPath, server, account.User, old, account.Token))
                state.UpdateCredential(source);
        }
        catch { account.RotationWarning = "Token saved. Update NuGet.Config manually."; }
    }

    const string VerificationFailed = "Could not verify the token. Check the connection, token permissions and secure storage.";
    async void CheckRenewals(Uri? only = null, int? manualDays = null)
    {
        if (OperatingSystem.IsBrowser() || rotating || appClosed) return;
        foreach (var (server, account) in accounts.ToArray())
        {
            if (appClosed || account.Session != null || account.Reconnect || only != null && server != only ||
                !account.Refresh.Wait(0)) continue;
            var today = Today;
            var wasAutomatic = account.Plan != null;
            var posted = false;
            var ownsRotation = false;
            try
            {
                if (accounts.GetValueOrDefault(server) != account) continue;
                if (account.Info?.IsExpired(today) == true)
                {
                    account.Reconnect = true;
                    account.RotationWarning = "GitLab token expired. Create a new token to reconnect.";
                    continue;
                }
                var old = account.Token;
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                var info = await RotationPlan.Inspect(GitLabRegistry.Http, server, old, timeout.Token);
                if (account.RotationWarning == VerificationFailed) account.RotationWarning = null;
                account.Info = info;
                if (appClosed || rotating || manualDays == null && (!wasAutomatic || today < info.Due)) continue;
                using var gate = new FileStream(state.FileName + ".rotation.lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
                var saved = vault.Load<SavedGit>("gitlab", server.AbsoluteUri);
                if (saved?.Reconnect == true || saved?.Token != old || saved.Plan != account.Plan || wasAutomatic && account.Plan?.Id != info.Id)
                    throw new InvalidOperationException();
                rotating = ownsRotation = true;
                // Disarm before POST. Replaying a revoked token can invalidate its replacement.
                if (!SavePlan(server, account, null, reconnect: true)) throw new InvalidOperationException();
                account.Plan = null;
                posted = true;
                var replacement = await info.Rotate(GitLabRegistry.Http, server, old, today, manualDays);
                account.Token = replacement.Token;
                account.Info = replacement.Plan;
                account.LastRotation = today;
                ResetReads();
                var next = wasAutomatic ? replacement.Plan : null;
                if (!SavePlan(server, account, next)) throw new InvalidOperationException();
                account.Plan = next;
                account.RotationWarning = null;
                UpdateWindowsToken(server, account, old);
                status.Text = $"{server.Authority} · GitLab token renewed until {replacement.Plan.Expires:yyyy-MM-dd} UTC.";
            }
            catch (Exception ex) when (RotationPlan.Rejected(ex))
            {
                account.Reconnect = true;
                account.RotationWarning = "GitLab rejected this token. It may have expired or been revoked.";
            }
            catch (HttpRequestException ex) when (posted && ex.StatusCode == System.Net.HttpStatusCode.BadRequest)
            {
                if (!SavePlan(server, account, null)) account.Reconnect = true;
                account.RotationWarning = "Renewal refused. Try a shorter lifetime and check automatic renewal settings.";
            }
            catch (Exception)
            {
                if (posted) account.Reconnect = true;
                account.RotationWarning = posted ? "Renewal interrupted. Reconnect and check NuGet.Config." :
                    VerificationFailed;
            }
            finally
            {
                if (account.Reconnect)
                {
                    if (!posted && state.RememberedGitLab.Contains(server.AbsoluteUri))
                    {
                        var stored = vault.Load<SavedGit>("gitlab", server.AbsoluteUri);
                        if (stored?.Token == account.Token) SavePlan(server, account, null, reconnect: true);
                    }
                    await ForgetPrivateCache();
                }
                if (ownsRotation) rotating = false;
                account.Refresh.Release();
                if (!appClosed) { account.RefreshRotation?.Invoke(); RefreshNotices(); }
            }
        }
    }
}

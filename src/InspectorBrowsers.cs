using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using NuGetDesktop.Markdown;
using System.Text;

namespace NuGetDesktop;

public sealed partial class Shell
{
    static ContentControl PreviewHost() => new() { HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Stretch };
    Control TextPreview(string name,string text) => CodePreview(new SelectableTextBlock
        { FontFamily = new FontFamily("Cascadia Mono,Consolas,Menlo,monospace"), FontSize = 13 },name,text);

    Control TypeBrowser(Archive archive,string path,TypeEntry[] types)
    {
        var tree = new TreeView { Name = "AssemblyTypes" };
        foreach (var group in types.GroupBy(t => t.Namespace).OrderBy(g => g.Key))
        {
            var ns = new TreeViewItem { Header = group.Key == "" ? L("Global namespace") : group.Key };
            ns.Items.Add("…");
            ns.Expanded += (_,e) =>
            {
                if (e.Source != ns || ns.Items[0] is not string) return;
                ns.Items.Clear();
                foreach (var type in group.OrderBy(t => t.Name))
                {
                    var item = new TreeViewItem { Header = type.Name };
                    item.Items.Add("…");
                    item.Expanded += async (_,args) =>
                    {
                        if (args.Source != item || item.Items.Count == 0 || item.Items[0] is not string) return;
                        item.Items[0] = Label(L("Loading…"));
                        try
                        {
                            var members = await Task.Run(() => BinaryBrowser.Members(archive,path,type.Row).Take(1001).ToArray());
                            item.Items.Clear();
                            foreach (var line in members.Take(1000)) item.Items.Add(Label(line,13));
                            if (members.Length > 1000) item.Items.Add(Label(L("Preview truncated")));
                        }
                        catch (Exception) { item.Items.Clear(); item.Items.Add(Label(L("Preview unavailable"))); }
                    };
                    ns.Items.Add(item);
                }
            };
            tree.Items.Add(ns);
        }
        return tree;
    }

    Control ResourceBrowser(Archive archive,string path,ResourceEntry[] entries,string summary)
    {
        if (entries.Length == 0) return TextPreview(path,summary);
        var picker = new ComboBox { ItemsSource = entries, PlaceholderText = L("Select a resource"), HorizontalAlignment = HorizontalAlignment.Stretch };
        var body = PreviewHost();
        Task<byte[]> Read(ResourceEntry item,CancellationToken ct) => Task.Run(() => BinaryBrowser.Resource(archive,path,item),ct);
        var save = Button("Extract file…",() => Work(L("Extracting"),async ct =>
        {
            if (picker.SelectedItem is not ResourceEntry item) return;
            var target = await StorageProvider.SaveFilePickerAsync(new() { SuggestedFileName = Path.GetFileName(item.Name.Replace('\\','/')) });
            if (target == null) return;
            var bytes = await Read(item,ct);
            await SaveFile(target,s => s.WriteAsync(bytes,ct).AsTask(),ct);
        }));
        save.IsEnabled = false;
        picker.SelectionChanged += (_,_) =>
        {
            if (picker.SelectedItem is not ResourceEntry item) return;
            save.IsEnabled = true;
            body.Content = Label(L("Loading…"));
            Work(L("Reading file"),async ct =>
            {
                try
                {
                    var bytes = await Read(item,ct);
                    ct.ThrowIfCancellationRequested();
                    var ext = Path.GetExtension(item.Name).ToLowerInvariant();
                    if (ext is ".png" or ".jpeg" or ".jpg" or ".svg" or ".gif" or ".bmp" or ".webp" or ".ico")
                        body.Content = new Image { Source = PreviewBitmap(bytes,ext), Stretch = Stretch.Uniform };
                    else if (bytes.Take(4096).Contains((byte)0))
                        body.Content = TextPreview("hex",FileSize(bytes.Length)+"\n"+string.Join("\n",bytes.Take(4096).Chunk(16).Select(b => Convert.ToHexString(b))));
                    else body.Content = TextPreview(item.Name,Encoding.UTF8.GetString(bytes,0,Math.Min(256 << 10,bytes.Length)) +
                        (bytes.Length > 256 << 10 ? "\n"+L("Preview truncated") : ""));
                }
                catch (Exception) when (!ct.IsCancellationRequested) { body.Content = Label(L("Preview unavailable")); }
            });
        };
        return Above(Columns("*,Auto",picker,save),body);
    }

    internal static Uri? SourceApi(Uri url,Uri server)
    {
        if (url.Scheme != "https" || url.UserInfo + url.Query + url.Fragment != "" || server.Scheme != "https") return null;
        var parts = url.AbsolutePath.TrimStart('/').Split('/').Select(Uri.UnescapeDataString).ToArray();
        if (parts.Any(p => p is "" or "." or ".." || p.IndexOfAny(['/','\\','%']) >= 0)) return null;
        static bool Commit(string s) => s.Length is 40 or 64 && s.All(char.IsAsciiHexDigit);
        static string Escape(string value) => Uri.EscapeDataString(value);
        if (server.Authority == "api.github.com" && url.Authority == "raw.githubusercontent.com" &&
            parts.Length >= 4 && Commit(parts[2]))
            return new Uri(server,$"/repos/{Escape(parts[0])}/{Escape(parts[1])}/contents/{string.Join("/",parts.Skip(3).Select(Escape))}?ref={parts[2]}");
        if (server.Authority == "api.github.com") return null;
        int raw = Array.IndexOf(parts,"raw");
        if (url.Authority != server.Authority || raw < 2 || parts.Length <= raw+2 || !Commit(parts[raw+1])) return null;
        var project = string.Join("/",parts.Take(parts[raw-1] == "-" ? raw-1 : raw));
        return new Uri(server,$"/api/v4/projects/{Escape(project)}/repository/files/{Escape(string.Join("/",parts.Skip(raw+2)))}/raw?ref={parts[raw+1]}");
    }

    Control SourceBrowser(List<SourceDocument> docs,string summary,Feed? feed)
    {
        if (docs.Count == 0) return TextPreview("sources",summary);
        var picker = new ComboBox { Name = "SourceFiles", ItemsSource = docs, PlaceholderText = L("Select a source file"), HorizontalAlignment = HorizontalAlignment.Stretch };
        var body = PreviewHost();
        body.Content = TextPreview("sources",summary);
        var result = Label("",13,"Muted");
        var auth = new CheckBox { Content = L("Use connected account") };
        var lab = feed == null ? null : GitLabRegistry.Server(feed);
        var hub = feed?.GitHubUser;
        var server = lab != null && accounts.ContainsKey(lab) ? lab :
            hub != null && github.ContainsKey(hub) && GitHubPackages.Owner(feed!.Address) != null ? new Uri("https://api.github.com") : null;
        auth.IsVisible = server != null;
        if (server != null) auth.Content += " · " + server.Authority;
        async Task<byte[]?> Read(SourceDocument doc,bool authenticated,CancellationToken ct)
        {
            if (doc.Embedded != null) return await Task.Run(doc.ReadEmbedded,ct);
            if (doc.Url is not { } url) return null;
            if (!authenticated) return await RemoteImages.Fetch(url,ct);
            if (server == null || SourceApi(url,server) is not { } api) return null;
            using var request = new HttpRequestMessage(HttpMethod.Get,api);
            request.Headers.UserAgent.ParseAdd("NuGetDesktop/1.0");
            if (lab == null) request.Headers.Accept.ParseAdd("application/vnd.github.raw+json");
            request.Headers.Authorization = new("Bearer",lab == null ? github[hub!].Login.Password : await ApiToken(lab,ct));
            using var response = await GitHubPackages.Http.SendAsync(request,ct);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync(ct) : null;
        }
        static string Status(SourceDocument doc,byte[] bytes,bool? matches) => matches switch
        {
            true => "Checksum verified",
            false when doc.MatchesWithOtherLineEndings(bytes) => "Line endings differ",
            false => "Checksum mismatch",
            _ => "Checksum unavailable"
        };
        void Load()
        {
            if (picker.SelectedItem is not SourceDocument doc) return;
            body.Content = null;
            result.Text = L("Loading…");
            Work(L("Reading file"),async ct =>
            {
                try
                {
                    var bytes = await Read(doc,auth.IsChecked == true,ct);
                    ct.ThrowIfCancellationRequested();
                    if (bytes == null) { result.Text = L("Source unavailable"); return; }
                    result.Text = (doc.Embedded != null ? L("Embedded") : doc.Url!.Authority) + " · " +
                        L(Status(doc,bytes,doc.Matches(bytes)));
                    body.Content = TextPreview(doc.Path,Encoding.UTF8.GetString(bytes));
                }
                catch (Exception) when (!ct.IsCancellationRequested) { result.Text = L("Source unavailable"); }
            });
        }
        picker.SelectionChanged += (_,_) => Load();
        auth.IsCheckedChanged += (_,_) => Load();
        var verify = Button("Verify sources",() => Work(L("Verify sources"),async ct =>
        {
            var authenticated = auth.IsChecked == true;
            int checkedCount = 0, matched = 0;
            await Task.Yield();
            var failures = new StringBuilder();
            foreach (var doc in docs)
            {
                ct.ThrowIfCancellationRequested();
                if (checkedCount % 10 == 0) await Task.Delay(1,ct);
                result.Text = $"{++checkedCount} / {docs.Count}";
                bool? ok = null;
                string reason = "Source unavailable";
                try
                {
                    if (await Read(doc,authenticated,ct) is { } bytes)
                    {
                        ok = doc.Matches(bytes);
                        reason = Status(doc,bytes,ok);
                    }
                }
                catch (Exception) when (!ct.IsCancellationRequested) { }
                if (ok == true) matched++;
                else failures.AppendLine($"{L(reason)} · {doc.Path}");
            }
            ct.ThrowIfCancellationRequested();
            result.Text = $"{L("Verified")} · {matched} / {docs.Count}";
            body.Content = TextPreview("sources",failures.ToString()+ "\n"+summary);
        }));
        return Above(Stack(5,picker,new WrapPanel { Children = { verify,auth } },result),body);
    }
}

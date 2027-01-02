// Caça-bugs do Blox Code. Each check asserts what SHOULD happen; a failure means the bug is there.
// Run: dotnet run --project bug-hunt   (exit code = number of bugs reproduced)
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using BloxCode.Core;
using BloxCode.UI;
using BugHunt;

if (args is ["--window", var how, var sign])
    return WindowProgram.Run(how, sign);

string sandbox = Path.Combine(Path.GetTempPath(), "bloxcode-bughunt-" + Guid.NewGuid().ToString("N")[..8]);
Directory.CreateDirectory(sandbox);
// Must happen before anything touches Paths: every file goes under the sandbox.
Environment.SetEnvironmentVariable("BLOXCODE_LAYOUT", "xdg");
Environment.SetEnvironmentVariable("HOME", sandbox);
foreach (var v in new[] { "XDG_DATA_HOME", "XDG_CONFIG_HOME", "XDG_STATE_HOME", "XDG_CACHE_HOME" })
    Environment.SetEnvironmentVariable(v, null);
Paths.EnsureCreated();
if (!Paths.Base.StartsWith(sandbox, StringComparison.OrdinalIgnoreCase))
    throw new Exception("Refusing to run: Paths.Base is not inside the sandbox: " + Paths.Base);

int bugs = 0, ok = 0;
void Check(string id, string name, Action body)
{
    // BUGHUNT_ONLY=T runs the ones whose names start with that.
    if (Environment.GetEnvironmentVariable("BUGHUNT_ONLY") is { Length: > 0 } only && !id.StartsWith(only, StringComparison.Ordinal))
        return;
    try
    {
        body();
        ok++;
        Console.WriteLine($"ok    {id} {name}");
    }
    catch (Exception ex)
    {
        bugs++;
        Console.WriteLine($"BUG   {id} {name}\n      -> {ex.GetType().Name}: {ex.Message}");
    }
}
void Expect(bool condition, string what)
{
    if (!condition) throw new Exception(what);
}

// Whoever runs this may be playing.
void CloseAllWithRobloxClosed()
{
    var real = Optimizer.Pc;
    Optimizer.Pc = new FakePc();
    try { BloxCode.Core.Integrations.CloseAll(); }
    finally { Optimizer.Pc = real; }
}

const string Job = "0f5c3e2a-1b2c-4d5e-8f90-123456789abc";
string Line(string text) => $"2026-11-10T20:03:57.727Z,348.727173,1b98,6 {text}";

// ---------- B1: a place ID too big for a long kills the log follower ----------
Check("B1", "um número enorme no log não derruba o leitor do log", () =>
{
    var parser = new ActivityParser();
    parser.Feed(Line($"[FLog::Output] ! Joining game '{Job}' place 99999999999999999999 at 1.2.3.4"));
});
Check("B1b", "universeid enorme no log não derruba o leitor", () =>
{
    var parser = new ActivityParser();
    parser.Feed(Line($"[FLog::Output] ! Joining game '{Job}' place 123 at 1.2.3.4"));
    parser.Feed(Line("[FLog::GameJoinLoadTime] Report game_join_loadtime: placeid:123, join_time:1.2, universeid:99999999999999999999"));
});
Check("B1c", "o leitor do log continua depois de uma linha ruim (FollowAsync)", () =>
{
    string dir = Path.Combine(sandbox, "rlogs");
    Directory.CreateDirectory(dir);
    string log = Path.Combine(dir, "0.700_20261110T200000Z_Player_ABCD_last.log");
    File.WriteAllLines(log, new[]
    {
        Line($"[FLog::Output] ! Joining game '{Job}' place 99999999999999999999 at 1.2.3.4"),
        Line($"[FLog::Output] ! Joining game '{Job}' place 555 at 1.2.3.4"),
        Line("[FLog::Network] serverId: 1.2.3.4|53260"),
    });
    var parser = new ActivityParser();
    long joined = 0;
    parser.Joined += s => joined = s.PlaceId;
    var task = RobloxLog.FollowAsync(log, parser.Feed, () => false, DateTime.UtcNow, CancellationToken.None, dir, followNewer: false);
    try { task.Wait(TimeSpan.FromSeconds(5)); } catch (AggregateException) { }
    Expect(!task.IsFaulted, "FollowAsync terminou com erro: " + task.Exception?.InnerException?.Message);
    Expect(joined == 555, $"o jogo seguinte (555) devia ser lido; lido: {joined}");
});

// ---------- B2: History.json corrupt -> the next write wipes it with no backup ----------
Check("B2", "histórico corrompido não é apagado sem backup", () =>
{
    Directory.CreateDirectory(Paths.StateDir);
    string broken = "[{\"PlaceId\": 1, \"Name\": \"Meu jogo\", \"JoinedAt\": \"2026-11-01T10:00:00Z\"}, {\"PlaceId\": 2, ";   // cut short
    File.WriteAllText(GameHistory.FilePath, broken);
    GameHistory.HideFromRecent(999);   // any change: here, hiding a game that isn't even there
    string after = File.ReadAllText(GameHistory.FilePath);
    bool backup = Directory.EnumerateFiles(Paths.StateDir, "History.json.*").Any(f => File.ReadAllText(f) == broken);
    Expect(after.Contains("Meu jogo") || backup, $"o arquivo virou '{after.Trim()}' e nenhuma cópia do original foi guardada");
});

Check("B2b", "histórico preso por outro programa (antivírus) não é sobrescrito", () =>
{
    string good = "[{\"PlaceId\": 7, \"Name\": \"Guardado\", \"JoinedAt\": \"2026-11-01T10:00:00Z\"}]";
    File.WriteAllText(GameHistory.FilePath, good);
    using (var held = new FileStream(GameHistory.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        GameHistory.Joined(new GameSession(8, Job, "1.2.3.4", ServerKind.Public, null, DateTime.UtcNow), null);
    string after = File.ReadAllText(GameHistory.FilePath);
    Expect(after.Contains("Guardado"), $"o histórico virou '{after.Trim()}'");
});

// ---------- B3: a null entry in History.json crashes the recent games ----------
Check("B3", "entrada nula no histórico não quebra a lista de recentes", () =>
{
    File.WriteAllText(GameHistory.FilePath, "[null, {\"PlaceId\": 5, \"Name\": \"x\", \"JoinedAt\": \"2026-11-01T10:00:00Z\"}]");
    var recent = GameHistory.Recent(4);
    var stats = GameHistory.Stats(TimeSpan.FromDays(7));
    Expect(recent.Count == 1, "esperava 1 jogo");
});

Check("B3b", "jogo sem nome (\"Name\": null) no histórico não quebra os recentes", () =>
{
    File.WriteAllText(GameHistory.FilePath, "[{\"PlaceId\": 5, \"Name\": null, \"JoinedAt\": \"2026-11-01T10:00:00Z\"}]");
    foreach (var game in GameHistory.Recent(4))
        GameHistory.PlainName(game.Name);   // what HomePage.GameCard does for each card
});

// ---------- B4: links the composer should understand ----------
Check("B4", "link de servidor privado mantém o código do servidor", () =>
{
    string? args = RobloxLink.ToLaunchArgs("https://www.roblox.com/games/920587237/Adopt-Me?privateServerLinkCode=48211234567890");
    Expect(args is not null && args.Contains("48211234567890"), $"virou '{args}': o código do servidor privado sumiu, entra num servidor público");
});
Check("B5", "o próprio link 'Join server' do Blox Code é aceito na barra", () =>
{
    var session = new GameSession(920587237, Job, "1.2.3.4", ServerKind.Public, null, DateTime.UtcNow);
    string link = RobloxGames.JoinLink(session);
    string? args = RobloxLink.ToLaunchArgs(link);
    Expect(args is not null, $"'{link}' foi recusado (\"That doesn't look like a Roblox game link\")");
    Expect(args!.Contains(Job), $"virou '{args}': o servidor (gameInstanceId) sumiu");
});
Check("B6", "link de compartilhamento do Roblox (roblox.com/share) é aceito", () =>
{
    string? args = RobloxLink.ToLaunchArgs("https://www.roblox.com/share?code=6c0a1b2c3d4e5f&type=Server");
    Expect(args is not null, "recusado");
});

Check("X6", "links que já funcionavam continuam iguais", () =>
{
    var cases = new (string Input, string? Expected)[]
    {
        ("920587237", "roblox://experiences/start?placeId=920587237"),
        ("  https://www.roblox.com/games/920587237/Adopt-Me  ", "roblox://experiences/start?placeId=920587237"),
        ("roblox.com/pt-br/games/123/x", "roblox://experiences/start?placeId=123"),
        ("roblox://experiences/start?placeId=1", "roblox://experiences/start?placeId=1"),
        ("", ""),
        ("hello", null),
        ("https://www.roblox.com/games/start?placeId=abc", null),
        ("https://www.roblox.com/games/1/x?privateServerLinkCode=a%20b%22", "roblox://experiences/start?placeId=1"),
        ("https://www.roblox.com/games/1/x?privateServerLinkCode=%E0%A4%A", "roblox://experiences/start?placeId=1"),
        ("https://www.roblox.com/games/start?placeId=7&gameInstanceId=not-a-guid", "roblox://experiences/start?placeId=7"),
        ("https://www.roblox.com/share?code=abc", null),
    };
    foreach (var (input, expected) in cases)
    {
        string? got = RobloxLink.ToLaunchArgs(input);
        Expect(got == expected, $"'{input}' -> '{got}', esperado '{expected}'");
    }
});

// ---------- B7: Discord text cut in the middle of an emoji ----------
Check("B7", "nome de jogo cortado para o Discord não parte um emoji ao meio", () =>
{
    string name = new string('a', 126) + "😀😀";   // the cut at 127 lands between the two halves of an emoji
    var session = new GameSession(1, Job, "1.2.3.4", ServerKind.Public, null, DateTime.UtcNow);
    JsonObject activity = ActivityWatcher.BuildActivity(session, new GameInfo(1, name, "Criador", null));
    string details = activity["details"]!.GetValue<string>();
    bool lone = details.Where((c, i) => char.IsHighSurrogate(c) && (i + 1 >= details.Length || !char.IsLowSurrogate(details[i + 1]))).Any();
    Expect(!lone, "o texto enviado ao Discord termina com meio emoji (surrogate solto): " + JsonSerializer.Serialize(details[^3..]));
});

// ---------- B8: a profile imported from a file skips the flag checks ----------
Check("B8", "importar perfil recusa nomes de flag inválidos (como o editor faz)", () =>
{
    // What FastFlagsPage.OnImportProfile stores (before the fix: ParseJson's result as-is).
    var (flags, skipped) = FastFlagValidator.ValidOnly(FastFlagValidator.ParseJson("{\"Isso não é flag\": 1, \"FFlagOk\": true, \"DFIntX\": {\"a\": 1}, \"DFIntY\": \"60\"}"));
    var invalid = flags.Where(f => FastFlagValidator.ValidateName(f.Key) is not null || FastFlagValidator.ValidateValue(f.Key, f.Value) is not null).ToList();
    Expect(invalid.Count == 0, $"{invalid.Count} entradas inválidas entram no perfil: " + string.Join(", ", invalid.Select(f => $"{f.Key}={f.Value}")));
    Expect(flags.Count == 2 && skipped == 2 && flags["FFlagOk"] == "True" && flags["DFIntY"] == "60", $"esperava FFlagOk e DFIntY, 2 puladas; veio {flags.Count}/{skipped}");
});

// ---------- B9: the Roblox version name isn't checked before it becomes a folder that gets deleted ----------
Check("B9", "nome de versão do Roblox não sai da pasta Versions", () =>
{
    // Before the fix Deployment.GetInfo only checked StartsWith("version-") and the Bootstrapper did
    // Path.Combine(Versions, guid): this name pointed outside Versions, at a folder that got deleted.
    foreach (string guid in new[] { @"version-x\..\..\..\..\Documents", "version-../../x", "version-", "version-0123456789ABCDEF", "Version-0123456789abcdef", "version-0123456789abcdef0" })
    {
        Expect(!Deployment.IsValidVersionGuid(guid), $"'{guid}' foi aceito como versão");
        bool threw = false;
        try { Deployment.VersionFolder(guid); } catch (InvalidDataException) { threw = true; }
        Expect(threw, $"VersionFolder('{guid}') não recusou");
    }
    string ok = Deployment.VersionFolder("version-0123456789abcdef");
    Expect(ok == Path.Combine(Path.GetFullPath(Paths.Versions), "version-0123456789abcdef"), "uma versão válida devia ficar dentro de Versions: " + ok);
});

// ---------- B10: Settings.json with a null flag value ----------
Check("B10", "Settings.json com valor de flag null carrega sem erro e sem null", () =>
{
    Directory.CreateDirectory(Paths.Config);
    File.WriteAllText(Paths.SettingsFile, "{\"FastFlags\": {\"FFlagX\": null, \"DFIntTaskSchedulerTargetFps\": \"240\"}}");
    Store.Load();
    Expect(Store.Settings.FastFlags.Values.All(v => v is not null), "um valor null chegou ao app");
});

// ---------- B11: after Play from the menu, the background watcher kept the menu lock ----------
Check("B11", "fechar a janela de configurações libera o menu mesmo com o processo ainda vivo", () =>
{
    string name = "BloxCode-Menu-bughunt-" + Guid.NewGuid().ToString("N")[..8];
    var field = typeof(BloxCode.App).GetField("_menuLock", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    field.SetValue(null, new Mutex(true, name, out _));
    BloxCode.App.MenuClosed();   // MainWindow.Closed; the process carries on (watcher)
    bool reopened = false;
    var other = new Thread(() =>
    {
        using var second = new Mutex(true, name, out reopened);
        if (reopened) second.ReleaseMutex();
    });
    other.Start();
    other.Join();
    Expect(reopened, "outra abertura ainda acha que o menu está aberto");
    BloxCode.App.MenuClosed();   // a second call (OnExit) is harmless
});

// ---------- B12: the launch link's one-time login ticket was written to the log ----------
Check("B12", "o ticket de login do link (gameinfo:) não vai para o log", () =>
{
    string link = "roblox-player:1+launchmode:play+gameinfo:SECRETTICKET_abc123+launchtime:1+placelauncherurl:https%3A%2F%2Fx";
    string masked = Logger.Mask($"args: -player {link}");
    Expect(!masked.Contains("SECRETTICKET"), "o ticket apareceu: " + masked);
    Expect(masked.Contains("gameinfo:***+launchtime:1"), "o resto do link mudou: " + masked);
    Expect(Logger.Mask("nada a esconder") == "nada a esconder", "mudou uma linha comum");
});

// ---------- extras: things that held up ----------
Check("X1", "atualização pelo GitHub: versão nova chega inteira, e o que não bate é recusado", () =>
{
    byte[] program = new byte[300_000];
    new Random(7).NextBytes(program);
    string sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(program));
    string repo = Updater.Repository ?? throw new Exception("a compilação não segue nenhum repositório");
    // A stand-in for GitHub: /releases/latest redirects to the tag, the API describes it, /download/ has the file.
    string tag = "v99.0.0", digest = "sha256:" + sha, extra = "\"draft\":false,\"prerelease\":false";
    int latestStatus = 302, apiCalls = 0, downloads = 0, brokenDownloads = 0, wait = 0;
    var listener = new System.Net.HttpListener();
    int port;
    using (var probe = new System.Net.Sockets.TcpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0)))
        port = ((System.Net.IPEndPoint)probe.Client.LocalEndPoint!).Port;
    listener.Prefixes.Add($"http://127.0.0.1:{port}/");
    listener.Start();
    _ = Task.Run(async () =>
    {
        while (listener.IsListening)
        {
            System.Net.HttpListenerContext c;
            try { c = await listener.GetContextAsync(); } catch { return; }
            try
            {
                string path = c.Request.Url!.AbsolutePath;
                byte[] body = Array.Empty<byte>();
                if (path == $"/{repo}/releases/latest")
                {
                    await Task.Delay(wait);
                    c.Response.StatusCode = latestStatus;
                    if (latestStatus == 302) c.Response.RedirectLocation = tag == "" ? $"/{repo}/releases" : $"/{repo}/releases/tag/{tag}";
                }
                else if (path == $"/repos/{repo}/releases/tags/{tag}")
                {
                    apiCalls++;
                    body = System.Text.Encoding.UTF8.GetBytes($$$"""
                        {"tag_name":"{{{tag}}}",{{{extra}}},"assets":[
                          {"name":"BloxCode-x86_64.AppImage","state":"uploaded","size":1,"digest":"{{{digest}}}"},
                          {"name":"BloxCode.exe","state":"uploaded","size":{{{program.Length}}},"digest":"{{{digest}}}","browser_download_url":"http://evil.example/x"}]}
                        """);
                }
                else if (path == $"/{repo}/releases/download/{tag}/BloxCode.exe")
                {
                    downloads++;
                    body = brokenDownloads-- > 0 ? program[..1000] : program;
                }
                else if (!path.StartsWith($"/{repo}/releases")) c.Response.StatusCode = 404;
                c.Response.ContentLength64 = body.Length;
                if (c.Request.HttpMethod != "HEAD") await c.Response.OutputStream.WriteAsync(body);
                c.Response.Close();
            }
            catch { }
        }
    });
    using var http = new System.Net.Http.HttpClient();
    UpdateInfo? Look(int ms = 3000) => Updater.CheckAsync(http, TimeSpan.FromMilliseconds(ms), CancellationToken.None).GetAwaiter().GetResult();
    string Get(UpdateInfo u) => Updater.DownloadAsync(http, u, new Progress<(long, long)>(), CancellationToken.None).GetAwaiter().GetResult();
    string Error(Action a) { try { a(); return ""; } catch (Exception ex) { return Updater.Explain(ex); } }
    try
    {
        // Only a server on this PC may stand in for GitHub (nothing here reaches the network: the name can't exist).
        Environment.SetEnvironmentVariable("BLOXCODE_UPDATE_SERVER", $"http://127.0.0.1:{port}");
        var update = Look() ?? throw new Exception("não viu a versão nova");
        Expect(update.Version == new Version(99, 0, 0) && update.Sha256 == sha, "leu errado: " + update);
        Expect(update.DownloadUrl == $"http://127.0.0.1:{port}/{repo}/releases/download/v99.0.0/BloxCode.exe", "endereço: " + update.DownloadUrl);
        brokenDownloads = 1;   // The first try is cut short; the second goes through.
        Expect(File.ReadAllBytes(Get(update)).SequenceEqual(program) && downloads == 2, $"o arquivo não chegou inteiro ({downloads} tentativas)");

        int left = Directory.GetFiles(Updater.UpdatesFolder).Length;
        Expect(Error(() => Get(update with { Sha256 = new string('0', 64) })).Length > 0, "aceitou um arquivo diferente do publicado");
        Expect(Directory.GetFiles(Updater.UpdatesFolder).Length == left, "o arquivo recusado ficou no disco");

        apiCalls = 0;
        tag = "v" + Updater.Current; Expect(Look() is null, "ofereceu a mesma versão");
        tag = "v1.0.0"; Expect(Look() is null, "ofereceu uma versão antiga");
        tag = "beta"; Expect(Look() is null, "aceitou uma tag que não é versão");
        tag = ""; Expect(Look() is null, "repositório sem release");
        Expect(apiCalls == 0, $"perguntou à API {apiCalls} vez(es) sem versão nova");

        tag = "v99.0.0";
        extra = "\"draft\":false,\"prerelease\":true"; Expect(Look() is null, "ofereceu uma pré-versão");
        extra = "\"draft\":false,\"prerelease\":false";
        digest = ""; Expect(Error(() => Look()).Length > 0, "aceitou um release sem SHA-256");
        digest = "sha256:" + sha;
        latestStatus = 429; Expect(Error(() => Look()).Length > 0, "não avisou do limite do GitHub");
        latestStatus = 302; wait = 1500;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Expect(Error(() => Look(300)).Length > 0 && clock.ElapsedMilliseconds < 1200, $"internet lenta segurou a abertura por {clock.ElapsedMilliseconds} ms");
    }
    finally
    {
        Environment.SetEnvironmentVariable("BLOXCODE_UPDATE_SERVER", null);
        listener.Close();
    }
    foreach (string bad in new[] { "v1", "1.2.3.4", "v1.2.3-beta", "../v1.2.3", "v1.2.3/x", "vv1.2.3", "" })
        Expect(!Updater.TryParseTag(bad, out _) , $"aceitou a tag \"{bad}\"");
});
Check("X2", "argumentos estranhos não quebram o LaunchSettings", () =>
{
    foreach (var args in new[] { new[] { "-player" }, new[] { "-channel" }, new[] { "", " ", "--", "/" }, new[] { "-player", "-uninstall" }, new[] { new string('a', 100_000) } })
        LaunchSettings.Parse(args);
    var s = LaunchSettings.Parse(new[] { "-player", "roblox-player:1+launchmode:play -uninstall -quiet" });
    Expect(s.Mode == LaunchMode.Player, "um link com -uninstall dentro mudou o modo");
});
Check("X3", "barra aceita entradas extremas sem erro", () =>
{
    foreach (string input in new[] { "", "   ", "\0\0", new string('9', 100_000), "😀", "‮123", "roblox.com/games/abc", "-1", "1e9", "NaN" })
        RobloxLink.ToLaunchArgs(input);
});
Check("X4", "JSON de flags malformado gera erro tratável, não trava", () =>
{
    foreach (string text in new[] { "", "{", "[1,2]", new string('[', 100_000), "{\"a\":" + new string('1', 1_000_000) + "}" })
    {
        try { FastFlagValidator.ParseJson(text); } catch (JsonException) { }
    }
});
Check("X5", "PlainName e Duration com entradas estranhas", () =>
{
    foreach (string name in new[] { "", "🎃", "[🎃]", "()", new string('x', 100_000), "‮ evil" })
        GameHistory.PlainName(name);
    GameHistory.Duration(TimeSpan.FromDays(-3));
    GameHistory.Ago(DateTime.UtcNow.AddYears(5));
});

// ================= Funções novas =================

Check("F1", "importar do Bloxstrap/Fishstrap traz flags, mods e preferências sem mexer na origem", () =>
{
    string fake = Path.Combine(sandbox, "fake-localappdata");
    string fish = Path.Combine(fake, "Fishstrap");
    Directory.CreateDirectory(Path.Combine(fish, "Modifications", "ClientSettings"));
    Directory.CreateDirectory(Path.Combine(fish, "Modifications", "content", "sounds"));
    File.WriteAllText(Path.Combine(fish, "Modifications", "ClientSettings", "ClientAppSettings.json"),
        "{\"DFIntTaskSchedulerTargetFps\": 144, \"FFlagDebugGraphicsPreferVulkan\": true, \"Lixo\": 1}");
    File.WriteAllText(Path.Combine(fish, "Modifications", "content", "sounds", "ouch.ogg"), "som");
    File.WriteAllText(Path.Combine(fish, "Settings.json"), "{\"UseDiscordRichPresence\": false, \"ShowServerDetails\": false, \"ConfirmLaunches\": true}");
    Directory.CreateDirectory(Path.Combine(fake, "Bloxstrap"));   // empty: not offered

    Store.Load();
    Store.Settings.FastFlags.Clear();
    var found = LauncherImport.Find(fake);
    Expect(found.Count == 1 && found[0].Name == "Fishstrap" && found[0].Flags == 2 && found[0].Mods == 1, $"encontrado: {string.Join(", ", found)}");

    var result = LauncherImport.Import(found[0]);
    Expect(result.Flags == 2 && result.SkippedFlags == 1 && result.Mods == 1 && result.Settings == 3, $"resultado: {result}");
    Expect(Store.Settings.FastFlags["DFIntTaskSchedulerTargetFps"] == "144" && Store.Settings.FastFlags["FFlagDebugGraphicsPreferVulkan"] == "True", "flags não aplicadas");
    Expect(Store.Settings.FastFlagProfiles.ContainsKey("Fishstrap"), "perfil Fishstrap não criado");
    Expect(File.ReadAllText(Path.Combine(Paths.Modifications, "content", "sounds", "ouch.ogg")) == "som", "mod não copiado");
    Expect(!Store.Settings.DiscordRichPresence && !Store.Settings.ShowServerLocation && Store.Settings.ConfirmLaunches, "preferências não vieram");
    Expect(File.Exists(Path.Combine(fish, "Modifications", "content", "sounds", "ouch.ogg")), "a origem foi alterada");

    // A second import doesn't overwrite a mod the user already has, and existing flags stay put.
    File.WriteAllText(Path.Combine(Paths.Modifications, "content", "sounds", "ouch.ogg"), "meu");
    Store.Settings.FastFlags = new() { ["FFlagMinha"] = "True" };
    var again = LauncherImport.Import(found[0]);
    Expect(again.Mods == 0 && File.ReadAllText(Path.Combine(Paths.Modifications, "content", "sounds", "ouch.ogg")) == "meu", "sobrescreveu um mod do usuário");
    Expect(Store.Settings.FastFlags.Count == 1 && Store.Settings.FastFlags.ContainsKey("FFlagMinha"), "trocou as flags que o usuário já tinha");
});

Check("F2", "aviso de servidor tem botão que copia o convite (e o convite funciona na barra)", () =>
{
    var session = new GameSession(920587237, Job, "1.2.3.4", ServerKind.Public, null, DateTime.UtcNow);
    string invite = RobloxGames.JoinLink(session);
    Expect(RobloxLink.ToLaunchArgs(invite)?.Contains(Job) == true, "o convite não abre o servidor na barra");
    // The rest opens a real notice window and writes the clipboard: only with BUGHUNT_UI=1.
    if (Environment.GetEnvironmentVariable("BUGHUNT_UI") != "1")
        return;

    string? label = null;
    string stage = "start";
    Exception? error = null;
    var ui = new Thread(() =>
    {
        try
        {
            stage = "app";
            var app = new BloxCode.App();
            app.InitializeComponent();
            stage = "theme";
            BloxCode.UI.ThemeManager.Apply(AppTheme.Dark);
            stage = "toast";
            BloxCode.UI.ToastWindow.Show(new Notice("Connected to a server", "Location: São Paulo, BR", "Copy invite link", invite));
            var toast = ((List<BloxCode.UI.ToastWindow>)typeof(BloxCode.UI.ToastWindow).GetField("Shown", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!).Last();
            var button = (System.Windows.Controls.Button)toast.FindName("ActionButton");
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                stage = "tick";
                try {
                // A screenshot of the corner, for the report.
                var area = System.Windows.SystemParameters.WorkArea;
                using var bmp = new System.Drawing.Bitmap(420, 200);
                using (var g = System.Drawing.Graphics.FromImage(bmp))
                    g.CopyFromScreen((int)(area.Right * 1.0) - 420, (int)area.Bottom - 200, 0, 0, bmp.Size);
                bmp.Save(Path.Combine(Path.GetTempPath(), "bloxcode-f2-toast.png"));
                stage = "click";
                button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                } catch (Exception ex) { error = ex; System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown(); return; }
                // The copy runs on its own thread for up to 2 s; read the button after that.
                var after = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2600) };
                after.Tick += (_, _) => { after.Stop(); label = button.Content as string; System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown(); };
                after.Start();
            };
            timer.Start();
            stage = "waiting";
            System.Windows.Threading.Dispatcher.Run();
        }
        catch (Exception ex) { error = ex; }
    });
    ui.SetApartmentState(ApartmentState.STA);
    ui.IsBackground = true;
    ui.Start();
    Expect(ui.Join(TimeSpan.FromSeconds(20)), $"a janela de aviso não respondeu em 20 s (parou em: {stage})");
    if (error is not null) throw error;
    Expect(label == "Copied", $"o botão diz '{label}'");
    // Reading the clipboard back isn't possible in every environment (a sandboxed shell sees it empty);
    // "Copied" only shows once Clipboard.SetDataObject returned without an error.
});

Check("F3", "perfil gráfico por jogo vale só para aquele jogo e não mexe nas flags salvas", () =>
{
    Store.Load();
    Store.Settings.FastFlags = new() { ["FFlagMinha"] = "True" };
    Store.Settings.FastFlagProfiles["Max FPS"] = new() { ["DFIntTaskSchedulerTargetFps"] = "240" };
    GameProfiles.Set(111, GameProfiles.PresetPrefix + "Lowest");
    GameProfiles.Set(222, GameProfiles.ProfilePrefix + "Max FPS");
    GameProfiles.Set(333, GameProfiles.ProfilePrefix + "Apagado");

    Expect(GameProfiles.PlaceIdOf("roblox://experiences/start?placeId=111") == 111, "placeId do roblox://");
    Expect(GameProfiles.PlaceIdOf("roblox-player:1+launchmode:play+placelauncherurl:https%3A%2F%2Fassetgame.roblox.com%2Fgame%2FPlaceLauncher.ashx%3Frequest%3DRequestGame%26placeId%3D222+browsertrackerid:1") == 222, "placeId do link do navegador");
    Expect(GameProfiles.PlaceIdOf("roblox-player:1+launchmode:app") is null, "sem jogo");

    var lowest = GameProfiles.FlagsForLaunch("roblox://experiences/start?placeId=111", out string? used1);
    Expect(used1 == "Lowest preset" && lowest.ContainsKey("FFlagMinha") && lowest.Count > 1, $"preset: {used1}, {lowest.Count} flags");
    var profile = GameProfiles.FlagsForLaunch("roblox://experiences/start?placeId=222", out string? used2);
    Expect(used2 == "Max FPS profile" && profile.Count == 1 && profile["DFIntTaskSchedulerTargetFps"] == "240", $"perfil: {used2}");
    var other = GameProfiles.FlagsForLaunch("roblox://experiences/start?placeId=999", out string? used3);
    Expect(used3 is null && ReferenceEquals(other, Store.Settings.FastFlags), "outro jogo devia usar as flags normais");
    var deleted = GameProfiles.FlagsForLaunch("roblox://experiences/start?placeId=333", out string? used4);
    Expect(used4 is null && deleted.ContainsKey("FFlagMinha"), "perfil apagado devia cair nas flags normais");
    Expect(Store.Settings.FastFlags.Count == 1, "as flags salvas mudaram");

    Store.Load();   // survives a save and reload
    Expect(GameProfiles.ChoiceFor(111) == "preset:Lowest" && GameProfiles.ChoiceFor(222) == "profile:Max FPS", "não foi salvo");
    GameProfiles.Set(111, null);
    Expect(GameProfiles.ChoiceFor(111) is null, "não limpou");
});

Check("F4", "atalho de jogo na área de trabalho (com o ícone do jogo) e jogos fixados", () =>
{
    // Pinned games survive a damaged Settings.json: nulls and repeats are dropped.
    File.WriteAllText(Paths.SettingsFile, "{\"PinnedGames\": [null, {\"PlaceId\": 5, \"Name\": null}, {\"PlaceId\": 5, \"Name\": \"x\"}, {\"PlaceId\": 0}]}");
    Store.Load();
    Expect(Store.Settings.PinnedGames.Count == 1 && Store.Settings.PinnedGames[0].Name == "", $"fixados: {Store.Settings.PinnedGames.Count}");

    // The icon: the real game icon from Roblox, made into an .ico Windows can read.
    using var http = new System.Net.Http.HttpClient();
    var info = RobloxGames.GetAsync(http, 920587237, null, CancellationToken.None).GetAwaiter().GetResult();
    Expect(info?.IconUrl is not null, "o Roblox não devolveu o ícone do jogo (sem internet?)");
    string folder = Path.Combine(sandbox, "Desktop");
    Directory.CreateDirectory(folder);
    string lnk = BloxCode.Core.GameShortcuts.CreateAsync(http, 920587237, "Adopt Me! [🎃] <test>", info!.IconUrl, folder).GetAwaiter().GetResult();
    Expect(Path.GetFileName(lnk) == "Adopt Me! test.lnk" || Path.GetFileName(lnk) == "Adopt Me! test.lnk", $"nome do atalho: {Path.GetFileName(lnk)}");
    string ico = Path.Combine(BloxCode.Core.GameShortcuts.IconsFolder, "920587237.ico");
    Expect(File.Exists(ico), "o ícone não foi salvo");
    var frame = System.Windows.Media.Imaging.BitmapDecoder.Create(new Uri(ico), System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames[0];
    Expect(frame.PixelWidth == 256 && frame.PixelHeight == 256, $"ícone {frame.PixelWidth}x{frame.PixelHeight}");

    dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
    dynamic link = shell.CreateShortcut(lnk);
    string args = link.Arguments, icon = link.IconLocation;
    Expect(args == "-player \"roblox://experiences/start?placeId=920587237\"", $"argumentos: {args}");
    Expect(icon.StartsWith(ico, StringComparison.OrdinalIgnoreCase), $"ícone do atalho: {icon}");
});

Check("F5", "programas que abrem com o Roblox: abre uma vez só e fecha só o que o Blox Code abriu", () =>
{
    Store.Load();
    // A copy with a name of its own: another group's ping.exe would pass for this one, already open.
    string ping = Path.Combine(sandbox, "f5-ping.exe");
    File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), ping, overwrite: true);
    Store.Settings.Integrations = new()
    {
        new Integration { Name = "Ping", Path = ping, Arguments = "-n 60 127.0.0.1", CloseWithRoblox = true },
        new Integration { Name = "Sumiu", Path = @"C:\nao\existe\programa.exe" },
    };
    Store.State.IntegrationProcesses.Clear();

    BloxCode.Core.Integrations.StartAll();
    Expect(Store.State.IntegrationProcesses.Count == 1, $"esperava 1 programa aberto, foram {Store.State.IntegrationProcesses.Count}");
    int pid = Store.State.IntegrationProcesses[0].Pid;
    Thread.Sleep(800);
    BloxCode.Core.Integrations.StartAll();   // a second launch: it is already open
    Expect(Store.State.IntegrationProcesses.Count == 1, "abriu o mesmo programa duas vezes");

    // An entry whose start time doesn't match (the ID was reused by another program) is left alone.
    var stranger = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ping, "-n 60 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true })!;
    Store.State.IntegrationProcesses.Add(new StartedIntegration { Pid = stranger.Id, StartedAt = DateTime.UtcNow.AddHours(-3), Path = ping });

    CloseAllWithRobloxClosed();
    Thread.Sleep(500);
    bool ours = true;
    try { using var p = System.Diagnostics.Process.GetProcessById(pid); ours = !p.HasExited; } catch (ArgumentException) { ours = false; }
    bool theirs = !stranger.HasExited;
    stranger.Kill();
    Expect(!ours, "o programa aberto pelo Blox Code não foi fechado");
    Expect(theirs, "fechou um programa que o Blox Code não abriu");
    Expect(Store.State.IntegrationProcesses.Count == 0, "a lista não foi limpa");
});

Check("F6", "status do Roblox: lê a página de status e explica um problema", () =>
{
    // A reply in status.io's shape, with an outage.
    var bad = RobloxStatus.Parse("{\"result\":{\"status_overall\":{\"status\":\"Partial Service Disruption\",\"status_code\":400},"
        + "\"status\":[{\"name\":\"Player\",\"status\":\"Partial Service Disruption\",\"status_code\":400},{\"name\":\"User\",\"status\":\"Operational\",\"status_code\":100}],"
        + "\"incidents\":[{\"name\":\"Players unable to join experiences\"}]}}");
    Expect(!bad.AllGood && bad.Problems.Count == 2, $"problemas: {string.Join(" | ", bad.Problems)}");
    string? note = RobloxStatus.Explain(bad);
    Expect(note is not null && note.Contains("Players unable to join experiences") && note.Contains("Player: Partial Service Disruption"), note ?? "sem nota");
    var good = RobloxStatus.Parse("{\"result\":{\"status_overall\":{\"status\":\"Operational\",\"status_code\":100},\"status\":[{\"name\":\"Player\",\"status\":\"Operational\",\"status_code\":100}],\"incidents\":[]}}");
    Expect(good.AllGood && RobloxStatus.Explain(good) is null, "tudo certo devia ficar calado");
    Expect(RobloxStatus.Explain(null) is null, "sem resposta devia ficar calado");

    // The real page answers, in that shape.
    using var http = new System.Net.Http.HttpClient();
    var live = RobloxStatus.GetAsync(http, CancellationToken.None).GetAwaiter().GetResult();
    Expect(live is not null, "a página de status do Roblox não respondeu");
    Console.WriteLine($"      (status do Roblox agora: {live!.Summary}{(live.Problems.Count > 0 ? " — " + string.Join("; ", live.Problems) : "")})");
});

Check("F7", "configurações do Roblox: lê e grava só os valores, o resto do arquivo fica igual", () =>
{
    // A copy of the real file (the original is only read).
    string real = BloxCode.Core.RobloxSettingsFile.DefaultPath;
    Expect(File.Exists(real), "não há GlobalBasicSettings_13.xml neste PC para testar");
    string copy = Path.Combine(sandbox, "GlobalBasicSettings_13.xml");
    File.Copy(real, copy);
    string before = File.ReadAllText(copy);

    var read = BloxCode.Core.RobloxSettingsFile.Read(copy);
    Expect(read is not null, "não leu");
    var changed = read! with { MouseSensitivity = 2.35, Volume = 0.4, Quality = 7, Fullscreen = !read.Fullscreen, PerformanceStats = true };
    Expect(BloxCode.Core.RobloxSettingsFile.Write(changed, copy), "não gravou");
    var again = BloxCode.Core.RobloxSettingsFile.Read(copy)!;
    Expect(again == changed with { MouseSensitivity = 2.35 }, $"releu {again}");

    // Every line but the changed settings is byte for byte the same.
    var a = before.Split('\n'); var b = File.ReadAllText(copy).Split('\n');
    Expect(a.Length == b.Length, $"número de linhas mudou ({a.Length} -> {b.Length})");
    var diff = a.Zip(b).Where(p => p.First != p.Second).Select(p => System.Text.RegularExpressions.Regex.Match(p.Second, "name=\"(\\w+)\"").Groups[1].Value).ToList();
    var allowed = new[] { "MouseSensitivity", "MasterVolume", "SavedQualityLevel", "GraphicsQualityLevel", "Fullscreen", "PerformanceStatsVisible", "ReducedMotion", "CameraYInverted" };
    Expect(diff.All(allowed.Contains), "mudou outras linhas: " + string.Join(", ", diff.Where(d => !allowed.Contains(d))));
    Expect(File.Exists(copy + ".bloxcode-backup") && File.ReadAllText(copy + ".bloxcode-backup") == before, "sem cópia do original");
    Expect(BloxCode.Core.RobloxSettingsFile.Read(Path.Combine(sandbox, "nao-existe.xml")) is null, "arquivo inexistente devia dar null");
});

if (Environment.GetEnvironmentVariable("BUGHUNT_SKIP_SERVERS") != "1") Check("F8", "lista de servidores de um jogo e link para entrar num servidor escolhido", () =>
{
    using var http = new System.Net.Http.HttpClient();
    var full = ServerBrowser.GetAsync(http, 920587237, ServerSort.MostPlayers, null, CancellationToken.None).GetAwaiter().GetResult();
    Expect(full.Servers.Count > 0, "nenhum servidor (sem internet?)");
    Expect(full.Servers.All(s => s.Playing < s.MaxPlayers), "veio servidor cheio");
    var empty = ServerBrowser.GetAsync(http, 920587237, ServerSort.FewestPlayers, null, CancellationToken.None).GetAwaiter().GetResult();
    Expect(empty.Servers.Count > 0 && empty.Servers.Average(s => s.Playing) < full.Servers.Average(s => s.Playing), "ordem por jogadores não funcionou");
    if (full.NextCursor is { } cursor)
    {
        var next = ServerBrowser.GetAsync(http, 920587237, ServerSort.MostPlayers, cursor, CancellationToken.None).GetAwaiter().GetResult();
        // Live lists shift between requests (the window skips repeats); the next page must still bring new ones.
        Expect(next.Servers.Count(s => full.Servers.All(f => f.Id != s.Id)) > 0, "a página seguinte não trouxe servidores novos");
    }
    string args = ServerBrowser.JoinArgs(920587237, full.Servers[0]);
    Expect(RobloxLink.ToLaunchArgs(args) == args && args.Contains(full.Servers[0].Id), $"link: {args}");
    Console.WriteLine($"      ({full.Servers.Count} servidores; o mais cheio: {full.Servers[0].Playing}/{full.Servers[0].MaxPlayers}, {full.Servers[0].Ping} ms)");
});

Check("F9", "baixar a próxima versão do Roblox em segundo plano (só os 3 menores pacotes no teste)", () =>
{
    using var http = new System.Net.Http.HttpClient();
    Store.Load();
    var live = Deployment.GetInfo(http, Deployment.DefaultChannel, CancellationToken.None).GetAwaiter().GetResult();

    Store.State.VersionGuid = live.VersionGuid;   // already current: nothing to do
    Expect(Prefetch.RunAsync(http, CancellationToken.None, limit: 3).GetAwaiter().GetResult() == 0, "baixou algo com o Roblox já atualizado");

    Store.State.VersionGuid = "version-0000000000000000";   // an older version is installed
    int fetched = Prefetch.RunAsync(http, CancellationToken.None, limit: 3).GetAwaiter().GetResult();
    Expect(fetched == 3, $"baixou {fetched} pacotes");
    var files = Directory.GetFiles(Paths.Downloads);
    Expect(files.Length == 3 && files.All(f => !f.EndsWith(".prefetch")), "arquivos no cache: " + string.Join(", ", files.Select(Path.GetFileName)));
    foreach (string file in files)
    {
        using var stream = File.OpenRead(file);
        Expect(Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(stream)) == Path.GetFileName(file), $"{Path.GetFileName(file)} não bate com o MD5");
    }
    Expect(Prefetch.RunAsync(http, CancellationToken.None, limit: 3).GetAwaiter().GetResult() == 0, "baixou de novo o que já estava no cache");

    Store.Settings.PinnedVersion = "version-0123456789abcdef";   // a pinned version is never prefetched over
    Expect(Prefetch.RunAsync(http, CancellationToken.None, limit: 3).GetAwaiter().GetResult() == 0, "baixou com uma versão fixada");
    Store.Settings.PinnedVersion = null;
});

Check("F10", "estatísticas: total, jogos, dia a dia (cruzando a meia-noite) e sequência de dias", () =>
{
    DateTime L(int daysAgo, int hour, int minute = 0) => DateTime.Today.AddDays(-daysAgo).AddHours(hour).AddMinutes(minute).ToUniversalTime();
    var now = DateTime.Today.AddHours(20).ToUniversalTime();
    var history = new List<PlayedGame>
    {
        new() { PlaceId = 1, Name = "A", JoinedAt = L(0, 18), LeftAt = L(0, 19) },               // today, 1 h
        new() { PlaceId = 2, Name = "B", JoinedAt = L(1, 23), LeftAt = L(0, 1) },                // across midnight: 1 h yesterday + 1 h today
        new() { PlaceId = 1, Name = "A", JoinedAt = L(2, 10), LeftAt = L(2, 10, 30) },           // 2 days ago
        new() { PlaceId = 3, Name = "C", JoinedAt = L(20, 10), LeftAt = L(20, 15) },             // outside the week
    };
    var week = PlayStatsReport.Build(history, 7, now);
    Expect(week.Total == TimeSpan.FromHours(3.5), $"total {week.Total}");
    Expect(week.Sessions == 3 && week.Games == 2, $"{week.Sessions} sessões, {week.Games} jogos");
    Expect(week.TopGames[0].PlaceId == 2 && week.TopGames[0].Time == TimeSpan.FromHours(2), $"mais jogado: {week.TopGames[0]}");
    Expect(week.Days.Count == 7, $"{week.Days.Count} dias");
    Expect(week.Days[^1].Time == TimeSpan.FromHours(2) && week.Days[^2].Time == TimeSpan.FromHours(1) && week.Days[^3].Time == TimeSpan.FromMinutes(30), "tempo por dia errado: " + string.Join(", ", week.Days.Select(x => x.Time)));
    Expect(week.StreakDays == 3, $"sequência {week.StreakDays}");
    Expect(week.Longest == TimeSpan.FromHours(2), $"maior sessão {week.Longest}");
    var all = PlayStatsReport.Build(history, null, now);
    Expect(all.Total == TimeSpan.FromHours(8.5) && all.Games == 3, $"tudo: {all.Total}, {all.Games}");
    var none = PlayStatsReport.Build(new List<PlayedGame>(), 30, now);
    Expect(none.Total == TimeSpan.Zero && none.Days.Count == 30 && none.StreakDays == 0, "vazio");
});

Check("F11", "lembrete de pausa: avisa a cada intervalo e recomeça depois de 10 min longe", () =>
{
    var t0 = new DateTime(2026, 11, 11, 12, 0, 0, DateTimeKind.Utc);
    var reminder = new BreakReminder(TimeSpan.FromHours(1));
    var fired = new List<int>();
    // 0–130 min playing (with a 5-minute gap at 70, a teleport-like pause that doesn't reset).
    for (int m = 0; m <= 130; m++)
        if (reminder.Tick(playing: m is < 70 or > 75, t0.AddMinutes(m), out _))
            fired.Add(m);
    Expect(fired.SequenceEqual(new[] { 60, 120 }), "avisos em: " + string.Join(", ", fired));
    // 15 minutes away, then playing again: the count starts over.
    for (int m = 131; m <= 146; m++)
        reminder.Tick(false, t0.AddMinutes(m), out _);
    fired.Clear();
    for (int m = 147; m <= 260; m++)
        if (reminder.Tick(true, t0.AddMinutes(m), out var played) && played >= TimeSpan.FromHours(1))
            fired.Add(m);
    Expect(fired.FirstOrDefault() == 207, "depois da pausa o primeiro aviso devia ser 60 min depois: " + string.Join(", ", fired));
    var off = new BreakReminder(TimeSpan.Zero);
    Expect(!off.Tick(true, t0.AddHours(10), out _), "desligado não devia avisar");
});

// ================= Rodada 2: as funções do launcher =================

// A real running program at `exe` (a copy of ping, which stays open for a while), like a running Roblox or Blox Code.
System.Diagnostics.Process RunCopyOfPing(string exe, int seconds)
{
    Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
    File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), exe, overwrite: true);
    var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, $"-n {seconds} 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
    Thread.Sleep(300);
    return p;
}

// ---------- L1: the self-update can't replace BloxCode.exe while another Blox Code runs from it ----------
Check("L1", "atualizar o Blox Code funciona com outro Blox Code aberto (o que fica vigiando o Roblox)", () =>
{
    string installed = Path.Combine(sandbox, "L1", "BloxCode.exe");
    string update = Path.Combine(sandbox, "L1", "update", "BloxCode-9.9.9.exe");
    using var running = RunCopyOfPing(installed, 20);   // the background watcher, started from the installed copy
    try
    {
        Directory.CreateDirectory(Path.GetDirectoryName(update)!);
        File.Copy(Path.Combine(Environment.SystemDirectory, "whoami.exe"), update, overwrite: true);
        try { Paths.InstallExecutable(update, installed); }   // what Updater.ApplyUpgrade does (10 tries, 0.5 s apart)
        catch (IOException ex) { throw new Exception("a cópia instalada não pôde ser trocada: " + ex.Message); }
        Expect(new FileInfo(installed).Length == new FileInfo(update).Length, "o arquivo instalado não é o novo");
        Expect(!running.HasExited, "o Blox Code que estava aberto foi derrubado");
        Paths.DeleteOldExecutables(installed);   // still running: stays for now
        Expect(Directory.GetFiles(Path.GetDirectoryName(installed)!, "*.old").Length == 1, "a cópia antiga em uso devia ficar até fechar");
        running.Kill(); running.WaitForExit(3000);
        Paths.DeleteOldExecutables(installed);   // a later start, after it closed
        Expect(Directory.GetFiles(Path.GetDirectoryName(installed)!, "*.old").Length == 0, "a cópia antiga não foi apagada depois de fechar");
    }
    finally { try { running.Kill(); running.WaitForExit(3000); } catch { } }
});

// ---------- L2: "Free up space" half-deletes a Roblox version that is still running ----------
string RunningOldVersion(string guid, out System.Diagnostics.Process player)
{
    string dir = Path.Combine(Paths.Versions, guid);
    Directory.CreateDirectory(Path.Combine(dir, "content", "sounds"));
    File.WriteAllText(Path.Combine(dir, "content", "sounds", "ouch.ogg"), "sound");
    File.WriteAllText(Path.Combine(dir, "AppSettings.xml"), "<Settings/>");
    player = RunCopyOfPing(Path.Combine(dir, "RobloxPlayerBeta.exe"), 20);
    return dir;
}
Check("L2", "\"Free up space\" não apaga pela metade uma versão do Roblox que ainda está aberta", () =>
{
    Environment.SetEnvironmentVariable("BLOXCODE_ROBLOX_LOGS", Path.Combine(sandbox, "L2-roblox-logs"));
    Store.State.VersionGuid = "version-1111111111111111";   // the current version; the open game is on the previous one
    string old = RunningOldVersion("version-2222222222222222", out var player);
    try
    {
        DiskCleanup.Run();
        Expect(File.Exists(Path.Combine(old, "content", "sounds", "ouch.ogg")), "os arquivos do jogo aberto foram apagados (só o .exe em uso ficou)");
        player.Kill(); player.WaitForExit(3000);
        DiskCleanup.Run();   // the game closed: now it goes
        Expect(!Directory.Exists(old), "a versão antiga ficou depois que o jogo fechou");
    }
    finally { try { player.Kill(); player.WaitForExit(3000); } catch { } player.Dispose(); }
});
Check("L2b", "instalar uma versão nova do Roblox não apaga pela metade a antiga que ainda está aberta", () =>
{
    string old = RunningOldVersion("version-3333333333333333", out var player);
    try
    {
        // Settings → Delete old versions (on by default) runs right after a new version is installed.
        var cleanup = typeof(Bootstrapper).GetMethod("CleanupOldVersions", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        cleanup.Invoke(null, new object?[] { new string?[] { "version-1111111111111111", null, null } });
        Expect(File.Exists(Path.Combine(old, "content", "sounds", "ouch.ogg")), "os arquivos do jogo aberto foram apagados (só o .exe em uso ficou)");
        player.Kill(); player.WaitForExit(3000);
        cleanup.Invoke(null, new object?[] { new string?[] { "version-1111111111111111", null, null } });
        Expect(!Directory.Exists(old), "a versão antiga ficou depois que o jogo fechou");
    }
    finally { try { player.Kill(); player.WaitForExit(3000); } catch { } player.Dispose(); }
});

// ---------- L3: the background watcher saves an old copy of State.json over newer changes ----------
Check("L3", "fechar o Roblox não desfaz o que outro Blox Code salvou enquanto o jogo rodava", () =>
{
    Store.Load();
    // The launch that opened Roblox started OBS ("close with Roblox") and keeps running in the background.
    Store.State.IntegrationProcesses.Add(new StartedIntegration { Pid = 999_999, StartedAt = DateTime.UtcNow, Path = @"C:\OBS\obs64.exe" });
    Store.SaveState();
    // Meanwhile the settings window (another process) schedules a reinstall and hides the import banner.
    var disk = JsonNode.Parse(File.ReadAllText(Paths.StateFile))!;
    disk["ForceReinstall"] = true;
    disk["ImportOffered"] = true;
    File.WriteAllText(Paths.StateFile, disk.ToJsonString());
    // Roblox closes: the watcher closes OBS.
    CloseAllWithRobloxClosed();
    var after = JsonNode.Parse(File.ReadAllText(Paths.StateFile))!;
    Expect(after["ForceReinstall"]?.GetValue<bool>() == true, "\"Reinstall Roblox\" agendado foi perdido");
    Expect(after["ImportOffered"]?.GetValue<bool>() == true, "o banner de importar volta a aparecer");
    Expect(after["IntegrationProcesses"]!.AsArray().Count == 0, "a mudança deste processo (OBS fechado) não foi gravada");
    Expect(Store.State.ForceReinstall, "o que o outro processo salvou não chegou à memória deste");
    Store.State.ForceReinstall = false;
    Store.SaveState();   // and this process can still undo it on purpose
    Expect(JsonNode.Parse(File.ReadAllText(Paths.StateFile))!["ForceReinstall"]!.GetValue<bool>() == false, "não deu para desfazer de propósito");
});

// ---------- L4: two launches downloading the same Blox Code update at once ----------
Check("L4", "dois links abertos juntos baixam a mesma atualização sem um deles falhar", () =>
{
    byte[] payload = new byte[3 << 20];
    new Random(1).NextBytes(payload);
    string sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(payload));
    var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
    listener.Start();
    int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
    var serving = Task.Run(async () =>
    {
        for (int i = 0; i < 4; i++)
        {
            var client = await listener.AcceptTcpClientAsync();
            _ = Task.Run(async () =>
            {
                using (client)
                {
                    var s = client.GetStream();
                    var buf = new byte[4096];
                    await s.ReadAsync(buf);   // the request
                    await s.WriteAsync(System.Text.Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {payload.Length}\r\nConnection: close\r\n\r\n"));
                    for (int off = 0; off < payload.Length; off += 256 << 10)   // slow, like a real download
                    {
                        await s.WriteAsync(payload.AsMemory(off, Math.Min(256 << 10, payload.Length - off)));
                        await Task.Delay(100);
                    }
                }
            });
        }
    });
    try
    {
        var info = new UpdateInfo(new Version(9, 9, 9), "v9.9.9", $"http://127.0.0.1:{port}/BloxCode.exe", payload.Length, sha);
        using var http = new System.Net.Http.HttpClient();
        var none = new Progress<(long, long)>();
        var first = Updater.DownloadAsync(http, info, none, CancellationToken.None);
        Thread.Sleep(200);
        var second = Updater.DownloadAsync(http, info, none, CancellationToken.None);
        string? error = null;
        try { Task.WaitAll(first, second); }
        catch (AggregateException ex) { error = ex.InnerExceptions[0].Message; }
        Expect(error is null, "um deles falhou: " + error);
    }
    finally { listener.Stop(); }
});

// ---------- L5: a game called like a Windows device name ----------
Check("L5", "atalho de um jogo chamado \"CON\" (nome reservado do Windows)", () =>
{
    string folder = Path.Combine(sandbox, "L5");
    Directory.CreateDirectory(folder);
    using var http = new System.Net.Http.HttpClient();
    string lnk = GameShortcuts.CreateAsync(http, 42, "CON", null, folder).GetAwaiter().GetResult();
    Expect(File.Exists(lnk) && Path.GetDirectoryName(Path.GetFullPath(lnk)) == Path.GetFullPath(folder), "atalho não criado: " + lnk);
});

// ---------- L6: a second launch gave up waiting after 3 minutes and ran alongside the first ----------
Check("L6", "um segundo launch espera o primeiro terminar, sem limite de tempo, e o Cancel funciona", () =>
{
    string name = "BloxCode-Launch-bughunt-" + Guid.NewGuid().ToString("N")[..8];
    using var first = new LaunchGate(name, CancellationToken.None);
    Expect(first.Entered.Wait(2000) && first.Entered.Result, "o primeiro não entrou");
    using var second = new LaunchGate(name, CancellationToken.None);
    Expect(!second.Entered.Wait(1500), "o segundo entrou com o primeiro ainda instalando");
    first.Dispose();
    Expect(second.Entered.Wait(2000) && second.Entered.Result, "o segundo não entrou depois que o primeiro terminou");

    using var cancel = new CancellationTokenSource();
    using var third = new LaunchGate(name, cancel.Token);   // second still holds it
    cancel.Cancel();
    Expect(third.Entered.Wait(2000) && !third.Entered.Result, "Cancel não parou a espera");
    second.Dispose();

    // A launch that crashed (its thread ended without letting go) doesn't block the next one forever.
    var crashed = new Thread(() => new Mutex(false, name).WaitOne());
    crashed.Start(); crashed.Join();
    using var after = new LaunchGate(name, CancellationToken.None);
    Expect(after.Entered.Wait(2000) && after.Entered.Result, "um launch que caiu travou os próximos");
});

// ---------- L7: a pinned version Roblox took down read as a network error ----------
Check("L7", "versão fixada que o Roblox tirou do ar dá uma mensagem que fala da versão fixada", () =>
{
    var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
    listener.Start();
    int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
    _ = Task.Run(async () =>
    {
        using var client = await listener.AcceptTcpClientAsync();
        var s = client.GetStream();
        await s.ReadAsync(new byte[4096]);
        await s.WriteAsync(System.Text.Encoding.ASCII.GetBytes("HTTP/1.1 403 Forbidden\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"));
    });
    var baseUrl = typeof(Deployment).GetProperty("BaseUrl")!;
    string before = (string)baseUrl.GetValue(null)!;
    baseUrl.SetValue(null, $"http://127.0.0.1:{port}");   // a fake mirror on this PC
    const string pinned = "version-0000000000000001";
    Store.Settings.PinnedVersion = pinned;
    try
    {
        using var http = new System.Net.Http.HttpClient();
        var boot = new Bootstrapper(http, LaunchSettings.ForPlayer(), new Progress<BootstrapProgress>());
        var install = (Task)typeof(Bootstrapper).GetMethod("InstallVersion", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(boot, new object[] { pinned, Path.Combine(Paths.Versions, pinned), CancellationToken.None })!;
        Exception? error = null;
        try { install.GetAwaiter().GetResult(); } catch (Exception ex) { error = ex; }
        Expect(error is PinnedVersionGoneException && error.Message.Contains("pinned"), "a mensagem foi: " + error?.Message);
    }
    finally { baseUrl.SetValue(null, before); Store.Settings.PinnedVersion = null; listener.Stop(); }
});

// ---------- L8: installing Studio threw away the next Roblox version fetched in the background ----------
Check("L8", "limpar o cache de downloads mantém o que acabou de ser baixado em segundo plano", () =>
{
    Directory.CreateDirectory(Paths.Downloads);
    string fresh = Path.Combine(Paths.Downloads, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa");
    string stale = Path.Combine(Paths.Downloads, "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb");
    File.WriteAllText(fresh, "next version, prefetched while playing");
    File.WriteAllText(stale, "an old version nobody uses");
    File.SetLastWriteTimeUtc(stale, DateTime.UtcNow.AddDays(-10));
    typeof(Bootstrapper).GetMethod("CleanupDownloadCache", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
        .Invoke(null, new object[] { new[] { "cccccccccccccccccccccccccccccccc" } });
    Expect(File.Exists(fresh), "o pacote baixado em segundo plano foi apagado");
    Expect(!File.Exists(stale), "o pacote velho ficou");
});

// ================= Optimize (1.14) =================
// Everything runs on a pretend PC (FakePc), a registry file in the sandbox, or a program started here.

var weakPc = new PcProfile(new GpuInfo("Intel(R) HD Graphics 5500", GpuVendor.Intel, 1L << 30), false, 4, 8L << 30);
var strongPc = new PcProfile(new GpuInfo("NVIDIA GeForce RTX 4070", GpuVendor.Nvidia, 12L << 30), false, 16, 32L << 30);

FakePc FreshPc(Action<OptimizerSettings>? options = null)
{
    foreach (string file in new[] { Paths.SettingsFile, Paths.StateFile })
        File.Delete(file);
    Store.Load();
    options?.Invoke(Store.Settings.Optimizer);
    Store.SaveSettings();
    var pc = new FakePc();
    Optimizer.Pc = pc;
    return pc;
}
State OnDisk() => JsonSerializer.Deserialize<State>(File.ReadAllText(Paths.StateFile))!;

Check("O1", "numa execução em pasta de teste, o otimizador só lê o PC, nunca muda", () =>
{
    Expect(Optimizer.Pc is ReadOnlyOptimizerSystem, "o sistema real estava ligado: " + Optimizer.Pc.GetType().Name);
    using var self = System.Diagnostics.Process.GetCurrentProcess();
    var me = Optimizer.Pc.Processes(self.ProcessName).Single(p => p.Pid == self.Id);
    Expect(!Optimizer.Pc.WriteTuning(me, new ProcessTuning(ProcessTuning.AboveNormal, 5, 0, 0), out _) && !Optimizer.Pc.End(me, out _)
           && !Optimizer.Pc.SetPowerPlan(FakePc.Balanced) && !Optimizer.Pc.WriteGpuPreference("x", "y"), "uma mudança passou");
});

Check("O2", "por padrão só o próprio Blox Code recua; arquivo antigo ou com null carrega", () =>
{
    foreach (string json in new[] { "{}", "{\"Optimizer\": null}", "{\"Optimizer\": {\"BackgroundApps\": null}}", "{\"Optimizer\": {\"BackgroundApps\": [null, {\"Path\": null}, {\"Path\": \"\"}]}}" })
    {
        File.WriteAllText(Paths.SettingsFile, json);
        Store.Load();
        var o = Store.Settings.Optimizer;
        Expect(o.QuietWhilePlaying && !o.PrioritizeRoblox && !o.CloseHiddenRoblox && !o.PreferFastGpu && !o.BestPowerPlan && !o.CalmBackgroundApps && o.BackgroundApps.Count == 0, "padrão errado para " + json);
        Expect(!o.NeedsWatcher, "um programa em segundo plano à toa");
    }
    File.WriteAllText(Paths.StateFile, "{\"TunedProcesses\": [null, {\"Name\": null}], \"GpuPreferences\": {\"a\": null}, \"OptimizedFlags\": null, \"PowerPlan\": null}");
    Store.Load();
    Optimizer.Pc = new FakePc();
    Optimizer.Recover(watched: false);
    Optimizer.RestorePlayChanges();
    Expect(Store.State.TunedProcesses.Count == 0 && Store.State.GpuPreferences.Count == 0 && Store.State.OptimizedFlags.Count == 0, "nulls passaram");
});

Check("O3", "PC fraco recebe gráficos leves, PC forte não é tocado, e só flags da allowlist", () =>
{
    FreshPc();
    var weak = OptimizePlan.For(weakPc);
    Expect(weak.Any(i => i.Id == "graphics" && i.Title.StartsWith("Lowest") && i.Selected), "sem preset leve: " + string.Join(", ", weak.Select(i => i.Id)));
    Expect(weak.Where(i => i.OutsideRoblox).All(i => !i.Selected), "algo do Windows veio marcado");
    Expect(weak.Single(i => i.Id == "hidden").Selected == false, "fechar o Roblox da bandeja veio marcado");
    Expect(OptimizePlan.Apply(weak), "não aplicou");
    Expect(Store.Settings.FastFlags.Count > 0 && Store.Settings.FastFlags.Keys.All(FastFlagPresets.IsAllowlisted), "flag fora da allowlist: " + string.Join(", ", Store.Settings.FastFlags.Keys.Where(k => !FastFlagPresets.IsAllowlisted(k))));
    Expect(Store.Settings.FastFlags[FastFlagPresets.QualityLevel] == "4", "qualidade errada");
    Expect(OptimizePlan.For(weakPc).Count == 0, "ainda sugere o que já está feito");

    FreshPc();
    OptimizePlan.Apply(OptimizePlan.For(strongPc));
    Expect(Store.Settings.FastFlags.Count == 0, "mexeu nos gráficos de um PC forte");
    // Someone on a mid PC who already chose the lightest preset isn't moved up.
    FastFlagPresets.ApplyGraphicsPreset(GraphicsPreset.Lowest);
    var middle = new PcProfile(new GpuInfo("Intel(R) Iris(R) Xe Graphics", GpuVendor.Intel, null), false, 8, 16L << 30);
    Expect(OptimizePlan.For(middle).All(i => i.Id != "graphics"), "quis trocar Lowest por Low");
    Expect(OptimizePlan.For(new PcProfile(null, false, 4, 8L << 30)).All(i => i.Id != "graphics"), "palpite sem saber a placa");
});

Check("O4", "desfazer devolve as flags exatamente, inclusive as que não existiam", () =>
{
    FreshPc();
    Store.Settings.FastFlags = new() { [FastFlagPresets.QualityLevel] = "11", ["FFlagMinha"] = "True" };   // no texture, MSAA… flags
    var original = new Dictionary<string, string>(Store.Settings.FastFlags);
    OptimizePlan.Apply(OptimizePlan.For(weakPc).Where(i => i.Id == "graphics"));
    OptimizePlan.Apply(OptimizePlan.For(weakPc));   // a second round must not become the new "before"
    Store.Load();                                   // and it survives closing the app
    int kept = Optimizer.UndoEverything();
    Expect(kept == 0 && Store.Settings.FastFlags.OrderBy(f => f.Key).SequenceEqual(original.OrderBy(f => f.Key)), "voltou: " + string.Join(", ", Store.Settings.FastFlags));
    Expect(!Optimizer.HasSomethingToUndo, "sobrou algo para desfazer");

    OptimizePlan.Apply(OptimizePlan.For(weakPc));
    FastFlagPresets.Set(FastFlagPresets.QualityLevel, "21");   // the user's own choice, afterwards
    Expect(Optimizer.UndoEverything() == 1 && FastFlagPresets.Get(FastFlagPresets.QualityLevel) == "21" && FastFlagPresets.Get(FastFlagPresets.Msaa) is null, "uma escolha feita depois foi perdida");
});

Check("O5", "o plano de energia troca só durante o jogo e volta ao que era", () =>
{
    var pc = FreshPc(o => o.BestPowerPlan = true);
    var options = Store.Settings.Optimizer;
    var t = DateTime.UtcNow;
    var session = new PlaySession(t);
    pc.BeforeChange = () => Expect(pc.Active != FakePc.Balanced || OnDisk().PowerPlan is { } u && u.Previous == FakePc.Balanced, "trocou o plano sem gravar antes o anterior");
    var player = pc.Start("RobloxPlayerBeta", t);
    session.Tick(t, options);
    Expect(pc.Active == FakePc.Fast, "não trocou ao abrir");
    player.Window = true;
    session.Tick(t.AddSeconds(20), options);
    player.Window = false;   // the game is closed, but Roblox stays in the tray
    session.Tick(t.AddSeconds(24), options);
    Expect(pc.Active == FakePc.Fast, "voltou por um piscar de janela");
    session.Tick(t.AddSeconds(40), options);
    Expect(pc.Active == FakePc.Balanced && Store.State.PowerPlan is null, "não voltou com o Roblox só na bandeja");

    // Unplugged mid-game: back at once. Plugged in: on again.
    player.Window = true;
    session.Tick(t.AddSeconds(50), options);
    pc.OnBattery = true;
    session.Tick(t.AddSeconds(52), options);
    Expect(pc.Active == FakePc.Balanced, "alto desempenho na bateria");
    pc.OnBattery = false;
    session.Tick(t.AddSeconds(54), options);
    Expect(pc.Active == FakePc.Fast, "não voltou com o carregador");
    // A plan the user picks mid-game wins, also at the end.
    pc.Active = FakePc.Saver;
    session.Tick(t.AddSeconds(56), options);
    session.Stop();
    Expect(pc.Active == FakePc.Saver && Store.State.PowerPlan is null, "atropelou o plano escolhido pelo usuário");

    // Nothing to do: already fast, or no such plan on this PC.
    pc = FreshPc(); pc.Active = FakePc.Fast;
    Optimizer.ApplyPowerPlan();
    Expect(pc.PlanChanges.Count == 0 && Store.State.PowerPlan is null, "trocou sem precisar");
    pc = FreshPc(); pc.Plans.RemoveAll(p => p.IsHighPerformance);
    Optimizer.ApplyPowerPlan();
    Expect(pc.PlanChanges.Count == 0 && Store.State.PowerPlan is null, "inventou um plano");
});

Check("O6", "se o Blox Code cair no meio do jogo, a próxima abertura desfaz tudo", () =>
{
    var pc = FreshPc(o => { o.BestPowerPlan = o.PrioritizeRoblox = o.CalmBackgroundApps = true; o.BackgroundApps.Add(new() { Name = "Chat", Path = @"C:\Apps\Chat\Chat.exe" }); });
    var t = DateTime.UtcNow;
    var player = pc.Start("RobloxPlayerBeta", t, window: true);
    var chat = pc.Start("Chat", t.AddHours(-1), window: true);
    var chatBefore = chat.Tuning;
    new PlaySession(t).Tick(t, Store.Settings.Optimizer);
    Expect(pc.Active == FakePc.Fast && player.Tuning.Priority == ProcessTuning.AboveNormal && chat.Tuning.Priority == ProcessTuning.BelowNormal, "nada foi aplicado");

    Store.Load();   // crashed: a new process, with only what is on disk
    Optimizer.Recover(watched: true);
    Expect(pc.Active == FakePc.Fast, "desfez com outro Blox Code ainda cuidando do jogo");
    Optimizer.Recover(watched: false);
    Expect(pc.Active == FakePc.Fast, "desfez com o jogo ainda aberto");
    pc.Running.Remove(player);
    Optimizer.Recover(watched: false);
    Expect(pc.Active == FakePc.Balanced && chat.Tuning == chatBefore, $"sobrou: plano {pc.Active}, {chat.Tuning}");
    Expect(OnDisk() is { PowerPlan: null, TunedProcesses.Count: 0 }, "State.json ainda acha que há o que desfazer");

    // Another crash, and another launch before any recovery: the plan from before the first one is what counts.
    pc.Start("RobloxPlayerBeta", t.AddMinutes(1), window: true);
    new PlaySession(t).Tick(t.AddMinutes(1), Store.Settings.Optimizer);
    Store.Load();
    var next = new PlaySession(t);
    next.Tick(t.AddMinutes(2), Store.Settings.Optimizer);
    next.Stop();
    Expect(pc.Active == FakePc.Balanced && chat.Tuning == chatBefore, "o segundo launch guardou os valores já mudados como originais");
});

Check("O7", "Roblox que recusa é deixado em paz: uma tentativa, sem erro, sem rastro", () =>
{
    var pc = FreshPc(o => o.PrioritizeRoblox = true);
    var t = DateTime.UtcNow;
    var player = pc.Start("RobloxPlayerBeta", t, window: true);
    player.Refuses = true;
    var session = new PlaySession(t);
    for (int i = 0; i < 20; i++)
        session.Tick(t.AddSeconds(4 * i), Store.Settings.Optimizer);
    Expect(player.Attempts == 1, $"insistiu {player.Attempts} vezes");
    Expect(Store.State.TunedProcesses.Count == 0 && player.Tuning.Priority == ProcessTuning.Normal, "ficou rastro");
    session.Stop();
});

Check("O8", "prioridade: um degrau acima, nunca High/Realtime, e quem já está acima fica", () =>
{
    ProcessTuning T(uint p) => new(p, 5, 0, 0);
    Expect(Optimizer.ForRoblox(T(ProcessTuning.Normal)).Priority == ProcessTuning.AboveNormal, "Normal");
    foreach (uint high in new[] { ProcessTuning.AboveNormal, ProcessTuning.High, ProcessTuning.Realtime })
        Expect(Optimizer.ForRoblox(T(high)).Priority == high, "mudou quem já estava acima");
    Expect(Optimizer.ForRoblox(T(ProcessTuning.Normal)) is { ThrottleControl: 1, ThrottleState: 0, MemoryPriority: 5 }, "Roblox marcado para economizar energia");
    Expect(Optimizer.ForBackground(T(ProcessTuning.Idle)).Priority == ProcessTuning.Idle, "subiu um programa que já estava embaixo");
    Expect(Optimizer.ForBackground(T(ProcessTuning.Normal) with { MemoryPriority = null }).MemoryPriority is null, "inventou uma prioridade de memória");
});

Check("O9", "num processo de verdade (aberto aqui), mudar e desfazer volta aos valores exatos", () =>
{
    FreshPc();
    var real = new WindowsOptimizerSystem();
    Optimizer.Pc = real;
    using var ping = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ping.exe", "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
    try
    {
        var entry = real.Processes("ping").Single(p => p.Pid == ping.Id);
        var before = real.ReadTuning(entry, out string? problem) ?? throw new Exception(problem);
        foreach (bool roblox in new[] { true, false })
        {
            Expect(Optimizer.Tune(entry, roblox), "não mudou");
            var during = real.ReadTuning(entry, out _)!;
            Expect(during == (roblox ? Optimizer.ForRoblox(before) : Optimizer.ForBackground(before)), $"o Windows ficou com {during}");
            Optimizer.RestoreTuned();
            Expect(real.ReadTuning(entry, out _) == before, $"era {before}, voltou {real.ReadTuning(entry, out _)}");
        }
        // The same PID with another start time is another program.
        Expect(!real.WriteTuning(entry with { StartedAt = entry.StartedAt!.Value.AddMinutes(-5) }, before, out _), "aceitou um PID reutilizado");
        Expect(real.PathOf(entry)!.EndsWith("ping.exe", StringComparison.OrdinalIgnoreCase), "caminho errado");
        Expect(!real.WindowOwners()!.Contains(ping.Id), "ping não tem janela");
        Expect(real.End(entry, out _) && ping.WaitForExit(3000), "não encerrou");
        Expect(real.ReadTuning(entry, out _) is null, "leu um processo que já fechou");
    }
    finally { try { ping.Kill(); } catch { } }
});

Check("O10", "a limpeza da bandeja nunca escolhe um Roblox com janela, recente ou desconhecido", () =>
{
    var t = DateTime.UtcNow;
    var old = t.AddMinutes(-30);
    foreach (string scene in new[] { "janela", "duas, uma com janela", "acabou de abrir", "sem data", "Windows não respondeu", "opção desligada" })
    {
        var pc = FreshPc(o => o.CloseHiddenRoblox = scene != "opção desligada");
        var one = pc.Start("RobloxPlayerBeta", old, window: scene is "janela" or "duas, uma com janela");
        var two = scene switch
        {
            "duas, uma com janela" => pc.Start("RobloxPlayerBeta", old),
            "acabou de abrir" => pc.Start("RobloxPlayerBeta", t.AddMinutes(4).AddSeconds(-20)),
            _ => null,
        };
        if (scene == "sem data") one.Entry = one.Entry with { StartedAt = null };
        pc.WindowsUnknown = scene == "Windows não respondeu";
        var session = new PlaySession(old);
        for (int s = scene == "acabou de abrir" ? 230 : 0; s < 300; s += 4)
            session.Tick(t.AddSeconds(s), Store.Settings.Optimizer);
        foreach (var p in new[] { one, two })
            Expect(p is null || p.AskedToClose == 0 && p.Ended == 0, $"cena '{scene}': mexeu num Roblox que não devia");
    }
});

Check("O10b", "o Roblox esquecido na bandeja é pedido para fechar, e só depois encerrado", () =>
{
    var t = DateTime.UtcNow;
    var old = t.AddMinutes(-30);
    var pc = FreshPc(o => o.CloseHiddenRoblox = true);
    var polite = pc.Start("RobloxPlayerBeta", old);
    var session = new PlaySession(old);
    session.Tick(t, Store.Settings.Optimizer);
    session.Tick(t.AddSeconds(28), Store.Settings.Optimizer);
    Expect(polite.AskedToClose == 0, "não esperou meio minuto");
    session.Tick(t.AddSeconds(32), Store.Settings.Optimizer);
    Expect(polite is { AskedToClose: 1, Ended: 0 } && pc.Running.Count == 0, "não pediu para fechar");

    var stubborn = pc.Start("RobloxPlayerBeta", old);
    stubborn.IgnoresClose = true;
    session.Tick(t.AddSeconds(40), Store.Settings.Optimizer);
    session.Tick(t.AddSeconds(72), Store.Settings.Optimizer);
    Expect(stubborn is { AskedToClose: 1, Ended: 0 }, "encerrou sem pedir");
    stubborn.Window = true;   // reopened just now: hands off
    session.Tick(t.AddSeconds(90), Store.Settings.Optimizer);
    Expect(stubborn.Ended == 0, "encerrou um Roblox que voltou a ter janela");
    stubborn.Window = false;
    foreach (int s in new[] { 100, 132, 144 })
        session.Tick(t.AddSeconds(s), Store.Settings.Optimizer);
    Expect(stubborn is { AskedToClose: 2, Ended: 1 }, $"pedidos {stubborn.AskedToClose}, encerrado {stubborn.Ended}");

    var guarded = pc.Start("RobloxPlayerBeta", old);
    guarded.IgnoresClose = guarded.Refuses = true;
    for (int s = 200; s < 400; s += 4)
        session.Tick(t.AddSeconds(s), Store.Settings.Optimizer);
    Expect(guarded.Ended == 1, $"insistiu {guarded.Ended} vezes com quem recusou");
});

Check("O11", "programas em segundo plano: só os escolhidos, nunca sistema, segurança ou Roblox", () =>
{
    string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    foreach (string? no in new[] { null, "", Path.Combine(windows, "explorer.exe"), Path.Combine(windows, "System32", "notepad.exe"), @"C:\Program Files\Windows Defender\MsMpEng.exe",
                 @"C:\Program Files\Avast Software\Avast\AvastUI.exe", @"C:\Program Files\Malwarebytes\Anti-Malware\mbam.exe", @"D:\x\RobloxCrashHandler.exe", @"D:\x\RobloxPlayerBeta.exe", @"D:\x\BloxCode.exe" })
        Expect(!BackgroundPrograms.IsAllowed(no), $"aceitou '{no}'");
    Expect(BackgroundPrograms.IsAllowed(@"C:\Program Files\Google\Chrome\Application\chrome.exe"), "recusou o Chrome");

    var pc = FreshPc(o =>
    {
        o.CalmBackgroundApps = true;
        o.BackgroundApps.AddRange(new BackgroundApp[] { new() { Name = "Browser", Path = @"C:\Apps\Browser\Browser.exe" }, new() { Name = "Notes", Path = @"C:\Apps\Notes\Notes.exe", Close = true }, new() { Name = "Fake", Path = @"C:\Apps\svc\svc.exe" } });
    });
    var t = DateTime.UtcNow;
    var player = pc.Start("RobloxPlayerBeta", t, window: true);
    var browser = pc.Start("Browser", t.AddHours(-1), window: true);
    browser.Tuning = new ProcessTuning(ProcessTuning.AboveNormal, 5, 1, 0);
    var notes = pc.Start("Notes", t.AddHours(-1), window: true);
    notes.IgnoresClose = true;   // "Save changes?"
    var system = pc.Start("svc", t.AddHours(-1), path: Path.Combine(windows, "System32", "svc.exe"));   // same name, but Windows'
    var other = pc.Start("Other", t.AddHours(-1), window: true);
    var session = new PlaySession(t);
    session.Tick(t, Store.Settings.Optimizer);
    // A tab opened during the game is born below normal, like the browser that opened it.
    var tab = pc.Start("Browser", DateTime.UtcNow.AddSeconds(1));
    tab.Tuning = tab.Tuning with { Priority = ProcessTuning.BelowNormal };
    for (int s = 4; s < 120; s += 4)
        session.Tick(t.AddSeconds(s), Store.Settings.Optimizer);
    Expect(browser.Tuning is { Priority: ProcessTuning.BelowNormal, ThrottleState: 1 } && browser.Tuning.MemoryPriority == (PcProfile.Current.IsWeak ? 1u : 3u) && tab.Tuning.ThrottleState == 1, "o navegador não recuou");
    Expect(notes is { AskedToClose: 1, Ended: 0 }, $"Notes: pedido {notes.AskedToClose}x, forçado {notes.Ended}x");
    Expect(system.Attempts == 0 && other.Attempts == 0 && player.Attempts == 0, "mexeu em quem não foi escolhido");
    session.Stop();
    Expect(browser.Tuning == new ProcessTuning(ProcessTuning.AboveNormal, 5, 1, 0), "o navegador não voltou exatamente: " + browser.Tuning);
    Expect(tab.Tuning == new ProcessTuning(ProcessTuning.Normal, 5, 0, 0), "a aba ficou presa na prioridade baixa: " + tab.Tuning);
});

Check("O12", "desligar uma opção no meio do jogo vale na hora", () =>
{
    var pc = FreshPc(o => { o.PrioritizeRoblox = o.BestPowerPlan = o.CalmBackgroundApps = true; o.BackgroundApps.Add(new() { Path = @"C:\Apps\Chat\Chat.exe" }); });
    var t = DateTime.UtcNow;
    var player = pc.Start("RobloxPlayerBeta", t, window: true);
    var chat = pc.Start("Chat", t.AddHours(-1));
    var session = new PlaySession(t);
    Store.FollowSettings();
    session.Tick(t, Store.Settings.Optimizer);
    Expect(pc.Active == FakePc.Fast && player.Tuning.Priority == ProcessTuning.AboveNormal && chat.Tuning.Priority == ProcessTuning.BelowNormal, "não aplicou");
    // What the settings window (another process) writes.
    var json = JsonNode.Parse(File.ReadAllText(Paths.SettingsFile))!;
    foreach (string option in new[] { "PrioritizeRoblox", "BestPowerPlan", "CalmBackgroundApps" })
        json["Optimizer"]![option] = false;
    File.WriteAllText(Paths.SettingsFile, json.ToJsonString());
    Store.FollowSettings();
    session.Tick(t.AddSeconds(4), Store.Settings.Optimizer);
    Expect(pc.Active == FakePc.Balanced && player.Tuning.Priority == ProcessTuning.Normal && chat.Tuning.Priority == ProcessTuning.Normal, "continuou ligado");
    Expect(Store.State.TunedProcesses.Count == 0 && Store.State.PowerPlan is null, "ficou rastro");
});

Check("O13", "placa de vídeo por app: grava, preserva o resto do valor e desfaz, apagando o que não existia", () =>
{
    FreshPc();
    string hive = Path.Combine(sandbox, "fake-hkcu.dat");
    using var root = PrivateRegistry.Open(hive);
    Optimizer.Pc = new WindowsOptimizerSystem(root);
    const string key = @"Software\Microsoft\DirectX\UserGpuPreferences";
    string folder = Path.Combine(sandbox, "gpu");
    Directory.CreateDirectory(folder);
    string v1 = Path.Combine(folder, "v1.exe"), v2 = Path.Combine(folder, "v2.exe");
    File.WriteAllText(v1, ""); File.WriteAllText(v2, "");

    Optimizer.PreferFastGpu(new[] { v1, v1.ToUpperInvariant() });
    using (var k = root.OpenSubKey(key)!) Expect(k.ValueCount == 1 && (string)k.GetValue(v1)! == "GpuPreference=2;", "valor errado");
    File.Delete(v1);   // Roblox updated: the old version's folder is gone
    Optimizer.PreferFastGpu(new[] { v2 });
    using (var k = root.OpenSubKey(key)!) Expect(k.ValueCount == 1 && k.GetValue(v2) is not null, "a entrada da versão antiga ficou");
    Optimizer.RestoreGpuPreferences();
    Expect(root.OpenSubKey(key) is null, "a chave não existia antes e ficou");

    using (var k = root.CreateSubKey(key)) { k.SetValue(v2, "AutoHDREnable=1;GpuPreference=1;"); k.SetValue("outro.exe", "GpuPreference=1;"); }
    Optimizer.PreferFastGpu(new[] { v2 });
    using (var k = root.OpenSubKey(key)!) Expect((string)k.GetValue(v2)! == "AutoHDREnable=1;GpuPreference=2;", "perdeu o Auto HDR: " + k.GetValue(v2));
    Store.Load();
    Optimizer.UndoEverything();
    using (var k = root.OpenSubKey(key)!) Expect((string)k.GetValue(v2)! == "AutoHDREnable=1;GpuPreference=1;" && (string)k.GetValue("outro.exe")! == "GpuPreference=1;" && k.ValueCount == 2, "não voltou exatamente");

    // Changed in Windows' own settings afterwards: that choice stays.
    Optimizer.PreferFastGpu(new[] { v2 });
    using (var k = root.OpenSubKey(key, true)!) k.SetValue(v2, "GpuPreference=0;");
    Optimizer.RestoreGpuPreferences();
    using (var k = root.OpenSubKey(key)!) Expect((string)k.GetValue(v2)! == "GpuPreference=0;", "atropelou a escolha feita no Windows");
});

Check("O14", "o Blox Code recua, e não passa a prioridade baixa para o Roblox", () =>
{
    FreshPc();
    var real = new WindowsOptimizerSystem();
    using var self = System.Diagnostics.Process.GetCurrentProcess();
    var me = real.Processes(self.ProcessName).Single(p => p.Pid == self.Id);
    var before = real.ReadTuning(me, out _)!;
    try
    {
        WindowsOptimizerSystem.StepBack();
        Expect(real.ReadTuning(me, out _) is { Priority: ProcessTuning.BelowNormal, ThrottleState: 1 }, "não recuou");
        Optimizer.BeforeLaunch("x.exe");
        Expect(real.ReadTuning(me, out _)!.Priority == ProcessTuning.Normal, "o Roblox herdaria a prioridade baixa");
    }
    finally { real.WriteTuning(me, before, out _); }
});

Check("O15", "diagnóstico: aponta o que segura um PC fraco e fica quieto num PC bom", () =>
{
    var good = new PcFacts { RamTotal = 32L << 30, RamAvailable = 20L << 30, OnBattery = false, BatterySaver = false, PowerSaverPlan = false, Memory = new(2, 0, true), Gpu = strongPc.Gpu,
        GpuDriverDate = DateTime.Now.AddDays(-60), DiskFree = 200L << 30, HardDisk = false, RobloxWindows = 1, BackgroundRecording = false, GameModeOff = false, RefreshHz = 144, MaxRefreshHz = 144, CpuBusy = 0.05, CpuLimit = 1 };
    Expect(PcCheck.Evaluate(good).Count == 0, "reclamou de um PC bom: " + string.Join(", ", PcCheck.Evaluate(good).Select(f => f.Id)));
    Expect(PcCheck.Evaluate(new PcFacts()).Count == 0, "inventou problemas sem medir nada");
    var bad = new PcFacts { RamTotal = 8L << 30, RamAvailable = 1L << 30, OnBattery = true, BatterySaver = true, PowerSaverPlan = true, Memory = new(1, 1, true), Gpu = weakPc.Gpu,
        GpuDriverDate = new DateTime(2019, 11, 15), DiskFree = 3L << 30, HardDisk = true, RobloxWindows = 3, HiddenRoblox = 1, HiddenRobloxBytes = 400L << 20, BackgroundRecording = true, GameModeOff = true, RefreshHz = 60, MaxRefreshHz = 144, CpuBusy = 0.7, CpuLimit = 0.5, RobloxStartsWithWindows = true };
    var found = PcCheck.Evaluate(bad);
    Expect(found.Count == 16 && found.Select(f => f.Id).Distinct().Count() == 16, $"{found.Count}: " + string.Join(", ", found.Select(f => f.Id)));
    Expect(found.Select(f => f.Level).SequenceEqual(found.Select(f => f.Level).Order()), "o mais importante não vem primeiro");
    Expect(PcCheck.Evaluate(good with { Memory = new(1, 0, true) }).Count == 0, "um pente só não pesa para quem tem placa dedicada");
});

Check("O16", "tabela de memória da placa-mãe: pentes, slots vazios e lixo", () =>
{
    static byte[] Stick(int size, byte form)
    {
        var s = new byte[0x15];
        s[0] = 17; s[1] = 0x15; s[0x0C] = (byte)size; s[0x0D] = (byte)(size >> 8); s[0x0E] = form;
        return s.Concat("A1\0B2\0\0"u8.ToArray()).ToArray();
    }
    byte[] Table(params byte[][] parts) => new byte[8].Concat(parts.SelectMany(p => p)).Concat(new byte[] { 127, 4, 0, 0, 0, 0 }).ToArray();
    Expect(MemorySticks.Parse(Table(Stick(8192, 13), Stick(0, 13))) == new MemorySticks(1, 1, true), "um pente e um slot vazio");
    Expect(MemorySticks.Parse(Table(Stick(8192, 9), Stick(8192, 9))) == new MemorySticks(2, 0, true), "dois pentes");
    Expect(MemorySticks.Parse(Table(Stick(8192, 11))) == new MemorySticks(1, 0, false), "memória soldada");
    var random = new Random(1);
    for (int i = 0; i < 2000; i++)
    {
        var junk = new byte[random.Next(0, 200)];
        random.NextBytes(junk);
        MemorySticks.Parse(junk);
    }
    Expect(MemorySticks.Parse(Array.Empty<byte>()) is null, "vazio");
});

Check("O17", "o diagnóstico lê este PC de verdade sem mudar nada", () =>
{
    Optimizer.Pc = new ReadOnlyOptimizerSystem(new WindowsOptimizerSystem());
    var facts = PcInspector.InspectAsync().GetAwaiter().GetResult();
    Expect(facts.RamTotal > 0 && facts.RamAvailable > 0 && facts.DiskFree > 0, "memória ou disco não lidos");
    Expect(Optimizer.Pc.PowerPlans().Any(p => p.Id == Optimizer.Pc.ActivePowerPlan()), "plano ativo fora da lista");
    Console.WriteLine($"      {PcInspector.ProcessorName} | {facts with { HeavyPrograms = Array.Empty<(string, long)>() }}");
    Console.WriteLine($"      planos: {string.Join(", ", Optimizer.Pc.PowerPlans())}");
    Console.WriteLine($"      aponta: {string.Join(", ", PcCheck.Evaluate(facts).Select(f => f.Id))}; plano sugerido: {string.Join(", ", OptimizePlan.For(PcProfile.Current).Select(i => i.Id))}");
});

Check("O19", "metas agressivas: o que marcam, só flags da allowlist, e nada do Windows vem marcado", () =>
{
    foreach (var goal in new[] { OptimizeGoal.MaxFps, OptimizeGoal.Potato, OptimizeGoal.Battery })
    {
        FreshPc();
        int cap = -1;
        PlanExtras Extras(int? now) => new(now, 144, c => cap = c, new[] { new BackgroundApp { Name = "Navegador", Path = @"C:\Apps\Nav\nav.exe" } });
        var plan = OptimizePlan.For(strongPc, goal, Extras(cap));
        Expect(plan.Select(i => i.Id).Distinct().Count() == plan.Count, "itens repetidos");
        Expect(plan.Where(i => i.OutsideRoblox).All(i => !i.Selected), $"{goal}: algo do Windows veio marcado");
        Expect(plan.Any(i => i.Id.StartsWith("quiet:")) == (goal == OptimizeGoal.Potato), $"{goal}: programas pesados");
        Expect(OptimizePlan.For(strongPc, goal, Extras(null)).All(i => i.Id != "cap") && OptimizePlan.For(strongPc, goal).All(i => i.Id != "cap"), "prometeu o limite de FPS sem poder mudar");
        Expect(OptimizePlan.Apply(plan.Where(i => i.Selected)), "não aplicou");
        Expect(cap == (goal == OptimizeGoal.Battery ? 30 : 144), $"{goal}: limite {cap}");
        Expect(FastFlagPresets.CurrentGraphicsPreset == (goal == OptimizeGoal.Battery ? GraphicsPreset.Lowest : GraphicsPreset.Potato) && FastFlagPresets.PauseLighting && FastFlagPresets.PlainSky, $"{goal}: gráficos");
        Expect(Store.Settings.FastFlags.Keys.All(FastFlagPresets.IsAllowlisted), "flag fora da allowlist");
        Expect(Store.Settings.Optimizer.PrioritizeRoblox == (goal != OptimizeGoal.Battery) && Store.Settings.Optimizer.CloseHiddenRoblox == (goal == OptimizeGoal.Potato) && !Store.Settings.Optimizer.BestPowerPlan, $"{goal}: opções");
        Expect(OptimizePlan.For(strongPc, goal, Extras(cap)).All(i => !i.Selected), $"{goal}: ainda sugere o que já está feito");
        Expect(Optimizer.UndoEverything() == 0 && Store.Settings.FastFlags.Count == 0 && !Optimizer.HasSomethingToUndo, $"{goal}: sobrou algo");
    }
    // From one goal to another, and the way back still leads to the start.
    FreshPc();
    FastFlagPresets.ApplyGraphicsPreset(GraphicsPreset.High);
    foreach (var goal in new[] { OptimizeGoal.Battery, OptimizeGoal.MaxFps })
        OptimizePlan.Apply(OptimizePlan.For(strongPc, goal).Where(i => i.Selected));
    Optimizer.UndoEverything();
    Expect(FastFlagPresets.CurrentGraphicsPreset == GraphicsPreset.High && !FastFlagPresets.PlainSky, "não voltou ao começo");
});

Check("O20", "a resolução menor vale só com o jogo aberto e volta sempre, também depois de uma queda", () =>
{
    var pc = FreshPc(o => o.PlayResolution = "1280x720");
    var options = Store.Settings.Optimizer;
    Expect(Optimizer.PlayResolutions().Select(m => m.Size).SequenceEqual(new[] { "1600x900", "1280x720" }), "ofereceu: " + string.Join(", ", Optimizer.PlayResolutions()));
    var t = DateTime.UtcNow;
    pc.BeforeChange = () => Expect(pc.Screen != FakePc.Normal || OnDisk().LowResolution, "trocou sem anotar antes");
    var player = pc.Start("RobloxPlayerBeta", t);
    var session = new PlaySession(t);
    session.Tick(t, options);
    Expect(pc.Screen == FakePc.Normal, "trocou antes de o jogo aparecer");
    player.Window = true;
    session.Tick(t.AddSeconds(4), options);
    Expect(pc.Screen.Size == "1280x720", "não trocou");
    pc.Screen = FakePc.Normal;   // the watcher before this one ended, and Windows took its size back
    session.Tick(t.AddSeconds(8), options);
    Expect(pc.Screen.Size == "1280x720", "perdeu a resolução ao trocar de jogo");
    pc.Screen = new(1600, 900, 144);   // the user changes it in the middle of the game
    session.Tick(t.AddSeconds(28), options);
    Expect(pc.Screen.Size == "1600x900", "atropelou a escolha feita no meio do jogo");
    player.Window = false;
    session.Tick(t.AddSeconds(40), options);
    Expect(pc.Screen == FakePc.Normal && !OnDisk().LowResolution, "não voltou ao fechar");

    player.Window = true;
    session.Tick(t.AddSeconds(50), options);
    Store.Load();   // crashed
    Optimizer.Recover(watched: false);
    Expect(pc.Screen.Size == "1280x720", "desfez com o jogo aberto");
    pc.Running.Clear();
    pc.ScreenRefuses = true;
    Optimizer.Recover(watched: false);
    Expect(OnDisk().LowResolution, "desistiu de voltar porque o Windows recusou uma vez");
    pc.ScreenRefuses = false;
    Optimizer.Recover(watched: false);
    Expect(pc.Screen == FakePc.Normal && !OnDisk().LowResolution, "a próxima abertura não desfez");

    // Turned off mid-game: back at once. A size this screen doesn't have, or a refusal: nothing happens.
    pc.Start("RobloxPlayerBeta", t, window: true);
    session = new PlaySession(t);
    session.Tick(t, options);
    session.Tick(t.AddSeconds(4), new OptimizerSettings());
    Expect(pc.Screen == FakePc.Normal, "continuou depois de desligar");
    Expect(!Optimizer.ApplyResolution("640x480") && !Optimizer.ApplyResolution("lixo") && !Store.State.LowResolution, "inventou um tamanho");
    pc.ScreenRefuses = true;
    Expect(!Optimizer.ApplyResolution("1280x720") && !Store.State.LowResolution, "ficou rastro de uma recusa");
});

Check("O21", "sem plano de alto desempenho, usa o modo de energia do Windows e devolve o anterior", () =>
{
    var balanced = Guid.Empty;
    var pc = FreshPc();
    pc.Plans.RemoveAll(p => p.IsHighPerformance);
    pc.Mode = balanced;
    pc.BeforeChange = () => Expect(pc.Mode != balanced || OnDisk().PowerMode is { } u && u.Previous == balanced, "trocou sem gravar antes");
    Optimizer.ApplyPowerPlan();
    Optimizer.ApplyPowerPlan();
    Expect(pc.Mode == Optimizer.BestPerformance && pc.PlanChanges.Count == 0, "não trocou o modo");
    Store.Load();
    Optimizer.Recover(watched: false);
    Expect(pc.Mode == balanced && OnDisk().PowerMode is null, "não voltou");
    Optimizer.ApplyPowerPlan();
    pc.OnBattery = true;
    Optimizer.ApplyPowerPlan();
    Expect(pc.Mode == balanced, "ficou no máximo na bateria");
    pc.OnBattery = false;
    Optimizer.ApplyPowerPlan();
    pc.Mode = new Guid("961cc777-2547-4f9d-8174-7d86181b8a7a");   // the user's choice, mid-game
    Optimizer.RestorePowerPlan();
    Expect(pc.Mode != balanced && Store.State.PowerMode is null, "atropelou a escolha do usuário");
    // With a real high performance plan the mode is left alone.
    pc = FreshPc(); pc.Mode = balanced;
    Optimizer.ApplyPowerPlan();
    Expect(pc.Active == FakePc.Fast && pc.Mode == balanced, "mexeu nos dois");
});

Check("O22", "limite de FPS do Roblox: grava, desfaz e espera o Roblox fechar", () =>
{
    string file = Path.Combine(sandbox, "limite.xml");
    const string xml = "<roblox version=\"4\"><Item class=\"UserGameSettings\"><Properties><int name=\"FramerateCap\">-1</int><float name=\"MasterVolume\">0.5</float></Properties></Item></roblox>";
    File.WriteAllText(file, xml);
    var pc = FreshPc();
    Optimizer.RobloxSettingsPath = file;
    try
    {
        Expect(!Optimizer.SetFrameCap(0) && !Optimizer.SetFrameCap(999) && File.ReadAllText(file) == xml && Store.State.FrameCap is null, "aceitou um valor que o Roblox não oferece");
        Expect(Optimizer.SetFrameCap(144) && Optimizer.SetFrameCap(30) && RobloxSettingsFile.ReadFrameCap(file) == 30, "não gravou");
        var player = pc.Start("RobloxPlayerBeta", DateTime.UtcNow);   // hidden in the tray: it would write its own values back
        Expect(!Optimizer.SetFrameCap(60), "gravou com o Roblox aberto");
        Optimizer.UndoEverything();
        Expect(RobloxSettingsFile.ReadFrameCap(file) == 30 && OnDisk().FrameCapUndoWaits && Optimizer.HasSomethingToUndo, "perdeu o que falta desfazer");
        pc.Running.Remove(player);
        Store.Load();
        Optimizer.Recover(watched: false);
        Expect(File.ReadAllText(file) == xml && !Optimizer.HasSomethingToUndo, "não voltou exatamente");

        Optimizer.SetFrameCap(60);
        RobloxSettingsFile.WriteFrameCap(240, file);   // chosen later in Roblox's menu
        Optimizer.RestoreFrameCap();
        Expect(RobloxSettingsFile.ReadFrameCap(file) == 240, "atropelou a escolha feita depois");
        File.WriteAllText(file, xml.Replace("FramerateCap", "Outro"));
        Expect(RobloxSettingsFile.ReadFrameCap(file) is null && !Optimizer.SetFrameCap(60), "inventou a configuração num arquivo sem ela");
        Expect(!RobloxSettingsFile.WriteFrameCap(60), "uma execução de teste alcançou o Roblox de verdade");
    }
    finally { Optimizer.RobloxSettingsPath = null; }
});

Check("O23", "última partida: aponta o que segurou o jogo, e fica quieto quando não sabe", () =>
{
    SessionReport? Play(int samples, SessionSample s)
    {
        var t = DateTime.UtcNow;
        var tally = new SessionTally(t);
        for (int i = 1; i <= samples; i++)
            tally.Add(s, t.AddSeconds(5 * i));
        return tally.Report();
    }
    string Ids(SessionSample s) => string.Join(",", Play(60, s)!.Judge().Select(f => f.Id));
    var calm = new SessionSample(0.5, 0.4, 6L << 30, 10, 1, 0);
    Expect(Play(10, calm) is null, "concluiu algo de um jogo de segundos");
    Expect(Ids(calm) == "none" && Math.Abs(Play(60, calm)!.Minutes - 5) < 0.01, Ids(calm));
    Expect(Ids(calm with { Gpu = 0.97, Cpu = 0.95 }) == "gpu" && Ids(calm with { Cpu = 0.95 }) == "cpu", "limite errado");
    Expect(Ids(calm with { FreeMemory = 200L << 20, CpuLimit = 0.5, Antivirus = 0.9, Gpu = 0.9 }) == "memory,slowed,scan,gpu", Ids(calm with { FreeMemory = 200L << 20, CpuLimit = 0.5, Antivirus = 0.9, Gpu = 0.9 }));
    Expect(Ids(calm with { PagesIn = 50000 }) == "none", "chamou de falta de memória o jogo carregando");
    Expect(Ids(new SessionSample(null, null, null, null, null, null)) == "" && Ids(calm with { CpuLimit = 0 }) == "none", "inventou sem medir");

    // Through a whole pretend game, and with the real counters of this PC.
    var pc = FreshPc();
    var start = DateTime.UtcNow;
    var player = pc.Start("RobloxPlayerBeta", start, window: true);
    int asked = 0;
    var session = new PlaySession(start) { Probe = _ => { asked++; return calm; } };
    for (int s = 0; s < 300; s += 2)
        session.Tick(start.AddSeconds(s), new OptimizerSettings());
    session.Stop();
    session.Stop();
    Expect(asked is >= 45 and <= 60 && OnDisk().LastSession is { Minutes: > 4.5 and < 5.1 }, $"perguntou {asked} vezes");
    using var probe = new SessionProbe();
    Thread.Sleep(1100);
    var real = probe.Sample(new[] { Environment.ProcessId });
    Console.WriteLine($"      este PC agora: {real}");
    Expect(real is { Cpu: >= 0 and <= 1, FreeMemory: > 0 }, "os contadores do Windows não responderam");
});

Check("O24", "FPS a partir dos momentos em que os quadros aparecem", () =>
{
    List<long> Times(params (int Count, double Ms)[] parts)
    {
        var list = new List<long> { 0 };
        foreach (var (count, ms) in parts)
            for (int i = 0; i < count; i++)
                list.Add(list[^1] + (long)(ms * 10_000));
        return list;
    }
    var (fps, low) = FrameStats.From(Times((600, 1000.0 / 60)))!.Value;
    Expect(Math.Abs(fps - 60) < 0.1 && Math.Abs(low - 60) < 0.1, $"{fps} / {low}");
    (fps, low) = FrameStats.From(Times((594, 1000.0 / 60), (6, 100)))!.Value;
    Expect(Math.Abs(low - 10) < 0.1 && fps < 60 && fps > 55, $"não viu os engasgos: {fps} / {low}");
    var twice = Times((100, 20)).SelectMany(x => new[] { x, x }).ToList();
    Expect(Math.Abs(FrameStats.From(twice)!.Value.Fps - 50) < 0.1, "contou o mesmo quadro duas vezes");
    Expect(FrameStats.From(Times((5, 16))) is null && FrameStats.From(Array.Empty<long>()) is null, "concluiu de quase nada");
});

Check("I5", "todo texto do app tem tradução, com os mesmos espaços para valores", () =>
{
    var pt = L.Portuguese();
    Expect(pt.Count > 700, $"pt.json não veio junto: {pt.Count} textos");
    string Holes(string s) => string.Join(" ", System.Text.RegularExpressions.Regex.Matches(s, @"\{\d+[^}]*\}").Select(m => m.Value).Order());
    Expect(pt.FirstOrDefault(p => Holes(p.Key) != Holes(p.Value)) is { Key: null }, $"valores diferentes: {pt.FirstOrDefault(p => Holes(p.Key) != Holes(p.Value)).Key}");
    Expect(pt.FirstOrDefault(p => p.Value.Trim().Length == 0) is { Key: null }, "tradução vazia");

    var root = new DirectoryInfo(AppContext.BaseDirectory);
    while (root is not null && !File.Exists(Path.Combine(root.FullName, "windows", "BloxCode.csproj")))
        root = root.Parent;
    Expect(root is not null, "não achei o código-fonte");
    var files = new[] { "windows", "linux", "shared" }.SelectMany(d => Directory.EnumerateFiles(Path.Combine(root!.FullName, d), "*.*", SearchOption.AllDirectories))
        .Where(f => !f.Contains(@"\obj\") && !f.Contains(@"\bin\")).ToList();

    var missing = new List<string>();
    foreach (string file in files.Where(f => f.EndsWith(".cs")))
    {
        string code = File.ReadAllText(file);
        foreach (System.Text.RegularExpressions.Match call in System.Text.RegularExpressions.Regex.Matches(code, @"\bL\.(?:[TK]\(""|F\(\$"")"))
            if (KeyAt(code, call.Index + call.Length, call.Value.Contains('$')) is var key && !pt.ContainsKey(key))
                missing.Add($"{Path.GetFileName(file)}: {key}");
    }
    foreach (string file in files.Where(f => f.EndsWith("xaml")))
        foreach (var element in System.Xml.Linq.XDocument.Load(file).Descendants())
            foreach (var a in element.Attributes().Where(a => a.Name.LocalName is "Text" or "Content" or "Header" or "ToolTip" or "Title" or "Description" or "AutomationProperties.Name" or "ToolTip.Tip" or "Watermark"
                                                              || (a.Name.LocalName == "Tag" && element.Name.LocalName == "TextBox")))
                if (a.Value.StartsWith("{ui:Tr ") ? !pt.ContainsKey(System.Text.RegularExpressions.Regex.Replace(a.Value[7..^1], "^Text=", "").Trim('\'').Replace(@"\'", "'")) : !a.Value.StartsWith('{') && System.Text.RegularExpressions.Regex.IsMatch(a.Value, @"\p{L}{2}") && !pt.ContainsKey(a.Value))
                    missing.Add($"{Path.GetFileName(file)}: {a.Value}");
    foreach (string name in Enum.GetNames<GraphicsPreset>().Concat(Enum.GetNames<AccentColor>()).Concat(Enum.GetNames<LaunchTheme>()))
        if (!pt.ContainsKey(name))
            missing.Add(name);
    Expect(missing.Count == 0, $"{missing.Count} sem tradução: {string.Join(" | ", missing.Take(8))}");

    // The text of a literal starting at i; an interpolated one with {0}, {1:0}… where its values go.
    static string KeyAt(string code, int i, bool interpolated)
    {
        var key = new System.Text.StringBuilder();
        for (int hole = 0; code[i] != '"'; i++)
        {
            if (code[i] == '\\')
                key.Append(code[++i] switch { 'n' => '\n', var c => c });
            else if (!interpolated || code[i] != '{')
                key.Append(code[i]);
            else
            {
                int depth = 0, format = -1;
                bool quoted = false;
                int end = i + 1;
                for (; quoted || depth > 0 || code[end] != '}'; end++)
                {
                    if (code[end] == '"') quoted = !quoted;
                    else if (quoted) continue;
                    else if (code[end] is '(' or '{' or '[') depth++;
                    else if (code[end] is ')' or '}' or ']') depth--;
                    else if (code[end] == ':' && depth == 0 && format < 0) format = end;
                }
                key.Append('{').Append(hole++).Append(format < 0 ? "" : code[format..end]).Append('}');
                i = end;
            }
        }
        return key.ToString();
    }
});

Check("I6", "o app em português: frases com valores, presets, e volta ao inglês", () =>
{
    try
    {
        L.Use(AppLanguage.Portuguese);
        Expect(L.IsPortuguese && L.T("Cancel") == "Cancelar", L.T("Cancel"));
        Expect(L.F($"Delete {"Meu perfil"}?") == "Excluir Meu perfil?", L.F($"Delete {"Meu perfil"}?"));
        Expect(GraphicsPresetText.Name(GraphicsPreset.Potato) == "Batata", GraphicsPresetText.Name(GraphicsPreset.Potato));
        Expect(GameProfiles.Describe(GameProfiles.PresetPrefix + "Low") == "qualidade Baixo", GameProfiles.Describe(GameProfiles.PresetPrefix + "Low") ?? "null");
        Expect(ModCatalog.Slots.Single(s => s.Id == "death").Title == "Morte", "catálogo de mods em inglês");
        Expect(GameHistory.Ago(DateTime.UtcNow.AddHours(-3)) == "há 3 h", GameHistory.Ago(DateTime.UtcNow.AddHours(-3)));
        Expect(L.T("A text nobody translated") == "A text nobody translated", "texto novo não pode sumir");
    }
    finally { L.Use(AppLanguage.English); }
    Expect(!L.IsPortuguese && L.T("Cancel") == "Cancel" && ModCatalog.Slots.Single(s => s.Id == "death").Title == "Death", "não voltou ao inglês");
});

Check("O18", "um launch em andamento é visto (o download adiado sai da frente)", () =>
{
    string name = "BloxCode-Launch-bughunt-" + Guid.NewGuid().ToString("N")[..8];
    Expect(!LaunchGate.IsTaken(name), "ninguém abriu ainda");
    using (var gate = new LaunchGate(name, CancellationToken.None))
    {
        Expect(gate.Entered.Result && LaunchGate.IsTaken(name), "não viu o launch");
    }
    Expect(SpinWait.SpinUntil(() => !LaunchGate.IsTaken(name), 2000), "acha que ainda há um launch");
});

// ---------- Rodada 3 (1.14.0): defeitos achados na verificação das funções ----------
Check("V1", "presets antigos migram uma vez só; as flags de textura que o Roblox retirou saem, também dos perfis", () =>
{
    File.Delete(Paths.StateFile);
    Store.Settings.FastFlags = new();
    FastFlagPresets.ApplyGraphicsPreset(GraphicsPreset.Potato);   // spells the same as 1.2.0's Lowest
    foreach (string flag in FastFlagPresets.Retired)
        FastFlagPresets.Set(flag, "1");
    Store.Settings.FastFlagProfiles["Antigo"] = new(Store.Settings.FastFlags);
    Store.SaveSettings();
    Store.Load();
    Expect(FastFlagPresets.CurrentGraphicsPreset == GraphicsPreset.Lowest && Store.State is { PresetsUpgraded: true, RetiredFlagsRemoved: true }, "o Lowest antigo devia migrar na primeira abertura");
    Expect(!Store.Settings.FastFlagProfiles["Antigo"].Keys.Any(FastFlagPresets.Retired.Contains) && Store.Settings.FastFlagProfiles["Antigo"].Count == 9, "perfil com flags mortas, ou que perdeu outras");
    FastFlagPresets.ApplyGraphicsPreset(GraphicsPreset.Potato);
    Store.SaveSettings();
    Store.Load();
    Store.Load();
    Expect(FastFlagPresets.CurrentGraphicsPreset == GraphicsPreset.Potato, "a escolha do usuário foi desfeita ao reabrir");

    // Coming from 1.14.0: the presets were already upgraded there, the texture flags weren't.
    Store.State.RetiredFlagsRemoved = false;
    FastFlagPresets.Set(FastFlagPresets.Retired[1], "2");
    Store.State.OptimizedFlags[FastFlagPresets.Retired[1]] = new ValueUndo { After = "2" };
    Store.SaveSettings();
    Store.SaveState();
    Store.Load();
    Expect(FastFlagPresets.CurrentGraphicsPreset == GraphicsPreset.Potato && FastFlagPresets.Get(FastFlagPresets.Retired[1]) is null && Store.State.OptimizedFlags.Count == 0, "vindo da 1.14.0");
    Store.Settings.FastFlagProfiles.Clear();
    Store.Settings.FastFlags = new();
    Store.SaveSettings();
});

Check("V1b", "um State.json ilegível na hora não é sobrescrito só para anotar a migração", () =>
{
    string good = File.ReadAllText(Paths.StateFile).Replace("\"PresetsUpgraded\": true", "\"PresetsUpgraded\": false");
    File.WriteAllText(Paths.StateFile, good);
    using (new FileStream(Paths.StateFile, FileMode.Open, FileAccess.Read, FileShare.None))
        Store.Load();
    Expect(File.ReadAllText(Paths.StateFile) == good, "sobrescreveu");
    Store.Load();
});

Check("V1c", "um estilo que esta versão não conhece vira o padrão, sem perder as outras configurações", () =>
{
    string good = File.ReadAllText(Paths.SettingsFile);
    try
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse(good)!.AsObject();
        json["Style"] = "Hologram";
        json["FrameBackdrop"] = 77;
        json["Channel"] = "zteste";
        File.WriteAllText(Paths.SettingsFile, json.ToJsonString());
        Store.Load();
        Expect(Store.Settings is { Style: AppStyle.Manual, FrameBackdrop: WindowBackdrop.Off, Channel: "zteste" }, $"{Store.Settings.Style} {Store.Settings.Channel}");
        json["Style"] = "Fase";
        File.WriteAllText(Paths.SettingsFile, json.ToJsonString());
        Store.Load();
        Expect(Store.Settings.Style == AppStyle.Fase, "não leu o estilo salvo");
    }
    finally
    {
        File.WriteAllText(Paths.SettingsFile, good);
        Store.Load();
    }
});

Check("V2", "queda de energia no meio do jogo não infla o tempo jogado", () =>
{
    GameHistory.Clear();
    var now = DateTime.UtcNow;
    var lost = new GameSession(1, Job, "1.2.3.4", ServerKind.Public, null, now.AddHours(-48));
    GameHistory.Joined(lost, null);
    GameHistory.Seen(new[] { lost }, now.AddHours(-47));
    Expect(Math.Abs(GameHistory.Load()[0].Played.TotalMinutes - 60) < 1, "a Home ainda conta até agora");
    Expect(Math.Abs(GameHistory.Stats(TimeSpan.FromDays(7)).Total.TotalMinutes - 60) < 1, "as estatísticas ainda contam até agora");
    Expect(Math.Abs(PlayStatsReport.Build(GameHistory.Load(), 7, now).Total.TotalMinutes - 60) < 1, "a página Stats ainda conta até agora");

    // The next watcher starts while another window may be in a game.
    var going = new GameSession(2, "1" + Job[1..], "1.2.3.4", ServerKind.Public, null, now.AddHours(-2));
    GameHistory.Joined(going, null);
    GameHistory.Seen(new[] { going }, now.AddMinutes(-1));
    GameHistory.CloseDangling(now, onlyLost: true);
    var list = GameHistory.Load();
    Expect(list.Single(g => g.PlaceId == 1).LeftAt == now.AddHours(-47), "a visita perdida devia acabar quando foi vista pela última vez");
    Expect(list.Single(g => g.PlaceId == 2).LeftAt is null, "fechou uma visita que continua");
    GameHistory.CloseDangling(now);
    Expect(GameHistory.Load().Single(g => g.PlaceId == 2).LeftAt == now, "a visita viva devia acabar agora");
    GameHistory.Clear();
});

Check("V3", "Roblox que não responde vira erro com explicação, não um cancelamento silencioso", () =>
{
    var pinned = Store.Settings.PinnedVersion;
    var timeout = Bootstrapper.ManifestTimeout;
    Store.Settings.PinnedVersion = "version-0123456789abcdef";
    Bootstrapper.ManifestTimeout = TimeSpan.FromSeconds(1);
    try
    {
        using var http = new HttpClient(new SilentManifest());
        var boot = new Bootstrapper(http, LaunchSettings.Parse(new[] { "-player", "-nolaunch" }), new Progress<BootstrapProgress>());
        Exception? error = null;
        try { boot.RunAsync(CancellationToken.None).GetAwaiter().GetResult(); } catch (Exception ex) { error = ex; }
        Expect(error is TimeoutException, $"veio {error?.GetType().Name}: {error?.Message}");

        // Cancel is still a cancel.
        using var cancel = new CancellationTokenSource();
        Bootstrapper.ManifestTimeout = TimeSpan.FromSeconds(30);
        SilentManifest.Asked = () => cancel.Cancel();
        try { boot.RunAsync(cancel.Token).GetAwaiter().GetResult(); error = null; } catch (Exception ex) { error = ex; }
        Expect(error is OperationCanceledException, $"cancelar virou {error?.GetType().Name}");
    }
    finally
    {
        SilentManifest.Asked = null;
        Store.Settings.PinnedVersion = pinned;
        Bootstrapper.ManifestTimeout = timeout;
    }
});

Check("V4", "um arquivo que só tem nome de PNG é recusado", () =>
{
    var cursor = ModCatalog.Slots.Single(s => s.Id == "cursor");
    string fake = Path.Combine(sandbox, "fake.png"), dir = Path.Combine(sandbox, "v4");
    File.WriteAllText(fake, "isto não é uma imagem");
    bool refused = false;
    try { ModCatalog.Apply(cursor, fake, dir); } catch (InvalidOperationException) { refused = true; }
    Expect(refused && ModCatalog.CurrentFile(cursor, dir) is null, "aceitou");
    File.WriteAllBytes(fake, ModPresets.Resource("Cursor.From2006.ArrowCursor.png"));
    ModCatalog.Apply(cursor, fake, dir);
    Expect(ModCatalog.CurrentFile(cursor, dir) is not null, "recusou um PNG de verdade");
});

Check("V4b", "uma imagem quebrada já na pasta não derruba a página Mods", () =>
{
    string fake = Path.Combine(sandbox, "broken.png");
    File.WriteAllText(fake, "isto não é uma imagem");
    var load = typeof(BloxCode.UI.Pages.ModsPage).GetMethod("LoadImage", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    Expect(load.Invoke(null, new object?[] { fake }) is null, "devia mostrar o ícone comum");
});

Check("V5", "renomear um perfil leva junto os jogos que o usam", () =>
{
    Store.Settings.FastFlagProfiles.Clear();
    Store.Settings.GameProfiles.Clear();
    Store.Settings.FastFlagProfiles["Antigo"] = new() { ["FFlagX"] = "True" };
    Store.Settings.GameProfiles[10] = "profile:Antigo";
    Store.Settings.GameProfiles[11] = "preset:Low";
    GameProfiles.RenameProfile("Antigo", "Novo");
    Expect(Store.Settings.GameProfiles[10] == "profile:Novo" && Store.Settings.GameProfiles[11] == "preset:Low", "o jogo ficou com o nome antigo");
    GameProfiles.FlagsForLaunch("roblox://experiences/start?placeId=10", out string? used);
    Expect(used == "Novo profile" && Store.Settings.FastFlagProfiles.Count == 1, $"usou {used}");
    Store.Settings.FastFlagProfiles.Clear();
    Store.Settings.GameProfiles.Clear();
});

Check("V7", "Reset all: um preset conta uma vez, e uma fonte de emoji própria não conta", () =>
{
    string dir = Path.Combine(sandbox, "v7");
    Directory.CreateDirectory(dir);
    Expect(ModPresets.CurrentChanges(dir).Count == 0, "nada mudou ainda");
    string emoji = Path.Combine(dir, "content", "fonts", "TwemojiMozilla.ttf");
    Directory.CreateDirectory(Path.GetDirectoryName(emoji)!);
    File.WriteAllText(emoji, "minha fonte");
    Expect(ModPresets.CurrentChanges(dir).Count == 0, "o botão aparece sem ter o que fazer");
    ModPresets.Set(ModPresets.OldCharacterSounds, true, dir);
    ModPresets.Set(ModPresets.OldAvatarBackground, true, dir);
    ModPresets.SetCursor(CursorStyle.From2013, dir);
    Expect(ModPresets.CurrentChanges(dir).Count == 3, $"3 presets viraram {ModPresets.CurrentChanges(dir).Count}");
});

Check("V8", "só o download adiantado ligado já mantém alguém olhando o Roblox", () =>
{
    string saved = JsonSerializer.Serialize(Store.Settings);
    try
    {
        var s = Store.Settings;
        s.ShowServerLocation = s.RememberGames = s.MultiInstance = s.DiscordRichPresence = false;
        s.BreakReminderMinutes = 0;
        s.Integrations = new();
        s.Optimizer = new();
        Tools.Update(d => d.ExplainDrops = d.WarnFarServer = false);
        s.PrefetchUpdates = true;
        s.PinnedVersion = null;
        Expect(ActivityWatcher.IsWanted, "o download nunca aconteceria");
        s.PrefetchUpdates = false;
        Expect(!ActivityWatcher.IsWanted, "nada ligado, nada a fazer");
        Tools.Update(d => d.ExplainDrops = true);
        Expect(ActivityWatcher.IsWanted, "ninguém explicaria uma queda");
        File.Delete(Tools.FilePath);
    }
    finally
    {
        File.WriteAllText(Paths.SettingsFile, saved);
        Store.Load();
    }
});

Check("V9", "links share-links são aceitos e nomes de flag incompletos não", () =>
{
    Expect(RobloxLink.ToLaunchArgs("https://www.roblox.com/share-links?code=abc123&type=Server") == RobloxLink.ToLaunchArgs("https://www.roblox.com/share?code=abc123&type=Server"), "share-links");
    foreach (string prefix in new[] { "FFlag", "DFFlag", "FInt", "DFInt", "FString", "DFString", "FLog", "DFLog", "SFFlag" })
        Expect(FastFlagValidator.ValidateName(prefix) is not null, prefix);
    Expect(FastFlagValidator.ValidateName("FFlagX") is null, "recusou uma flag boa");
});

Check("V9b", "o arquivo do usuário volta quando o preset de mod é desligado", () =>
{
    string dir = Path.Combine(sandbox, "v9"), jump = Path.Combine(dir, "content", "sounds", "action_jump.mp3");
    Directory.CreateDirectory(Path.GetDirectoryName(jump)!);
    File.WriteAllText(jump, "meu pulo");
    ModPresets.Set(ModPresets.OldCharacterSounds, true, dir);
    ModPresets.Set(ModPresets.OldCharacterSounds, true, dir);   // twice: the preset's own copy isn't the user's
    Expect(ModPresets.IsOn(ModPresets.OldCharacterSounds, dir), "não ligou");
    ModPresets.Set(ModPresets.OldCharacterSounds, false, dir);
    Expect(File.ReadAllText(jump) == "meu pulo" && !Directory.Exists(dir + "-replaced"), "o som do usuário se perdeu");

    string arrow = Path.Combine(dir, "content", "textures", "Cursors", "KeyboardMouse", "ArrowCursor.png");
    Directory.CreateDirectory(Path.GetDirectoryName(arrow)!);
    File.WriteAllText(arrow, "minha seta");
    ModPresets.SetCursor(CursorStyle.From2006, dir);
    ModPresets.SetCursor(CursorStyle.From2013, dir);
    ModPresets.SetCursor(CursorStyle.Default, dir);
    Expect(File.ReadAllText(arrow) == "minha seta", "a seta do usuário se perdeu");

    // Taken out by the user while the preset was on: it stays out.
    ModPresets.SetCursor(CursorStyle.From2006, dir);
    ModCatalog.Reset(ModCatalog.Slots.Single(s => s.Id == "cursor"), dir);
    ModPresets.SetCursor(CursorStyle.From2006, dir);
    ModPresets.SetCursor(CursorStyle.Default, dir);
    Expect(!File.Exists(arrow) && !Directory.Exists(dir + "-replaced"), "um arquivo removido voltou");
});

Check("V10", "o código de um servidor privado não vai para o log", () =>
{
    foreach (string text in new[]
    {
        "roblox://experiences/start?placeId=1&linkCode=SEGREDO123&x=1", "https://www.roblox.com/games/1/a?privateServerLinkCode=SEGREDO123",
        "roblox://navigation/share_links?code=SEGREDO123&type=Server",
        "roblox-player:1+placelauncherurl:https%3A%2F%2Fx%3FplaceId%3D1%26accessCode%3DSEGREDO123%26linkCode%3DSEGREDO123+browsertrackerid:7",
    })
    {
        string masked = Logger.Mask(text);
        Expect(!masked.Contains("SEGREDO") && masked.Contains("***"), masked);
    }
    Expect(Logger.Mask("status code=404 linkcode") == "status code=404 linkcode", "mudou uma linha comum");
});

// ---------- Quando algo dá errado: explicação e relatório ----------
Check("P1", "cada falha de launch vira uma explicação e uma solução em linguagem simples", () =>
{
    static IOException Io(uint code) => new("texto técnico", unchecked((int)code));
    static HttpRequestException Status(System.Net.HttpStatusCode code) => new("texto técnico", null, code);
    var noInternet = new HttpRequestException("texto técnico", new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.HostNotFound));
    var refused = new HttpRequestException("texto técnico", new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionRefused));
    var cases = new (string Name, Exception Error, string Says)[]
    {
        ("sem internet", new AggregateException("Could not reach any Roblox deployment mirror", new TimeoutException("texto técnico"), noInternet), "on the internet"),
        ("conexão recusada", new AggregateException("texto técnico", refused), "couldn't connect"),
        ("demora", new TimeoutException("texto técnico"), "too long"),
        ("cancelado pelo tempo", new TaskCanceledException("texto técnico"), "too long"),
        ("disco cheio", Io(0x80070070), "disk is full"),
        ("arquivo em uso", Io(0x80070020), "Another program"),
        ("roblox aberto", new RobloxOpenException("Roblox"), "still open"),
        ("sem lugar ao lado", new NoRoomBesideException(), "beside"),
        ("sem permissão", new UnauthorizedAccessException("texto técnico"), "didn't let Blox Code"),
        ("antivírus", new System.ComponentModel.Win32Exception(225), "antivirus"),
        ("exe estragado", new System.ComponentModel.Win32Exception(193), "damaged"),
        ("sem memória", new System.ComponentModel.Win32Exception(1455), "memory"),
        ("download estragado", new HttpRequestException("texto técnico", new DamagedDownloadException("texto técnico")), "arrived damaged"),
        ("certificado", new HttpRequestException("texto técnico", new System.Security.Authentication.AuthenticationException("texto técnico")), "safe connection"),
        ("muitos pedidos", Status(System.Net.HttpStatusCode.TooManyRequests), "slow down"),
        ("servidor fora", Status(System.Net.HttpStatusCode.ServiceUnavailable), "having trouble"),
        ("rede bloqueando", Status(System.Net.HttpStatusCode.Forbidden), "refused"),
        ("versão fixa", new PinnedVersionGoneException("version-0123456789abcdef", new Exception()), "pinned"),
        ("canal", new InvalidChannelException("zcanary", null), "channel"),
        ("resposta estranha", new InvalidDataException("texto técnico"), "didn't understand"),
    };
    foreach (var (name, error, says) in cases)
    {
        var problem = LaunchProblem.From(error);
        Expect(problem.What.Contains(says, StringComparison.OrdinalIgnoreCase), $"{name}: {problem.What}");
        Expect(problem.Fix.Length > 10 && !(problem.What + problem.Fix).Contains("texto técnico"), $"{name}: sem solução ou com texto técnico");
    }
    Expect(LaunchProblem.From(Io(0x80070070), 50L << 20).Fix.Contains("50 MB"), "não diz quanto espaço resta");
    Expect(LaunchProblem.From(new Exception("algo novo")).What == "algo novo", "uma falha desconhecida deve mostrar o que se sabe");
});

Check("P2", "o relatório não leva nome de usuário, jogos, servidores nem programas", () =>
{
    string Clean(string s) => Diagnostics.Mask(s);
    Expect(Clean(@"C:\Users\Maria Silva\AppData\Local") == @"C:\Users\***\AppData\Local", Clean(@"C:\Users\Maria Silva\AppData\Local"));
    Expect(Clean(@"""C:\\Users\\Maria\\x.ico""") == @"""C:\\Users\\***\\x.ico""", "caminho em JSON");
    foreach (string secret in new[] { "Joined place 920587237 (Public server)", "roblox://experiences/start?placeId=920587237&gameInstanceId=" + Job,
                 "x%3FplaceId%3D920587237%26userId%3D920587237+browsertrackerid:920587237", "server at 128.116.45.33" })
        Expect(!Clean(secret).Contains("920587237") && !Clean(secret).Contains(Job) && !Clean(secret).Contains("128.116"), Clean(secret));
    foreach (string kept in new[] { "0.751.0.7511605_20261226T012528Z_Player_768A0_last.log", "version-52ce6b53b208434f", "Blox Code 1.14.0", "Microsoft Windows NT 10.0.26300.0" })
        Expect(Clean(kept) == kept, $"apagou demais: {Clean(kept)}");

    string saved = JsonSerializer.Serialize(Store.Settings), log = Path.Combine(Paths.Logs, "teste-relatorio.log"), zipPath = Path.Combine(sandbox, "relatorio.zip");
    try
    {
        Store.Settings.PinnedGames = new() { new PinnedGame { PlaceId = 920587237, Name = "Jogo Secreto" } };
        Store.Settings.GameProfiles = new() { [920587237] = "preset:Low" };
        Store.Settings.Integrations = new() { new Integration { Name = "Programa Secreto", Path = @"C:\x\secreto.exe", Arguments = "--senha 123" } };
        Store.Settings.FastFlags = new() { ["FFlagTeste"] = "True" };
        Directory.CreateDirectory(Paths.Logs);
        File.WriteAllText(log, "10:00:00.000 [INFO] [Integrations::Start] Started Programa Secreto (PID 5)\r\n10:00:01.000 [INFO] [PlaySession::Programs] Asking Secreto (PID 9) to close\r\n"
            + "10:00:02.000 [INFO] [Optimizer::Tune] RobloxPlayerBeta (PID 7) goes first\r\n10:00:03.000 [INFO] [ActivityWatcher::Joined] Joined place 920587237 (Public server)\r\n");
        using (new FileStream(log, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))   // still being written, like today's log
            Diagnostics.WriteAsync(zipPath).GetAwaiter().GetResult();
        using var zip = System.IO.Compression.ZipFile.OpenRead(zipPath);
        string all = string.Join("\n", zip.Entries.Select(e => { using var r = new StreamReader(e.Open()); return r.ReadToEnd(); }));
        foreach (string secret in new[] { "Secreto", "senha", "920587237", Environment.UserName + "\\" })
            Expect(!all.Contains(secret, StringComparison.OrdinalIgnoreCase), $"vazou: {secret}");
        foreach (string kept in new[] { "FFlagTeste", "Blox Code: ", "Memory: ", "RobloxPlayerBeta (PID 7) goes first", "Joined place ***" })
            Expect(all.Contains(kept), $"faltou: {kept}");
        Expect(zip.Entries.Any(e => e.FullName == "report.txt") && !File.Exists(zipPath + ".tmp"), "zip incompleto");
    }
    finally
    {
        File.Delete(log);
        File.WriteAllText(Paths.SettingsFile, saved);
        Store.Load();
    }
});

// ---------- Ideias da primeira lista ----------
Check("I1", "importar reconhece o Corestrap, novo ou vindo de um Bloxstrap atualizado", () =>
{
    foreach (var (folder, exe) in new[] { ("Corestrap", "Corestrap.exe"), ("Bloxstrap", "Corestrap.exe"), ("Bloxstrap", "Bloxstrap.exe") })
    {
        string root = Path.Combine(sandbox, "corestrap-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(Path.Combine(root, folder));
        File.WriteAllText(Path.Combine(root, folder, exe), "x");
        File.WriteAllText(Path.Combine(root, folder, "Settings.json"), "{}");
        var found = LauncherImport.Find(root);
        Expect(found.Count == 1 && found[0].Name == Path.GetFileNameWithoutExtension(exe), $"{folder}/{exe}: {string.Join(", ", found)}");
    }
});

Check("I2", "velocidade e tempo restante do download só contam o que veio da internet", () =>
{
    var rate = new DownloadRate();
    Expect(rate.Describe(1 << 20) == "", "não devia adivinhar sem dados");
    for (int i = 0; i <= 40; i++)
        rate.Add(1 << 20, TimeSpan.FromSeconds(i * 0.25));   // 4 MB/s
    Expect(Math.Abs(rate.PerSecond!.Value / (1 << 20) - 4) < 0.05, $"velocidade: {rate.PerSecond}");
    string text = rate.Describe(120L << 20);
    Expect(text.EndsWith("MB/s, about 30 s left"), text);
    Expect(rate.Describe(1200L << 20).EndsWith("about 5 min left"), rate.Describe(1200L << 20));
    for (int i = 1; i <= 24; i++)
        rate.Add(128 << 10, TimeSpan.FromSeconds(10 + i * 0.25));   // slows down to 512 KB/s
    Expect(rate.Describe(1 << 20).StartsWith("512 KB/s"), $"não acompanhou a queda: {rate.Describe(1 << 20)}");
});

Check("I3", "jogos fixados e recentes entram no menu da barra de tarefas, sem repetir", () =>
{
    var settings = new Settings { PinnedGames = new() { new PinnedGame { PlaceId = 10, Name = "[🎃] Fixado" } } };
    var now = DateTime.UtcNow;
    var history = Enumerable.Range(1, 9).Select(i => new PlayedGame { PlaceId = i == 1 ? 10 : i, Name = $"Jogo {i}", JoinedAt = now, LeftAt = now }).ToList();
    var items = JumpLists.Build(settings, history, @"C:\x\BloxCode.exe").Cast<System.Windows.Shell.JumpTask>().ToList();
    var games = items.Where(i => i.CustomCategory is not null).ToList();
    Expect(games.Count == JumpLists.MaxGames && games[0].Title == "Fixado" && games.Count(g => g.Arguments.Contains("placeId=10\"")) == 1, string.Join(" | ", games.Select(g => g.Title)));
    Expect(games[0].Arguments == $"-player \"{RobloxLink.ToLaunchArgs("10")}\"" && LaunchSettings.Parse(new[] { "-player", RobloxLink.ToLaunchArgs("10")! }).Mode == LaunchMode.Player, games[0].Arguments);
    Expect(LaunchSettings.Parse(new[] { "-studio" }).Mode == LaunchMode.Studio && LaunchSettings.Parse(new[] { "-menu" }).ExplicitMenu, "argumentos do menu");
    Expect(RobloxLink.PlaceIdOf("https://www.roblox.com/pt/games/920587237/Adopt-Me?x=1") == 920587237 && RobloxLink.PlaceIdOf("roblox://experiences/start?placeId=5&linkCode=a") == 5
        && RobloxLink.PlaceIdOf("") is null && RobloxLink.PlaceIdOf("oi") is null && RobloxLink.PlaceIdOf("https://www.roblox.com/share?code=ab&type=Server") is null, "link para fixar");
});

Check("I4", "backup guarda e devolve a configuração, e recusa o que poderia rodar um programa", () =>
{
    string saved = JsonSerializer.Serialize(Store.Settings), path = Path.Combine(sandbox, "backup.zip"), evil = Path.Combine(sandbox, "mau.zip");
    string mods = Paths.Modifications, sound = Path.Combine(mods, "content", "sounds", "backup.ogg");
    try
    {
        Store.Settings.FastFlags = new() { ["DFIntTaskSchedulerTargetFps"] = "120" };
        Store.Settings.PinnedGames = new() { new PinnedGame { PlaceId = 7, Name = "Sete" } };
        Store.Settings.Accent = AccentColor.Rose;
        Store.Settings.Channel = "production";
        Store.Settings.Integrations = new() { new Integration { Name = "Meu", Path = @"C:\meu.exe" } };
        Store.SaveSettings();
        Directory.CreateDirectory(Path.GetDirectoryName(sound)!);
        File.WriteAllText(sound, "um");
        File.WriteAllText(Path.Combine(mods, "dxgi.dll"), "x");
        Backup.WriteAsync(path).GetAwaiter().GetResult();
        using (var zip = System.IO.Compression.ZipFile.OpenRead(path))
        {
            string json = new StreamReader(zip.GetEntry(Backup.SettingsEntry)!.Open()).ReadToEnd();
            Expect(!json.Contains("meu.exe") && !json.Contains("\"BackgroundApps\"") && zip.GetEntry("mods/dxgi.dll") is null, "levou programas no backup");
        }

        Store.Settings.FastFlags = new();
        Store.Settings.PinnedGames = new();
        Store.Settings.Accent = AccentColor.Sky;
        Store.Settings.Channel = "zcanary";
        Store.SaveSettings();
        File.WriteAllText(sound, "dois");
        var result = Backup.RestoreAsync(path).GetAwaiter().GetResult();
        Expect(Store.Settings.FastFlags["DFIntTaskSchedulerTargetFps"] == "120" && Store.Settings.PinnedGames.Single().PlaceId == 7 && Store.Settings.Accent == AccentColor.Rose, "não voltou");
        Expect(Store.Settings.Channel == "zcanary" && Store.Settings.Integrations.Single().Path == @"C:\meu.exe", "mexeu no que é deste PC");
        Expect(File.ReadAllText(sound) == "um" && result.Mods >= 1 && File.Exists(Backup.BeforeRestore), "mods ou cópia de segurança");

        string up = string.Concat(Enumerable.Repeat(".", 2)) + "/";
        using (var zip = System.IO.Compression.ZipFile.Open(evil, System.IO.Compression.ZipArchiveMode.Create))
        {
            void Put(string name, string text) { using var w = new StreamWriter(zip.CreateEntry(name).Open()); w.Write(text); }
            Put(Backup.SettingsEntry, "{\"Integrations\":[{\"Name\":\"x\",\"Path\":\"C:/mau.exe\"}],\"Optimizer\":{\"BackgroundApps\":[{\"Name\":\"x\",\"Path\":\"C:/mau.exe\"}]},\"CustomIcon\":\"C:/mau.ico\",\"FastFlags\":{\"Lixo\":\"1\",\"FFlagBom\":\"True\"},\"Desconhecida\":1}");
            Put("mods/" + up + up + "fora.txt", "x");
            Put("mods/content/x.DLL", "x");
            Put("mods/content/y.exe.", "x");
            Put("mods\\content\\ok.png", "x");
            Put("mods/a.txt:oculto", "x");
        }
        var bad = Backup.RestoreAsync(evil).GetAwaiter().GetResult();
        Expect(bad.Mods == 1 && bad.SkippedMods == 4, $"mods: {bad}");
        Expect(!JsonSerializer.Serialize(Store.Settings).Contains("mau") && bad.SkippedFlags == 1 && Store.Settings.FastFlags.Count == 1, "aceitou programa ou flag inválida");
        Expect(Directory.EnumerateFiles(sandbox, "fora.txt", SearchOption.AllDirectories).Any() == false, "escreveu fora da pasta");

        string before = File.ReadAllText(Paths.SettingsFile);
        foreach (string junk in new[] { "não é zip", "" })
        {
            File.WriteAllText(evil, junk);
            bool refused = false;
            try { Backup.RestoreAsync(evil).GetAwaiter().GetResult(); }
            catch (InvalidDataException) { refused = true; }
            Expect(refused, "aceitou lixo");
        }
        Expect(File.ReadAllText(Paths.SettingsFile) == before, "um arquivo ruim mudou as configurações");
    }
    finally
    {
        foreach (string file in new[] { sound, Path.Combine(mods, "dxgi.dll"), Path.Combine(mods, "content", "ok.png") })
            if (File.Exists(file))
                File.Delete(file);
        File.WriteAllText(Paths.SettingsFile, saved);
        Store.Load();
    }
});

// ================= Ferramentas =================

Check("T1", "queda de conexão: lê o código, avisa uma vez, e sair de propósito não é queda", () =>
{
    const string At = "2026-12-28T20:03:59.049Z,350.04,1b98,7 ";
    (ActivityParser Parser, List<(GameSession Session, int Code)> Drops) Play()
    {
        var parser = new ActivityParser();
        var drops = new List<(GameSession, int)>();
        parser.Dropped += (s, code) => drops.Add((s, code));
        parser.Feed(At + $"[FLog::Output] ! Joining game '{Job}' place 42 at 10.0.0.1");
        parser.Feed(At + "[FLog::Network] serverId: 128.116.86.9|1234");
        return (parser, drops);
    }
    foreach (string line in new[] { "Disconnect reason received: 277", "Sending disconnect with reason: 277", "Disconnection Notification. Reason: 277", "Connection lost: timed out" })
    {
        var (parser, drops) = Play();
        parser.Feed(At + "[FLog::Network] " + line);
        parser.Feed(At + "[FLog::Network] Connection lost: again");
        parser.Feed(At + "[FLog::Network] Time to disconnect replication data: 1");
        parser.Feed(At + "[FLog::Network] Disconnect reason received: 277");
        Expect(drops.Count == 1 && drops[0].Code == 277 && drops[0].Session.PlaceId == 42 && drops[0].Session.JobId == Job, $"'{line}': {drops.Count} avisos");
    }
    var (after, late) = Play();
    after.Feed(At + "[FLog::Network] Time to disconnect replication data: 1");
    after.Feed(At + "[FLog::Network] Disconnect reason received: 267");
    Expect(late.Count == 1 && late[0].Code == 267, "o motivo que vem depois da saída se perdeu");

    // Left on purpose, the text of a game's own print, and lines before any game.
    var (left, none) = Play();
    left.Feed(At + "[FLog::Output] Disconnect reason received: 277");
    left.Feed(At + "[FLog::Output] [FLog::Network] Connection lost: mentira do jogo");
    left.Feed(At + "[FLog::Network] Sending disconnect with reason: 285");
    left.Feed(At + "[FLog::Network] Connection lost: socket fechado ao sair");
    var fresh = new ActivityParser();
    fresh.Dropped += (_, _) => none.Add(default);
    fresh.Feed(At + "[FLog::Network] Disconnect reason received: 277");
    var (quit, quiet) = Play();
    quit.Feed(At + "[FLog::SingleSurfaceApp] leaveUGCGameInternal");
    quit.Feed(At + "[FLog::Network] Connection lost: fim");
    quit.Feed(At + "[FLog::Network] Disconnect reason received: 99999999999");
    Expect(none.Count == 0 && quiet.Count == 0, $"avisou de queda sem queda: {none.Count + quiet.Count}");
});

Check("T2", "códigos de queda: só oferece voltar quando foi a conexão", () =>
{
    foreach (int code in new[] { 266, 277, 278, 279 })
        Expect(Disconnects.Explain(code).CanReturn, $"{code} não oferece voltar");
    foreach (int code in new[] { 264, 267, 268, 271, 273, 274, 275, 280, 288, 291, 600, 12345 })
        Expect(!Disconnects.Explain(code).CanReturn, $"{code} oferece voltar");
    for (int code = 0; code < 1100; code++)
        Expect(Disconnects.IsNormal(code) || Disconnects.Explain(code) is { Title.Length: > 0 } r && r.Body.Contains(code.ToString()), $"{code} sem explicação");
});

Check("T3", "internet ou Roblox: cada situação tem a resposta certa", () =>
{
    PingResult Good(double ms) => PingResult.From(12, Enumerable.Repeat(ms, 12).ToList());
    PingResult Bad(double ms) => PingResult.From(12, Enumerable.Repeat(ms, 8).ToList());
    var none = new PingResult(12, 0, 0, 0, 0);
    var ok = new RobloxStatusReport(true, "Operational", Array.Empty<string>());
    var down = new RobloxStatusReport(false, "Partial", new[] { "Website: outage" });
    void Is(ConnectionVerdict expected, ConnectionReport r)
    {
        Expect(r.Verdict == expected, $"esperava {expected}, deu {r.Verdict}");
        Expect(r.Explain() is { Title.Length: > 0, Advice.Length: > 0 }, "sem texto");
    }
    Is(ConnectionVerdict.NoNetwork, new(false, null, PingResult.None, false, PingResult.None, false, null));
    Is(ConnectionVerdict.HomeNetwork, new(true, null, none, false, PingResult.None, false, null));
    Is(ConnectionVerdict.Internet, new(true, Good(2), none, false, PingResult.None, false, null));
    Is(ConnectionVerdict.HomeUnstable, new(true, Bad(2), Bad(20), true, Good(40), true, ok));
    Is(ConnectionVerdict.InternetUnstable, new(true, Good(2), Bad(20), true, Bad(40), true, down));
    Is(ConnectionVerdict.Roblox, new(true, Good(2), Good(20), true, none, false, down));
    Is(ConnectionVerdict.Roblox, new(true, Good(2), Good(20), true, none, false, null));
    Is(ConnectionVerdict.RobloxBlocked, new(true, Good(2), Good(20), true, none, false, ok));
    Is(ConnectionVerdict.RobloxReports, new(true, Good(2), Good(20), true, Good(40), true, down));
    Is(ConnectionVerdict.WayToRoblox, new(true, Good(2), Good(20), true, Bad(40), true, ok));
    Is(ConnectionVerdict.AllGood, new(true, null, Good(20), true, Good(40), true, ok));
    // On a cable, nothing about the Wi-Fi.
    foreach (var r in new ConnectionReport[] { new(true, null, none, false, PingResult.None, false, null), new(true, Bad(2), Bad(20), true, Good(40), true, ok) })
        Expect(!(r with { Wired = true }).Explain().Advice.Contains("Wi-Fi") && (r with { Wired = true }).Explain() != r.Explain(), "falou de Wi-Fi com cabo: " + (r with { Wired = true }).Explain().Advice);
    // Pings blocked, sites open; and no answer from the status page.
    Is(ConnectionVerdict.AllGood, new(true, null, none, true, none, true, null));
    // The router ignores some pings while the internet is clean: only then is it the Wi-Fi's word against nothing.
    Is(ConnectionVerdict.AllGood, new(true, PingResult.From(12, new double[] { 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2 }), Good(20), true, Good(40), true, ok));
});

Check("T4", "servidor longe: mede só endereços do Roblox e só avisa quando há o que ganhar", () =>
{
    Expect(RobloxRegion.EntranceFor("128.116.45.77")?.ToString() == "128.116.45.3", "entrada errada");
    foreach (string other in new[] { "10.0.0.1", "8.8.8.8", "", "abc", "::1" })
        Expect(RobloxRegion.EntranceFor(other) is null, $"mediria {other}");
    Expect(new ServerDistance(107, 33, "São Paulo").IsFar, "Miami não é longe de São Paulo");
    Expect(!new ServerDistance(42, 42, "São Paulo").IsFar && !new ServerDistance(120, 100, "Miami").IsFar && !new ServerDistance(85, 20, "x").IsFar, "avisou à toa");
    Expect(RobloxRegion.All.Select(r => r.Block).Distinct().Count() == RobloxRegion.All.Count, "região repetida");
});

Check("T5", "cronômetros: tocam na hora, uma vez, só no jogo certo", () =>
{
    var join = new DateTime(2026, 12, 28, 15, 2, 0, DateTimeKind.Local).ToUniversalTime();
    GameSession Session(long place, long? universe = null) => new(place, Job, "1.1.1.1", ServerKind.Public, universe, join);
    var shop = new GameTimer { PlaceId = 42, UniverseId = 7, Name = "Loja", Minutes = 5 };
    var clock = new GameTimer { PlaceId = 42, UniverseId = 7, Name = "Chefe", Minutes = 5, OnTheClock = true };
    var off = new GameTimer { PlaceId = 42, Name = "Desligado", Minutes = 1, On = false };
    var other = new GameTimer { PlaceId = 99, Name = "Outro jogo", Minutes = 1 };
    var timers = new[] { shop, clock, off, other };
    var tick = new TimerClock();
    var rung = new List<string>();
    // Fifteen minutes, looked at every two seconds, in another place of the same game.
    for (int s = 0; s <= 900; s += 2)
        foreach (var t in tick.Due(timers, new[] { Session(43, 7) }, join.AddSeconds(s)))
            rung.Add($"{t.Name}@{s / 60}");
    Expect(string.Join(" ", rung) == "Chefe@3 Loja@5 Chefe@8 Loja@10 Chefe@13 Loja@15", $"tocou: {string.Join(" ", rung)}");
    Expect(tick.Due(timers, new[] { Session(43, 7) }, join.AddHours(3)).Count == 2, "o PC dormiu: devia tocar uma vez cada");
    Expect(tick.Due(timers, Array.Empty<GameSession>(), join.AddHours(4)).Count == 0, "tocou sem jogo");
    Expect(tick.Due(timers, new[] { Session(42) }, join.AddHours(5)).Count == 0, "tocou assim que entrou");
    // Past midnight, and what the page says comes next.
    var night = new DateTime(2026, 12, 28, 23, 59, 58, DateTimeKind.Local);
    var late = new TimerClock();
    late.Due(new[] { clock }, new[] { Session(42) }, night.ToUniversalTime());
    Expect(late.Due(new[] { clock }, new[] { Session(42) }, night.AddSeconds(4).ToUniversalTime()).Count == 1, "perdeu a meia-noite");
    Expect(TimerClock.NextOnTheClock(5, new DateTime(2026, 12, 28, 15, 2, 0, DateTimeKind.Local)) is { Hour: 15, Minute: 5 }, "próximo às 15:05");
    Expect(TimerClock.NextOnTheClock(7, night) is { Hour: 0, Minute: 0, Day: 29 }, "recomeça à meia-noite");
});

Check("T6", "Tools.json: estragado, com nulos e mudado por dois lados ao mesmo tempo", () =>
{
    try
    {
        var odd = Tools.Parse("{\"Timers\":[null,{\"PlaceId\":5,\"Minutes\":0},{\"PlaceId\":5,\"Minutes\":3,\"Name\":null,\"Game\":null}],\"Notes\":null,\"Novo\":1}");
        Expect(odd.Timers.Count == 1 && odd.Timers[0] is { Name: "", Game: "Place 5" } && odd.Notes.Count == 0 && odd.ExplainDrops, "não limpou o arquivo");
        File.WriteAllText(Tools.FilePath, "{estragado");
        Expect(Tools.Current.Timers.Count == 0, "não abriu com arquivo estragado");
        Expect(Tools.Update(d => d.TimerSound = false) && File.ReadAllText(Tools.FilePath + ".corrupt") == "{estragado", "não guardou o original");
        Parallel.For(0, 40, i => Expect(Tools.Update(d => d.Timers.Add(new GameTimer { PlaceId = i + 1, Name = $"t{i}" })), "não salvou"));
        Expect(Tools.Current.Timers.Count == 40 && !Tools.Current.TimerSound, $"sobraram {Tools.Current.Timers.Count} de 40");
        Expect(Tools.NeedsWatcher, "ninguém tocaria os cronômetros");

        GameNotes.Write(42, "\r\n  código: ABC\r\nmais");
        Expect(GameNotes.FirstLine(42) == "código: ABC" && GameNotes.Read(42).Text.EndsWith("mais") && GameNotes.Read(43).Text == "" && GameNotes.FirstLine(43) == "", "notas");
        GameNotes.Delete(42);
        Expect(GameNotes.Read(42).Text == "" && !Directory.EnumerateFiles(GameNotes.Folder).Any(), "sobrou arquivo de nota");
    }
    finally { File.Delete(Tools.FilePath); File.Delete(Tools.FilePath + ".corrupt"); }
});


Check("T7", "partida de mentira do começo ao fim: abre a nota, explica a queda e oferece voltar", () =>
{
    // It takes the place of a watcher that is running, so never next to a real game.
    if (ActivityWatcher.IsRunning || MultiInstance.RunningPlayers() > 0)
        return;
    string folder = Path.Combine(sandbox, "falso"), logs = Path.Combine(sandbox, "falso-logs");
    string? before = Environment.GetEnvironmentVariable("BLOXCODE_ROBLOX_LOGS");
    Environment.SetEnvironmentVariable("BLOXCODE_ROBLOX_LOGS", logs);
    Directory.CreateDirectory(folder);
    Directory.CreateDirectory(logs);
    string player = Path.Combine(folder, "RobloxPlayerBeta.exe"), log = Path.Combine(logs, "0.0_20261228T200000Z_Player_AAAA_last.log");
    File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), player);
    Tools.Update(d => d.Notes.Add(new GameNote { PlaceId = 42, Game = "Jogo", OpenOnJoin = true }));
    var notices = new System.Collections.Concurrent.ConcurrentQueue<Notice>();
    var notes = new System.Collections.Concurrent.ConcurrentQueue<GameNote>();
    using var roblox = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(player, "-n 60 127.0.0.1") { CreateNoWindow = true, RedirectStandardOutput = true })!;
    try
    {
        File.WriteAllText(log, "inicio\n");
        var watch = ActivityWatcher.RunAsync(new HttpClient { Timeout = TimeSpan.FromSeconds(3) }, DateTime.UtcNow, notices.Enqueue, notes.Enqueue);
        void Say(string line) => File.AppendAllText(log, "2026-12-28T20:03:59.049Z,350.04,1b98,7 " + line + "\n");
        bool Until(Func<bool> done, int seconds)
        {
            for (var t = System.Diagnostics.Stopwatch.StartNew(); t.Elapsed.TotalSeconds < seconds; Thread.Sleep(100))
                if (done()) return true;
            return false;
        }
        Thread.Sleep(2500);
        Say($"[FLog::Output] ! Joining game '{Job}' place 42 at 10.0.0.1");
        Say("[FLog::Network] serverId: 10.0.0.1|1234");
        Expect(Until(() => notes.Any(n => n.PlaceId == 42), 8), "a nota não abriu");
        Say("[FLog::Network] Disconnect reason received: 277");
        Say("[FLog::Network] Time to disconnect replication data: 1");
        Expect(Until(() => notices.Any(n => n is { Run: not null } && n.Body.Contains("277")), 8), $"sem aviso de queda: {string.Join(" / ", notices.Select(n => n.Title))}");
        roblox.Kill();
        Expect(watch.Wait(TimeSpan.FromSeconds(12)), "não parou quando o Roblox fechou");
    }
    finally
    {
        if (!roblox.HasExited)
            roblox.Kill();
        Environment.SetEnvironmentVariable("BLOXCODE_ROBLOX_LOGS", before);
        File.Delete(Tools.FilePath);
    }
});

Check("T8", "meus jogos mudaram: a primeira vez é o ponto de partida, depois avisa uma vez", () =>
{
    var watched = new List<WatchedGame> { new() { PlaceId = 1, Game = "[🎃] Um" }, new() { PlaceId = 2, Game = "Dois" }, new() { PlaceId = 3, Game = "Sem resposta" } };
    var universes = new Dictionary<long, long> { [1] = 10, [2] = 20 };
    Dictionary<long, DateTime> Reply(string one, string two) => GameWatch.Parse($"{{\"data\":[{{\"id\":10,\"updated\":\"{one}\"}},{{\"id\":20,\"updated\":\"{two}\"}},null,{{\"id\":30}}]}}");
    Expect(GameWatch.Apply(watched, universes, Reply("2026-12-01T10:00:00.5Z", "2026-12-01T10:00:00Z")).Count == 0, "avisou no primeiro dia");
    var fresh = GameWatch.Apply(watched, universes, Reply("2026-12-02T10:00:00Z", "2026-12-01T10:00:00Z"));
    Expect(fresh.Count == 1 && fresh[0].PlaceId == 1 && fresh[0].UniverseId == 10, $"avisou {fresh.Count}");
    Expect(GameWatch.Describe(fresh).Title.Contains("Um") && !GameWatch.Describe(fresh).Title.Contains("🎃"), GameWatch.Describe(fresh).Title);
    Expect(GameWatch.Apply(watched, universes, Reply("2026-12-02T10:00:00Z", "2026-12-01T10:00:00Z")).Count == 0, "avisou de novo");
    Expect(watched[2].Updated is null && GameWatch.Parse("{}").Count == 0, "inventou uma data");

    // Checked an hour ago or less: waits. Checked "tomorrow", because the clock was wrong: asks again.
    var asked = new Asked();
    using var http = new System.Net.Http.HttpClient(asked);
    foreach (var (hours, times) in new[] { (-0.1, 0), (48.0, 1), (-48.0, 2) })
    {
        Tools.Update(d => (d.Watched, d.WatchedCheckedAt) = (new() { new() { PlaceId = 1, UniverseId = 10, Game = "Um" } }, DateTime.UtcNow.AddHours(hours)));
        GameWatch.CheckAsync(http, now: false, CancellationToken.None).GetAwaiter().GetResult();
        Expect(asked.Times == times, $"conferido há {-hours} h: perguntou {asked.Times} vez(es), esperava {times}");
    }
    File.Delete(Tools.FilePath);
});

Check("T9", "barrinha, som do Roblox e tom de teste", () =>
{
    var game = (Left: 100, Top: 50, Right: 1100, Bottom: 850);
    Expect(PlayBar.Place(game, 200, 30, BarCorner.TopLeft) == (110, 60) && PlayBar.Place(game, 200, 30, BarCorner.BottomRight) == (890, 810), "canto errado");
    var all = new BarOptions();
    var now = new DateTime(2026, 12, 28, 9, 5, 0);
    Expect(string.Join("|", PlayBar.Texts(all, now, TimeSpan.FromMinutes(65), 34, 61, (82, false))).StartsWith("09:05|1h 05m|CPU 34%|RAM 61%|"), string.Join("|", PlayBar.Texts(all, now, TimeSpan.FromMinutes(65), 34, 61, (82, false))));
    Expect(PlayBar.Texts(all, now, null, 1, 2, null).Count == 3, "mostrou bateria ou tempo que não existe");
    var pc = new PcNow();
    Thread.Sleep(200);
    Expect(pc.Cpu() is >= 0 and <= 100 && PcNow.Memory() is > 0 and <= 100, "números do PC");

    const string At = "2026-12-28T20:03:59.049Z,350.04,1b98,7 ";
    var (mic, speakers) = Audio.RobloxDevices(new[]
    {
        At + "[FLog::Audio] InputDevice 0: Microfone (Realtek High Definition Audio)([7c7eea97-60a9])", At + "[FLog::Audio] OutputDevice 0: Alto-falantes (Realtek High Definition Audio) [HDAUDIO] 48000/8",
        At + "[FLog::Output] [FLog::Audio] InputDevice 0: mentira([x])",
    });
    Expect(mic == "Microfone (Realtek High Definition Audio)" && speakers == "Alto-falantes (Realtek High Definition Audio)", $"{mic} / {speakers}");
    byte[] tone = Audio.LeftRightTone();
    Expect(BitConverter.ToInt32(tone, 4) == tone.Length - 8 && BitConverter.ToInt32(tone, 40) == tone.Length - 44, "WAV com tamanho errado");
    Expect(!Audio.SetVolume(Array.Empty<int>(), 0.5f) && Audio.Volume(new[] { -5 }) is null, "mexeu no som de outro programa");
    Expect(FixedWindows.List().All(w => w.Pid != Environment.ProcessId) && !FixedWindows.Fix(new FixedWindow { Handle = 1, Pid = 1 }), "janela que não existe");
    Expect(Tools.Parse("{\"Bar\":{\"Corner\":\"Meio\"},\"RobloxVolume\":900}") is { RobloxVolume: 100, Bar.Corner: BarCorner.TopLeft }, "opções estranhas");
});

Check("T13", "ferramentas que não dependem do registro do Roblox, e bloco com algo escrito", () =>
{
    foreach (var (change, works) in new (Action<ToolsData>, bool)[] { (d => d.Bar.On = true, true), (d => d.RobloxVolume = 40, true), (d => d.MuteInBackground = true, true), (d => d.ExplainDrops = true, false) })
    {
        File.Delete(Tools.FilePath);
        Tools.Update(change);
        Expect(Tools.WorksWithoutLog == works && Tools.NeedsWatcher, "opção errada");
    }
    File.Delete(Tools.FilePath);
    Expect(!GameNotes.HasText(987), "bloco que não existe");
    GameNotes.Write(987, "\n\n  \nalgo");
    Expect(GameNotes.HasText(987), "não viu o que está escrito");
    GameNotes.Delete(987);
});

Check("T12", "-several vale só para esta abertura e não muda a configuração", () =>
{
    Expect(LaunchSettings.Parse(new[] { "roblox-player:1+launchmode:play", "-several" }).Several && !LaunchSettings.Parse(new[] { "roblox-player:1+launchmode:play" }).Several, "não leu a opção");
    bool saved = Store.Settings.MultiInstance;
    Store.Settings.MultiInstance = false;
    try
    {
        Expect(!MultiInstance.IsWanted, "ligado sem pedir");
        MultiInstance.ThisLaunch = true;
        Expect(MultiInstance.IsWanted && !Store.Settings.MultiInstance, "não ligou, ou mudou a configuração");
    }
    finally { MultiInstance.ThisLaunch = false; Store.Settings.MultiInstance = saved; }
});

Check("T11", "programas à parte: baixa do GitHub só o arquivo certo, instala e não repete", () =>
{
    // The pretend program: this very test, asked to act as an installer.
    byte[] program = File.ReadAllBytes(Path.Combine(Environment.SystemDirectory, "where.exe"));
    string sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(program)), digest = "sha256:" + sha;
    bool published = false;
    var blox = Companion.All.Single(c => c.Id == "BloxContas");
    Expect(blox.Warning is { } w && w.Contains("ban") && Companion.All.Single(c => c.Id == "BloxTurbo").Warning is null, "o aviso de banimento");
    Expect(blox.Executable.StartsWith(sandbox, StringComparison.OrdinalIgnoreCase) && !blox.IsInstalled, "fora da pasta de teste");
    using var listener = new System.Net.HttpListener();
    int port = Random.Shared.Next(20000, 60000);
    listener.Prefixes.Add($"http://127.0.0.1:{port}/");
    listener.Start();
    _ = Task.Run(async () =>
    {
        while (true)
        {
            System.Net.HttpListenerContext c;
            try { c = await listener.GetContextAsync(); } catch { return; }
            string path = c.Request.Url!.AbsolutePath;
            byte[] body = Array.Empty<byte>();
            if (!published) c.Response.StatusCode = 404;
            else if (path.EndsWith("/blox-contas/releases/latest")) { c.Response.StatusCode = 302; c.Response.RedirectLocation = "/singularityscripts-collab/blox-contas/releases/tag/v1.0.0"; }
            else if (path.EndsWith("/tags/v1.0.0")) body = System.Text.Encoding.UTF8.GetBytes("{\"tag_name\":\"v1.0.0\",\"draft\":false,\"prerelease\":false,\"assets\":[{\"name\":\"BloxContas.exe\",\"state\":\"uploaded\",\"size\":" + program.Length + ",\"digest\":\"" + digest + "\"}]}");
            else if (path.EndsWith("/BloxContas.exe")) body = program;
            c.Response.ContentLength64 = body.Length;
            try { if (c.Request.HttpMethod != "HEAD") await c.Response.OutputStream.WriteAsync(body); c.Response.Close(); } catch { }
        }
    });
    using var http = new System.Net.Http.HttpClient();
    string Try() { try { blox.InstallAsync(http, new Progress<int>(), CancellationToken.None).GetAwaiter().GetResult(); return ""; } catch (Exception ex) { return Companion.Explain(ex); } }
    Environment.SetEnvironmentVariable("BLOXCODE_UPDATE_SERVER", $"http://127.0.0.1:{port}");
    try
    {
        L.Use(AppLanguage.English);
        Expect(Try() == "It isn't out yet. Try again another day.", "sem release: " + Try());
        published = true;
        digest = "sha256:" + new string('0', 64);
        Expect(Try().Contains("thrown away") && !blox.IsInstalled, "aceitou outro arquivo");
        digest = "sha256:" + sha;
        // where.exe runs and installs nothing: that has to be said, not taken as done.
        Expect(Try() == "It was downloaded but didn't install. Try again.", "disse que instalou");
        Expect(Directory.GetFiles(Updater.UpdatesFolder, "BloxContas*").Length == 0, "deixou o arquivo baixado");
        Directory.CreateDirectory(Path.GetDirectoryName(blox.Executable)!);
        File.WriteAllBytes(blox.Executable, program);
        Expect(blox.IsInstalled && blox.Open(), "não abre");
    }
    finally
    {
        Environment.SetEnvironmentVariable("BLOXCODE_UPDATE_SERVER", null);
        listener.Close();
    }
});

// ================= Varredura de dezembro =================

Check("W1", "um antivírus segurando os arquivos por um instante não apaga configurações, histórico nem ferramentas", () =>
{
    Store.Load();
    Store.Settings.PinnedGames.Clear();
    Store.Settings.BreakReminderMinutes = 45;
    Store.SaveSettings();
    Tools.Update(d => d.MuteInBackground = true);
    foreach (string file in new[] { Paths.SettingsFile, Tools.FilePath })
    {
        var held = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var letGo = Task.Run(async () => { await Task.Delay(350); held.Dispose(); });
        if (file == Paths.SettingsFile)
        {
            Store.Load();
            Expect(Store.Settings.BreakReminderMinutes == 45, "as configurações voltaram ao padrão");
        }
        else
        {
            Expect(Tools.Update(d => d.TimerSound = !d.TimerSound), "a mudança não foi salva");
            Expect(Tools.Current.MuteInBackground, "o resto das ferramentas se perdeu");
        }
        letGo.Wait();
    }

    // Held for longer than it waits: what was in it is kept before anything is written over it.
    using (new FileStream(Paths.SettingsFile, FileMode.Open, FileAccess.Read, FileShare.None))
    {
        Store.Load();
        Store.Settings.BreakReminderMinutes = 30;
        Store.SaveSettings();
    }
    Expect(File.ReadAllText(Paths.SettingsFile).Contains("45"), "o arquivo que não pôde ser lido foi trocado pelo padrão");
    Store.SaveSettings();
    Expect(File.ReadAllText(Paths.SettingsFile + ".corrupt").Contains("45"), "não ficou cópia do arquivo que não pôde ser lido");
    File.Delete(Paths.SettingsFile + ".corrupt");
    Tools.Update(d => d.MuteInBackground = false);
    Store.Settings.BreakReminderMinutes = 0;
    Store.SaveSettings();
});

Check("W2", "State.json ocupado: o que outro Blox Code salvou não é apagado", () =>
{
    Store.Load();
    var disk = JsonNode.Parse(File.Exists(Paths.StateFile) ? File.ReadAllText(Paths.StateFile) : "{}")!;
    disk["ForceReinstall"] = true;
    File.WriteAllText(Paths.StateFile, disk.ToJsonString());
    bool shown = Store.State.ImportOffered;
    Store.State.ImportOffered = !shown;
    using (new FileStream(Paths.StateFile, FileMode.Open, FileAccess.Read, FileShare.Delete))
        Store.SaveState();
    Expect(JsonNode.Parse(File.ReadAllText(Paths.StateFile))!["ForceReinstall"]!.GetValue<bool>(), "a mudança do outro foi apagada");
    Store.SaveState();
    Expect(Store.State.ForceReinstall && OnDisk().ImportOffered == !shown, "a mudança deste não foi salva depois");
    Store.State.ForceReinstall = false;
    Store.State.ImportOffered = shown;
    Store.SaveState();
});

Check("W3", "trocar de página sem mudar nada não grava as configurações de novo", () =>
{
    Store.SaveSettings();
    var old = DateTime.UtcNow.AddHours(-1);
    File.SetLastWriteTimeUtc(Paths.SettingsFile, old);
    Store.Load();
    Store.SaveSettings();
    Expect(Math.Abs((File.GetLastWriteTimeUtc(Paths.SettingsFile) - old).TotalSeconds) < 2, "gravou sem precisar");
    Store.Settings.BreakReminderMinutes = 60;
    Store.SaveSettings();
    Expect(File.ReadAllText(Paths.SettingsFile).Contains("60"), "a mudança não foi gravada");
    File.Delete(Paths.SettingsFile);
    Store.SaveSettings();
    Expect(File.Exists(Paths.SettingsFile), "o arquivo apagado não voltou");
    Store.Settings.BreakReminderMinutes = 0;
    Store.SaveSettings();
});

Check("W4", "reparo do Roblox interrompido no meio não passa por instalado na próxima abertura", () =>
{
    Store.Load();
    const string guid = "version-00000000000000aa";
    string dir = Path.Combine(Paths.Versions, guid);
    Directory.CreateDirectory(dir);
    File.WriteAllText(Path.Combine(dir, "RobloxPlayerBeta.exe"), "x");
    var (before, reinstall) = (Store.State.VersionGuid, Store.State.ForceReinstall);
    Store.State.VersionGuid = guid;
    Store.SaveState();
    var install = typeof(Bootstrapper).GetMethod("InstallVersion", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
    using var cancel = new CancellationTokenSource();
    // The list of packages arrives; the person cancels as the first package starts.
    using var http = new HttpClient(new Answers(request =>
    {
        if (request.RequestUri!.AbsolutePath.EndsWith("rbxPkgManifest.txt", StringComparison.Ordinal))
            return new HttpResponseMessage { Content = new StringContent("v0\nRobloxApp.zip\n0123456789abcdef0123456789abcdef\n1000\n2000\n") };
        cancel.Cancel();
        throw new OperationCanceledException(cancel.Token);
    }));
    try
    {
        var boot = new Bootstrapper(http, LaunchSettings.ForPlayer(), new Progress<BootstrapProgress>());
        try { ((Task)install.Invoke(boot, new object[] { guid, dir, cancel.Token })!).GetAwaiter().GetResult(); } catch (OperationCanceledException) { }
        Expect(!File.Exists(Path.Combine(dir, "RobloxPlayerBeta.exe")), "a pasta devia ter sido limpa para o reparo");
        Expect(OnDisk().VersionGuid is null, "a versão pela metade continua marcada como instalada");
    }
    finally { Store.State.VersionGuid = before; Store.State.ForceReinstall = reinstall; Store.SaveState(); }
});

Check("W5", "disco cheio ao atualizar o Blox Code: a cópia instalada continua inteira", () =>
{
    string installed = Path.Combine(sandbox, "W5", "BloxCode.exe"), update = Path.Combine(sandbox, "W5", "novo.exe");
    Directory.CreateDirectory(Path.GetDirectoryName(installed)!);
    File.WriteAllText(installed, "a versão que funciona");
    File.WriteAllText(update, "a versão nova");
    // The copy that fails halfway: here, someone else holds the part of the file it can't read.
    using (var held = new FileStream(update, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
    {
        held.Lock(5, 5);
        bool failed = false;
        try { Paths.InstallExecutable(update, installed); } catch (IOException) { failed = true; }
        Expect(failed, "a cópia devia ter falhado");
        held.Unlock(5, 5);
    }
    Expect(File.ReadAllText(installed) == "a versão que funciona", "sobrou: '" + (File.Exists(installed) ? File.ReadAllText(installed) : "nada") + "'");
    Expect(Directory.GetFiles(Path.GetDirectoryName(installed)!).Length == 2, "deixou restos da cópia");
    Paths.InstallExecutable(update, installed);
    Expect(File.ReadAllText(installed) == "a versão nova", "não atualizou depois");
});

Check("W6", "mod com o atributo \"somente leitura\" pode ser trocado, tirado, e a versão do Roblox apagada", () =>
{
    string mods = Path.Combine(sandbox, "W6", "mods"), font = Path.Combine(sandbox, "W6", "fonte.ttf");
    Directory.CreateDirectory(mods);
    File.WriteAllText(font, "fonte");
    File.SetAttributes(font, FileAttributes.ReadOnly);
    ModCatalog.Apply(ModCatalog.Font, font, mods);
    ModCatalog.Apply(ModCatalog.Font, font, mods);
    ModCatalog.Reset(ModCatalog.Font, mods);
    Expect(!Directory.EnumerateFiles(mods, "*", SearchOption.AllDirectories).Any(), "a fonte ficou");

    // One dropped in the folder by hand, applied to the installed Roblox and then taken out.
    string dir = Path.Combine(Paths.Versions, "version-00000000000000bb"), mod = Path.Combine(Paths.Modifications, "content", "w6.txt");
    foreach (string file in new[] { mod, Path.Combine(dir, "content", "w6.txt") })
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
    File.WriteAllText(Path.Combine(dir, "content", "w6.txt"), "original");
    File.WriteAllText(mod, "mod");
    File.SetAttributes(mod, FileAttributes.ReadOnly);
    var apply = typeof(Bootstrapper).GetMethod("ApplyModifications", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    apply.Invoke(null, new object[] { dir });
    Expect(File.ReadAllText(Path.Combine(dir, "content", "w6.txt")) == "mod", "não aplicou");
    File.SetAttributes(mod, FileAttributes.Normal);
    File.Delete(mod);
    apply.Invoke(null, new object[] { dir });
    Expect(File.ReadAllText(Path.Combine(dir, "content", "w6.txt")) == "original", "o mod não saiu do Roblox");
    File.SetAttributes(Path.Combine(dir, "content", "w6.txt"), FileAttributes.ReadOnly);
    typeof(Bootstrapper).GetMethod("CleanupOldVersions", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
        .Invoke(null, new object?[] { new string?[] { "version-1111111111111111" } });
    Expect(!Directory.Exists(dir), "a versão antiga ficou pela metade");
    Store.State.ModManifest.Clear();
});

Check("W7", "\"Liberar espaço\" não mexe no Roblox que outro Blox Code está instalando", () =>
{
    string dir = Path.Combine(Paths.Versions, "version-00000000000000cc"), package = Path.Combine(Paths.Downloads, "cccccccccccccccccccccccccccccccc");
    Directory.CreateDirectory(dir);
    Directory.CreateDirectory(Paths.Downloads);
    File.WriteAllText(Path.Combine(dir, "a.txt"), "x");
    File.WriteAllText(package, "x");
    using (var gate = new LaunchGate(LaunchGate.Launch, CancellationToken.None))
    {
        gate.Entered.Wait(2000);
        DiskCleanup.Run();
        Expect(File.Exists(Path.Combine(dir, "a.txt")) && File.Exists(package), "apagou o que estava sendo instalado");
    }
    for (int i = 0; i < 50 && LaunchGate.IsTaken(LaunchGate.Launch); i++) Thread.Sleep(50);
    DiskCleanup.Run();
    Expect(!Directory.Exists(dir) && !File.Exists(package), "não limpou depois");
});

Check("W8", "um link com aspas não consegue desinstalar o Blox Code", () =>
{
    // What Windows makes of: BloxCode.exe -player "roblox-player:1" -uninstall -quiet
    foreach (var args in new[] { new[] { "-player", "roblox-player:1", "-uninstall", "-quiet" }, new[] { "roblox://x", "/uninstall" }, new[] { "-player", "roblox-player:1", "-upgrade" } })
    {
        var s = LaunchSettings.Parse(args);
        Expect(s.Mode == LaunchMode.Player && !s.Upgrade, string.Join(' ', args) + " virou " + s.Mode);
    }
    Expect(LaunchSettings.Parse(new[] { "-uninstall", "-quiet" }) is { Mode: LaunchMode.Uninstall, Quiet: true }, "a desinstalação de verdade parou");
    Expect(LaunchSettings.Parse(new[] { "-player", "roblox-player:1", "-several" }).Several, "o -several do Blox Contas parou");
});

Check("W9", "uma linha do registro do Roblox lida pela metade espera o resto", () =>
{
    string dir = Path.Combine(sandbox, "W9");
    Directory.CreateDirectory(dir);
    string log = Path.Combine(dir, "0.700_20261228T200000Z_Player_W9_last.log");
    string join = Line($"[FLog::Output] ! Joining game '{Job}' place 77 at 10.0.0.1"), rest = Line("[FLog::Network] serverId: 128.116.1.1|53260");
    using var writer = new StreamWriter(new FileStream(log, FileMode.Create, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
    var parser = new ActivityParser();
    using var stop = new CancellationTokenSource();
    var lines = new List<string>();
    writer.Write("primeira\r\n" + join[..70]);
    var caughtUp = new ManualResetEventSlim();
    var task = RobloxLog.FollowAsync(log, l => { lock (lines) lines.Add(l); parser.Feed(l); }, () => true, DateTime.UtcNow, stop.Token, dir, () => caughtUp.Set(), followNewer: false);
    Expect(caughtUp.Wait(3000), "não terminou de ler");
    lock (lines) Expect(lines.Count == 1 && lines[0] == "primeira", "entregou a linha pela metade: " + string.Join(" / ", lines));
    writer.Write(join[70..] + "\r\n" + rest + "\n");
    for (int i = 0; i < 60 && parser.Current is null; i++) Thread.Sleep(50);
    stop.Cancel();
    try { task.Wait(2000); } catch (AggregateException) { }
    Expect(parser.Current is { PlaceId: 77 }, "não percebeu a entrada no jogo");
});

Check("W10", "Blox Code que começa a olhar no meio da partida sabe desde quando ela dura", () =>
{
    DateTime JoinedAt(DateTime stamp)
    {
        var parser = new ActivityParser();
        string at = stamp.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture) + ",1.0,1b98,6 ";
        parser.Feed(at + $"[FLog::Output] ! Joining game '{Job}' place 77 at 10.0.0.1");
        parser.Feed(at + "[FLog::Network] serverId: 128.116.1.1|53260");
        return parser.Current!.JoinedAt;
    }
    var now = DateTime.UtcNow;
    var joined = JoinedAt(now.AddMinutes(-40));
    Expect(Math.Abs((now - joined).TotalMinutes - 40) < 0.1 && joined.Kind == DateTimeKind.Utc, $"contou {(now - joined).TotalMinutes:0.0} minutos em vez de 40");
    Expect((JoinedAt(now.AddDays(-3)) - now).Duration() < TimeSpan.FromMinutes(1), "aceitou uma hora de dias atrás");
    Expect((JoinedAt(now.AddHours(2)) - now).Duration() < TimeSpan.FromMinutes(1), "aceitou uma hora no futuro");
});

Check("W11", "site que não responde não prende o histórico, e Cancelar continua cancelando", () =>
{
    var patience = RobloxGames.Patience;
    RobloxGames.Patience = TimeSpan.FromMilliseconds(300);
    try
    {
        using var http = new HttpClient(new Silence());
        var game = RobloxGames.GetAsync(http, 123456789, null, CancellationToken.None);
        var where = ServerLocation.GetAsync(http, "128.116.77.77", CancellationToken.None);
        Expect(Task.WhenAll(game, where).Wait(5000), "continuou esperando");
        Expect(game.Result is null && where.Result is null, "inventou uma resposta");
        RobloxGames.Patience = TimeSpan.FromSeconds(30);
        using var cancel = new CancellationTokenSource(100);
        bool cancelled = false;
        try { RobloxGames.GetAsync(http, 123456789, null, cancel.Token).GetAwaiter().GetResult(); } catch (OperationCanceledException) { cancelled = true; }
        Expect(cancelled, "o cancelamento virou outra coisa");
    }
    finally { RobloxGames.Patience = patience; }
});

Check("W12", "baixar a próxima versão do Roblox desiste quando a internet some", () =>
{
    Store.Load();
    var (version, stall) = (Store.State.VersionGuid, Prefetch.StallTimeout);
    Store.State.VersionGuid = "version-00000000000000aa";
    Prefetch.StallTimeout = TimeSpan.FromMilliseconds(300);
    try
    {
        using var http = new HttpClient(new Silence());
        var run = Prefetch.RunAsync(http, CancellationToken.None);
        Expect(Task.WhenAny(run, Task.Delay(15000)).Result == run && run.IsFaulted, "continuou esperando");
    }
    finally { Store.State.VersionGuid = version; Prefetch.StallTimeout = stall; }
});

Check("W13", "Discord diz quem fez o jogo na língua escolhida", () =>
{
    var session = new GameSession(1, Job, "1.2.3.4", ServerKind.Public, 1, DateTime.UtcNow);
    var game = new GameInfo(1, "Obby", "Fulano", null);
    L.Use(AppLanguage.Portuguese);
    string? state = ActivityWatcher.BuildActivity(session, game)["state"]?.GetValue<string>();
    L.Use(AppLanguage.English);
    Expect(state == "de Fulano", "veio " + state);
    Expect(ActivityWatcher.BuildActivity(session, game)["state"]?.GetValue<string>() == "by Fulano", "o inglês mudou");
});

Check("W14", "vários Robloxes com um nome de usuário que tem \"&\"", () =>
{
    string home = Path.Combine(sandbox, "Ana&Leo"), version = Path.Combine(home, "Versions", "v"), folder = Path.Combine(home, "Instances", "1");
    Directory.CreateDirectory(version);
    Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
    File.WriteAllText(Path.Combine(version, "RobloxPlayerBeta.exe"), "x");
    typeof(MultiInstance).GetMethod("EnsureJunction", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, new object[] { folder, version });
    Expect(File.Exists(Path.Combine(folder, "RobloxPlayerBeta.exe")), "a pasta da segunda janela não foi criada");
    Directory.Delete(folder);
});

Check("W15", "Discord: sem ele não espera, aberto no meio do jogo mostra, e o jogo novo vence o \"nada\" do anterior", () =>
{
    string real = DiscordRpc.PipeName;
    DiscordRpc.PipeName = "bughunt-discord-" + Guid.NewGuid().ToString("N")[..8] + "-";
    static JsonObject Game(string name) => new() { ["details"] = name };
    static async Task<(int Op, string Body)> ReadFrame(Stream pipe)
    {
        byte[] head = new byte[8];
        await pipe.ReadExactlyAsync(head);
        byte[] body = new byte[BitConverter.ToInt32(head, 4)];
        await pipe.ReadExactlyAsync(body);
        return (BitConverter.ToInt32(head), System.Text.Encoding.UTF8.GetString(body));
    }
    try
    {
        using var rpc = new DiscordRpc("1");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        rpc.SetActivityAsync(Game("Primeiro"), CancellationToken.None).GetAwaiter().GetResult();
        Expect(clock.ElapsedMilliseconds < 1000, $"esperou {clock.ElapsedMilliseconds} ms por um Discord fechado");
        Expect(!rpc.CanCatchUp, "achou um Discord que não existe");

        var frames = new List<string>();
        using var server = new System.IO.Pipes.NamedPipeServerStream(DiscordRpc.PipeName + "0", System.IO.Pipes.PipeDirection.InOut, 1, System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous);
        Expect(rpc.CanCatchUp, "não percebeu o Discord que abriu");
        var serving = Task.Run(async () =>
        {
            await server.WaitForConnectionAsync();
            await ReadFrame(server);
            await Task.Delay(300);   // Discord thinks about it; meanwhile the player is already in the next game.
            byte[] ready = System.Text.Encoding.UTF8.GetBytes("{\"evt\":\"READY\",\"data\":{\"user\":{\"username\":\"fulano\"}}}");
            await server.WriteAsync(BitConverter.GetBytes(1).Concat(BitConverter.GetBytes(ready.Length)).Concat(ready).ToArray());
            while (true)
            {
                string body = (await ReadFrame(server)).Body;
                lock (frames) frames.Add(body);
            }
        });
        var left = rpc.SetActivityAsync(null, CancellationToken.None);
        var joined = rpc.SetActivityAsync(Game("Segundo"), CancellationToken.None);
        Expect(Task.WhenAll(left, joined).Wait(5000), "não terminou");
        Thread.Sleep(200);
        lock (frames) Expect(rpc.IsConnected && frames.Count > 0 && frames[^1].Contains("Segundo"), "o perfil ficou com: " + frames.LastOrDefault());
    }
    finally { DiscordRpc.PipeName = real; }
});

Check("W16", "tema de uma versão mais nova não apaga o resto das configurações", () =>
{
    Store.Load();
    foreach (string name in new[] { "Theme", "Accent", "LaunchTheme", "Language" })
    {
        File.WriteAllText(Paths.SettingsFile, "{\"" + name + "\": \"DoFuturo\", \"BreakReminderMinutes\": 45}");
        Store.Load();
        Expect(Store.Settings.BreakReminderMinutes == 45, $"um {name} desconhecido apagou tudo");
    }
    Store.Settings.Theme = AppTheme.Dark;
    Store.Settings.Accent = AccentColor.Rose;
    Store.Settings.BreakReminderMinutes = 0;
    Store.SaveSettings();
    Store.Load();
    Expect(Store.Settings is { Theme: AppTheme.Dark, Accent: AccentColor.Rose }, "o tema escolhido não voltou");
    Store.Settings.Theme = AppTheme.System;
    Store.Settings.Accent = AccentColor.Mint;
    Store.SaveSettings();
});

Check("W17", "lista de pacotes estragada vira um erro explicado, e nada além de um código vira nome de arquivo", () =>
{
    const string sum = "0123456789abcdef0123456789abcdef";
    Expect(PackageManifest.Parse($"v0\r\nRobloxApp.zip\r\n{sum}\r\n10\r\n20\r\n").Single() is { PackedSize: 10, Size: 20 }, "não leu a lista certa");
    foreach (string bad in new[] { $"{sum}\nmuito\n20", "../../../fora\n10\n20", $"{sum[1..]}\n10\n20", $"{sum}\n-1\n20" })
    {
        Exception? error = null;
        try { PackageManifest.Parse("v0\nRobloxApp.zip\n" + bad); } catch (Exception ex) { error = ex; }
        Expect(error is InvalidDataException, $"\"{bad.Split('\n')[0]}\": {error?.GetType().Name ?? "aceitou"}");
    }
});

Check("W18", "abrir outro Blox Code não apaga a atualização que um está baixando", () =>
{
    Directory.CreateDirectory(Updater.UpdatesFolder);
    string fresh = Path.Combine(Updater.UpdatesFolder, "BloxCode-nova.exe"), old = Path.Combine(Updater.UpdatesFolder, "BloxCode-velha.exe");
    File.WriteAllText(fresh, "x");
    File.WriteAllText(old, "x");
    File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddMinutes(-10));
    Updater.CleanupUpdatesFolder();
    Expect(File.Exists(fresh) && !File.Exists(old), "apagou a nova ou deixou a velha");
    File.Delete(fresh);
});

// ================= Varredura grande =================

// What another Blox Code writes to State.json while this one has its own copy in memory.
void AnotherSaves(string name, JsonNode? value)
{
    var disk = JsonNode.Parse(File.ReadAllText(Paths.StateFile))!;
    disk[name] = value;
    File.WriteAllText(Paths.StateFile, disk.ToJsonString());
}

Check("Y1", "quem esperou outro launch terminar encontra o Roblox pronto, e não instala de novo", () =>
{
    const string guid = "version-00000000000000d1";
    string dir = Path.Combine(Paths.Versions, guid);
    Store.Load();
    var pinned = Store.Settings.PinnedVersion;
    var before = Store.State.VersionGuid;
    Store.State.VersionGuid = null;
    Store.SaveState();
    Store.Settings.PinnedVersion = guid;
    int lists = 0;
    using var http = new HttpClient(new Answers(request =>
    {
        if (request.RequestUri!.AbsolutePath.EndsWith("rbxPkgManifest.txt", StringComparison.Ordinal))
            lists++;
        else if (request.RequestUri.AbsolutePath.EndsWith("versionStudio", StringComparison.Ordinal))
            return new HttpResponseMessage { Content = new StringContent("version-012732894899482c") };
        return new HttpResponseMessage(System.Net.HttpStatusCode.InternalServerError);
    }));
    try
    {
        // The first one installed it while this one was waiting its turn.
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "RobloxPlayerBeta.exe"), "x");
        AnotherSaves("VersionGuid", guid);
        Exception? error = null;
        try { new Bootstrapper(http, LaunchSettings.Parse(new[] { "-player", "-nolaunch" }), new Progress<BootstrapProgress>()).RunAsync(CancellationToken.None).GetAwaiter().GetResult(); }
        catch (Exception ex) { error = ex; }
        Expect(lists == 0 && error is null && File.Exists(Path.Combine(dir, "RobloxPlayerBeta.exe")), $"foi instalar de novo ({error?.Message})");
    }
    finally
    {
        Store.Settings.PinnedVersion = pinned;
        Store.State.VersionGuid = before;
        Store.State.ModManifest.Clear();
        Store.SaveState();
        Directory.Delete(dir, recursive: true);
    }
});

Check("Y2", "\"Liberar espaço\" numa janela aberta há tempos não apaga a versão nova do Roblox", () =>
{
    Store.Load();
    var before = Store.State.VersionGuid;
    string old = Path.Combine(Paths.Versions, "version-00000000000000e1"), fresh = Path.Combine(Paths.Versions, "version-00000000000000e2");
    foreach (string dir in new[] { old, fresh })
    {
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "a.txt"), "x");
    }
    Store.State.VersionGuid = Path.GetFileName(old);
    Store.SaveState();
    AnotherSaves("VersionGuid", Path.GetFileName(fresh));
    DiskCleanup.Run();
    bool kept = Directory.Exists(fresh), gone = !Directory.Exists(old);
    Store.State.VersionGuid = before;
    Store.SaveState();
    foreach (string dir in new[] { old, fresh }.Where(Directory.Exists))
        Directory.Delete(dir, recursive: true);
    Expect(kept && gone, kept ? "a versão velha ficou" : "apagou a versão que está em uso");
});

Check("Y3", "pacote do Roblox preso por um antivírus na hora de conferir é baixado, em vez de falhar", () =>
{
    byte[] content = "um pacote"u8.ToArray();
    string sum = Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(content));
    var package = new Package("RobloxApp.zip", sum, content.Length, content.Length);
    Directory.CreateDirectory(Paths.Downloads);
    File.WriteAllText(package.DownloadPath, "pela metade");
    using var http = new HttpClient(new Answers(_ => new HttpResponseMessage { Content = new ByteArrayContent(content) }));
    var held = new FileStream(package.DownloadPath, FileMode.Open, FileAccess.Read, FileShare.None);
    var letGo = Task.Run(async () => { await Task.Delay(700); held.Dispose(); });
    Bootstrapper.DownloadPackage(http, "version-00000000000000aa", package, _ => { }, _ => { }, CancellationToken.None).GetAwaiter().GetResult();
    letGo.Wait();
    Expect(File.ReadAllBytes(package.DownloadPath).SequenceEqual(content), "não baixou");
    File.Delete(package.DownloadPath);
});

Check("Y4", "arquivo de Fast Flags com \"somente leitura\" não impede o Roblox de abrir", () =>
{
    string dir = Path.Combine(sandbox, "Y4"), file = Path.Combine(dir, "ClientSettings", "ClientAppSettings.json");
    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
    File.WriteAllText(file, "{}");
    File.SetAttributes(file, FileAttributes.ReadOnly);
    typeof(Bootstrapper).GetMethod("WriteFastFlags", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
        .Invoke(null, new object[] { dir, new Dictionary<string, string> { ["FFlagX"] = "True" } });
    Expect(File.ReadAllText(file).Contains("FFlagX"), "as flags não foram gravadas");
});

Check("Y5", "um Roblox protegido, que não deixa olhar dentro dele, conta como aberto", () =>
{
    string dir = RunningOldVersion("version-00000000000000f1", out var player);
    try
    {
        LockedProcess.Lock(player);
        Expect(Bootstrapper.IsVersionInUse(dir), "passou por fechado: a pasta seria apagada com o jogo aberto");
        player.Kill(); player.WaitForExit(3000);
        Expect(!Bootstrapper.IsVersionInUse(dir), "ainda conta como aberto depois de fechar");
    }
    finally { try { player.Kill(); player.WaitForExit(3000); } catch { } player.Dispose(); Directory.Delete(dir, recursive: true); }
});

Check("Y6", "ícone de jogo estragado, ou que não pode ser salvo, não impede o atalho", () =>
{
    byte[] png = ModPresets.Resource("Cursor.From2006.ArrowCursor.png");
    foreach (var (what, bytes) in new[] { ("lixo", "não é imagem"u8.ToArray()), ("vazio", Array.Empty<byte>()), ("cortado", png[..(png.Length / 2)]), ("só o começo", png[..40]) })
    {
        using var http = new HttpClient(new Answers(_ => new HttpResponseMessage { Content = new ByteArrayContent(bytes) }));
        try { GameShortcuts.SaveIconAsync(http, 6, "http://x/").GetAwaiter().GetResult(); }
        catch (Exception ex) { throw new Exception($"{what}: {ex.GetType().Name}"); }
    }
    string icon = Path.Combine(GameShortcuts.IconsFolder, "7.ico");
    Directory.CreateDirectory(icon);   // Where the icon goes there is something that can't be written over.
    using var good = new HttpClient(new Answers(_ => new HttpResponseMessage { Content = new ByteArrayContent(png) }));
    Expect(GameShortcuts.SaveIconAsync(good, 7, "http://x/").GetAwaiter().GetResult() is null, "inventou um ícone");
    Directory.Delete(icon);
});

Check("Y7", "um relatório cortado no meio não impede o próximo com o mesmo nome", () =>
{
    string path = Path.Combine(sandbox, "Y7.zip");
    File.WriteAllText(path + ".tmp", "resto");
    Diagnostics.WriteAsync(path).GetAwaiter().GetResult();
    Expect(File.Exists(path) && !File.Exists(path + ".tmp"), "não salvou");
});

Check("Y8", "uma janela travada não trava o Blox Code ao ser fixada ou solta", () =>
{
    IntPtr handle = 0;
    using var ready = new ManualResetEventSlim();
    using var freeze = new ManualResetEventSlim();
    using var wake = new ManualResetEventSlim();
    var owner = new Thread(() =>
    {
        using var form = new System.Windows.Forms.Form { ShowInTaskbar = false, StartPosition = System.Windows.Forms.FormStartPosition.Manual, Left = -3000, Top = -3000 };
        handle = form.Handle;
        var timer = new System.Windows.Forms.Timer { Interval = 20 };
        timer.Tick += (_, _) =>
        {
            if (freeze.IsSet && !wake.IsSet) { ready.Set(); while (!wake.IsSet) Thread.Sleep(20); }   // A wait would still let messages through.
        };
        timer.Start();
        System.Windows.Forms.Application.Run();
    }) { IsBackground = true };
    owner.SetApartmentState(ApartmentState.STA);
    owner.Start();
    for (int i = 0; i < 100 && handle == 0; i++) Thread.Sleep(20);
    Thread.Sleep(300);   // Until it is answering.
    var window = new FixedWindow { Handle = handle, Pid = Environment.ProcessId, Title = "x" };
    FixedWindows.Fix(window);   // Windows only lets the program in front do it, which this one may not be; T10 looks at the result.
    Expect(FixedWindows.SetOpacity(window, 60) && window.AddedLayer, "não mudou uma janela que responde");
    freeze.Set();
    ready.Wait(2000);
    var unfreeze = Task.Run(async () => { await Task.Delay(6000); wake.Set(); });
    var clock = System.Diagnostics.Stopwatch.StartNew();
    bool again = FixedWindows.Fix(window);
    FixedWindows.SetOpacity(window, 80);
    FixedWindows.Release(window);
    long took = clock.ElapsedMilliseconds;
    wake.Set();
    for (int i = 0; i < 100 && FixedWindows.IsOnTop(handle); i++) Thread.Sleep(20);
    Expect(took < 4000 && !again, $"ficou {took} ms parado");
    Expect(!FixedWindows.IsOnTop(handle), "ao voltar a responder, a janela continuou na frente");
});

Check("Y9", "desinstalar tira só os links que são do Blox Code, cada um por si", () =>
{
    using var root = PrivateRegistry.Open(Path.Combine(sandbox, "Y9.dat"));
    void Set(string protocol, string command) { using var key = root.CreateSubKey($@"Software\Classes\{protocol}\shell\open\command"); key.SetValue("", command); }
    string ours = $"\"{Paths.Application}\" -player \"%1\"";
    var remove = typeof(Installer).GetMethod("RemoveProtocols", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    foreach (var (mine, other) in new[] { ("roblox", "roblox-player"), ("roblox-player", "roblox") })
    {
        Set(mine, ours);
        Set(other, @"""C:\x\Bloxstrap.exe"" -player ""%1""");
        remove.Invoke(null, new object[] { root });
        Expect(root.OpenSubKey($@"Software\Classes\{mine}") is null, $"{mine}: ficou apontando para um programa que não existe mais");
        Expect(root.OpenSubKey($@"Software\Classes\{other}") is not null, $"{other}: tirou o link de outro programa");
    }
});

Check("Y10", "Wi-Fi que pede login, ou Roblox pedindo calma, não viram \"canal desconhecido\"", () =>
{
    foreach (var (status, body, says) in new[] { (200, "<html>Entre na rede</html>", "couldn't connect"), (200, "{}", "couldn't connect"), (429, "", "slow down"), (503, "", "having trouble") })
    {
        using var http = new HttpClient(new Answers(_ => new HttpResponseMessage((System.Net.HttpStatusCode)status) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") }));
        Exception? error = null;
        try { Deployment.GetInfo(http, "zteste", CancellationToken.None).GetAwaiter().GetResult(); } catch (Exception ex) { error = ex; }
        Expect(error is not InvalidChannelException && LaunchProblem.From(error!).What.Contains(says), $"{status} \"{body}\": {LaunchProblem.From(error!).What}");
    }
    using var gone = new HttpClient(new Answers(_ => new HttpResponseMessage(System.Net.HttpStatusCode.Unauthorized)));
    bool refused = false;
    try { Deployment.GetInfo(gone, "zteste", CancellationToken.None).GetAwaiter().GetResult(); } catch (InvalidChannelException) { refused = true; }
    Expect(refused, "um canal que não existe passou");
});

// Opens windows and listens to the microphone's level: only with BUGHUNT_UI=tools, on its own.
if (Environment.GetEnvironmentVariable("BUGHUNT_UI") == "tools")
    Check("T10", "ao vivo: barrinha sobre um Roblox de mentira, mudo ao trocar de janela, janela fixa e microfone", () => LiveTools.Run(sandbox, Expect));


// ================= Os dez consertos da 1.21 =================

Check("Z1", "backup leva tempo de jogo, anotações e temporizadores só quando a pessoa quer, e junta com os que já existem", () =>
{
    Store.Load();
    string all = Path.Combine(sandbox, "tudo.zip"), setup = Path.Combine(sandbox, "so-config.zip");
    var day = new DateTime(2026, 10, 1, 12, 0, 0, DateTimeKind.Utc);
    GameHistory.Clear();
    GameHistory.Merge(new[]
    {
        new PlayedGame { PlaceId = 41, Name = "Quarenta e um", JoinedAt = day, LeftAt = day.AddHours(2), IconUrl = "https://tr.rbxcdn.com/a.png" },
        new PlayedGame { PlaceId = 42, Name = "Quarenta e dois", JoinedAt = day.AddDays(1), LeftAt = day.AddDays(1).AddHours(1), IconUrl = "https://espiao.example/a.png" },
    });
    GameNotes.Write(41, "a senha da porta é 1234");
    Tools.Update(d => { d.Timers.Clear(); d.Timers.Add(new GameTimer { PlaceId = 41, Name = "Chefe", Minutes = 25 }); d.RobloxVolume = 30; });
    Backup.WriteAsync(all).GetAwaiter().GetResult();
    Backup.WriteAsync(setup, personal: false).GetAwaiter().GetResult();
    using (var zip = System.IO.Compression.ZipFile.OpenRead(setup))
        Expect(!zip.Entries.Any(e => e.FullName is Backup.HistoryEntry or Backup.ToolsEntry || e.FullName.StartsWith(Backup.NotesFolder)), "o backup só da configuração levou coisas pessoais");

    GameHistory.Clear();
    GameHistory.Merge(new[] { new PlayedGame { PlaceId = 43, Name = "Deste PC", JoinedAt = day.AddDays(2), LeftAt = day.AddDays(2).AddHours(1) } });
    GameNotes.Delete(41);
    Tools.Update(d => { d.Timers.Clear(); d.Timers.Add(new GameTimer { PlaceId = 43, Name = "Meu", Minutes = 5 }); d.RobloxVolume = 80; });
    var result = Backup.RestoreAsync(all).GetAwaiter().GetResult();
    var visits = GameHistory.LoadAll();
    Expect(result is { Visits: 2, Notes: 1 } && visits.Select(v => v.PlaceId).SequenceEqual(new long[] { 43, 42, 41 }), $"{result}; {string.Join(",", visits.Select(v => v.PlaceId))}");
    Expect(visits[2].Played == TimeSpan.FromHours(2) && visits[2].IconUrl is not null && visits[1].IconUrl is null, "tempo ou imagem de fora");
    Expect(GameNotes.Read(41).Text?.Contains("1234") == true, "a anotação não voltou");
    Expect(Tools.Current.Timers.Select(t => t.Name).Order().SequenceEqual(new[] { "Chefe", "Meu" }) && Tools.Current.RobloxVolume == 80, "temporizadores, ou mexeu no volume deste PC");
    Expect(Backup.RestoreAsync(all).GetAwaiter().GetResult().Visits == 0 && GameHistory.LoadAll().Count == 3, "restaurar duas vezes conta o tempo em dobro");
    GameHistory.Clear();
    GameNotes.Delete(41);
    Tools.Update(d => { d.Timers.Clear(); d.RobloxVolume = null; });
});

Check("Z2", "backup com mods demais avisa ao salvar, e o que foi salvo sempre pode ser restaurado", () =>
{
    string path = Path.Combine(sandbox, "muitos.zip"), folder = Path.Combine(Paths.Modifications, "content", "muitos");
    int limit = Backup.MaxFiles;
    Directory.CreateDirectory(folder);
    for (int i = 0; i < 12; i++)
        File.WriteAllText(Path.Combine(folder, i + ".txt"), "x");
    try
    {
        Backup.MaxFiles = 5;
        try { Backup.WriteAsync(path).GetAwaiter().GetResult(); throw new Exception("salvou um backup que não dá para restaurar"); }
        catch (InvalidDataException ex) { Expect(ex.Message.Contains("mods"), ex.Message); }
        Expect(!File.Exists(path), "deixou um arquivo pela metade");
        Backup.MaxFiles = limit;
        Expect(limit >= 100_000, "o limite continua baixo");
        Backup.WriteAsync(path).GetAwaiter().GetResult();
        Expect(Backup.RestoreAsync(path).GetAwaiter().GetResult().Mods >= 12, "não restaurou");
    }
    finally { Backup.MaxFiles = limit; Directory.Delete(folder, recursive: true); }
});

Check("Z3", "o histórico guarda todas as visitas: as antigas saem do arquivo pequeno e continuam nas estatísticas", () =>
{
    GameHistory.Clear();
    var start = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    // As if they were already there, then one join more.
    File.WriteAllText(GameHistory.FilePath, JsonSerializer.Serialize(Enumerable.Range(0, 400).Select(i => new PlayedGame
        { PlaceId = 100 + i % 3, Name = "Jogo", JobId = "j" + i, JoinedAt = start.AddHours(400 - i), LeftAt = start.AddHours(400 - i).AddMinutes(30) })));
    for (int i = 0; i < 150; i++)
    {
        var visit = new GameSession(100, "novo" + i, "1.2.3.4", ServerKind.Public, null, start.AddDays(30).AddHours(i));
        if (i is 0 or 149)
        {
            GameHistory.Joined(visit, null);
            GameHistory.Left(visit, visit.JoinedAt.AddMinutes(30));
        }
    }
    var all = GameHistory.LoadAll();
    Expect(all.Count == 402 && all.Aggregate(TimeSpan.Zero, (t, g) => t + g.Played) == TimeSpan.FromMinutes(30 * 402), $"{all.Count} visitas guardadas");
    Expect(GameHistory.Load().Count <= GameHistory.MaxEntries && File.Exists(GameHistory.OlderPath), "o arquivo pequeno cresceu");
    Expect(PlayStatsReport.Build(all, null, start.AddDays(60)).Total.TotalHours > 200, "a página de estatísticas perdeu horas");
    File.WriteAllText(GameHistory.OlderPath, "{ quebrado");
    Expect(GameHistory.LoadAll().Count == GameHistory.Load().Count, "o arquivo antigo estragado derrubou o resto");
    GameHistory.Clear();
    Expect(GameHistory.LoadAll().Count == 0 && !File.Exists(GameHistory.OlderPath), "limpar deixou visitas");
});

Check("Z4", "todos os jogos fixados aparecem na Início, mesmo mais de oito", () =>
{
    var now = DateTime.UtcNow;
    var played = Enumerable.Range(1, 10).Select(i => new PlayedGame { PlaceId = i, Name = "Jogo " + i, JoinedAt = now.AddHours(-i), LeftAt = now.AddHours(-i).AddMinutes(5) }).ToList();
    var pins = Enumerable.Range(100, 12).Select(i => new PinnedGame { PlaceId = i, Name = "F" + i }).ToList();
    var shown = BloxCode.UI.Pages.HomePage.GamesToShow(pins, played);
    Expect(pins.All(p => shown.Any(g => g.Pinned && g.Info.PlaceId == p.PlaceId)), "sumiram fixados: " + shown.Count);
    Expect(shown.Count(g => !g.Pinned) == 4 && shown.Take(12).All(g => g.Pinned), "os jogados há pouco deviam vir depois");
    Expect(BloxCode.UI.Pages.HomePage.GamesToShow(pins.Take(2), played).Count == 8, "com dois fixados cabem oito no total");
});

Check("Z5", "download que cai continua de onde parou, e um pedaço estragado começa de novo", () =>
{
    var delay = Bootstrapper.RetryDelay;
    Bootstrapper.RetryDelay = TimeSpan.Zero;
    byte[] content = new byte[3_000_000];
    new Random(5).NextBytes(content);
    string sum = Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(content));
    Directory.CreateDirectory(Paths.Downloads);
    (long Sent, int Asked, long Last, Exception? Error) Run(Package package, Func<HttpRequestMessage, int, (long From, long Length, bool Ranged)> answer, bool other = false)
    {
        long sent = 0, last = 0;
        int asked = 0;
        using var http = new HttpClient(new Answers(request =>
        {
            var (from, length, ranged) = answer(request, ++asked);
            sent += length;
            // What it promises is the rest of the file; what comes is `length` of it, and then the line drops.
            var body = new ByteArrayContent(content, (int)from, (int)length);
            var reply = new HttpResponseMessage(ranged ? System.Net.HttpStatusCode.PartialContent : System.Net.HttpStatusCode.OK) { Content = body };
            if (ranged)
                body.Headers.ContentRange = new(from, content.Length - 1, content.Length);
            return reply;
        }));
        try
        {
            Bootstrapper.DownloadPackage(http, "version-00000000000000aa", package, b => last = b, _ => { }, CancellationToken.None).GetAwaiter().GetResult();
            return (sent, asked, last, null);
        }
        catch (Exception ex) { return (sent, asked, last, ex); }
    }
    static long From(HttpRequestMessage r) => r.Headers.Range?.Ranges.Single().From ?? 0;
    try
    {
        var package = new Package("RobloxApp.zip", sum, content.Length, content.Length);
        string part = package.DownloadPath + ".part";
        // It drops every 400 KB: seven times, more than the three tries there were.
        var r = Run(package, (q, _) => (From(q), Math.Min(400_000, content.Length - From(q)), q.Headers.Range is not null));
        Expect(r.Error is null && File.ReadAllBytes(package.DownloadPath).SequenceEqual(content), "não terminou: " + r.Error?.Message);
        Expect(r.Sent == content.Length && r.Last == content.Length && r.Asked == 8 && !File.Exists(part), $"baixou {r.Sent:N0} de {content.Length:N0} em {r.Asked} pedidos");
        File.Delete(package.DownloadPath);

        // A server that doesn't know how to go on sends all of it again.
        File.WriteAllBytes(part, content[..1000]);
        r = Run(package, (_, _) => (0, content.Length, false));
        Expect(r.Error is null && File.ReadAllBytes(package.DownloadPath).SequenceEqual(content), "servidor sem retomada: " + r.Error?.Message);
        File.Delete(package.DownloadPath);

        // What was left from the last time is wrong.
        File.WriteAllBytes(part, new byte[500_000]);
        r = Run(package, (q, _) => (From(q), content.Length - From(q), q.Headers.Range is not null));
        Expect(r.Error is null && r.Asked == 2 && File.ReadAllBytes(package.DownloadPath).SequenceEqual(content), "pedaço estragado: " + r.Error?.Message);
        File.Delete(package.DownloadPath);

        // Nothing comes: it gives up, and what there was stays for the next launch.
        r = Run(package, (_, _) => (0, 900_000, false));
        Expect(r.Error is HttpRequestException && r.Asked == 4, $"sem retomada e caindo sempre no mesmo lugar: {r.Asked} pedidos");
        File.WriteAllBytes(part, content[..700_000]);
        r = Run(package, (q, _) => (From(q), 0, true));
        Expect(r.Error is HttpRequestException && r.Asked == 4 && new FileInfo(part).Length == 700_000, $"{r.Error?.GetType().Name}, {r.Asked} pedidos");
        File.Delete(part);
    }
    finally { Bootstrapper.RetryDelay = delay; }
});

Check("Z6", "configurações estragadas: volta a cópia, e a pessoa fica sabendo", () =>
{
    Store.Load();
    Store.Settings.PinnedGames = new() { new PinnedGame { PlaceId = 7, Name = "Sete" } };
    Store.SaveSettings();
    Store.Load();
    File.WriteAllText(Paths.SettingsFile, "{ \"PinnedGames\": [ {\"Pla");
    Store.Load();
    Expect(Store.Settings.PinnedGames.SingleOrDefault()?.PlaceId == 7 && Store.State.SettingsLost == SettingsLoss.Copy, "não usou a cópia: " + Store.State.SettingsLost);
    Expect(File.ReadAllText(Paths.SettingsFile + ".corrupt").StartsWith("{ \"PinnedGames\": [ {\"Pla"), "o arquivo estragado não ficou guardado");
    Store.Load();
    Expect(Store.Settings.PinnedGames.Count == 1 && Store.State.SettingsLost == SettingsLoss.Copy, "o aviso devia ficar até a pessoa ver");

    File.WriteAllText(Paths.SettingsFile, "estragado");
    File.WriteAllText(Paths.SettingsFile + ".bak", "estragado também");
    Store.Load();
    Expect(Store.Settings.PinnedGames.Count == 0 && Store.State.SettingsLost == SettingsLoss.Defaults, "sem cópia, o aviso é outro");
    Store.State.SettingsLost = SettingsLoss.None;
    Store.SaveState();
    Store.Load();
    Expect(Store.State.SettingsLost == SettingsLoss.None, "o aviso voltou depois de visto");
});

Check("Z7", "o que muda na tela com o jogo aberto vale na hora", () =>
{
    Store.Load();
    Store.Settings.BreakReminderMinutes = 0;
    Store.Settings.ShowServerLocation = false;
    Store.Settings.DiscordRichPresence = false;
    Store.SaveSettings();
    Store.FollowSettings();
    Expect(!Store.FollowSettings(), "leu de novo sem nada ter mudado");
    var json = JsonNode.Parse(File.ReadAllText(Paths.SettingsFile))!;
    (json["BreakReminderMinutes"], json["ShowServerLocation"], json["DiscordRichPresence"], json["Accent"]) = (30, true, true, "Rose");
    var accent = Store.Settings.Accent;
    File.WriteAllText(Paths.SettingsFile, json.ToJsonString());
    File.SetLastWriteTimeUtc(Paths.SettingsFile, DateTime.UtcNow.AddSeconds(5));
    Expect(Store.FollowSettings() && Store.Settings is { BreakReminderMinutes: 30, ShowServerLocation: true, DiscordRichPresence: true } && Store.Settings.Accent == accent, "não viu a mudança do outro processo");

    var t0 = new DateTime(2026, 11, 11, 12, 0, 0, DateTimeKind.Utc);
    var reminder = new BreakReminder(TimeSpan.Zero);
    var fired = new List<int>();
    for (int m = 0; m <= 200; m++)
    {
        if (m == 40) reminder.Every = TimeSpan.FromMinutes(60);   // Turned on 40 minutes in: those count.
        if (m == 130) reminder.Every = TimeSpan.FromMinutes(90);  // Two hours already said; the next is at three.
        if (reminder.Tick(true, t0.AddMinutes(m), out _))
            fired.Add(m);
    }
    Expect(fired.SequenceEqual(new[] { 60, 120, 180 }), "avisos em: " + string.Join(", ", fired));
    Store.Settings.BreakReminderMinutes = 0;
    Store.Settings.ShowServerLocation = Store.Settings.DiscordRichPresence = false;
    Store.SaveSettings();
});

Check("Z9", "desinstalar: vê o Roblox aberto, fecha o que roda da pasta e insiste até a pasta sumir", () =>
{
    string roblox = Path.Combine(Paths.Base, "Versions", "version-00000000000000e9", "RobloxPlayerBeta.exe");
    Expect(!Installer.IsRobloxOpen(), "disse que o Roblox estava aberto");
    using (var game = RunCopyOfPing(roblox, 60))
    {
        Expect(Installer.IsRobloxOpen(), "não viu o Roblox aberto");
        Installer.CloseRunning();
        Expect(game.HasExited && !Installer.IsRobloxOpen(), "não fechou");
    }
    Directory.Delete(Path.GetDirectoryName(roblox)!, recursive: true);

    // A file in use for longer than one try takes.
    string folder = Path.Combine(sandbox, "pasta com espaço & cia"), file = Path.Combine(folder, "a", "preso.txt");
    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
    File.WriteAllText(file, "x");
    var held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
    using var cmd = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), Installer.RemovalCommand(folder)) { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory })!;
    Thread.Sleep(4500);
    bool waited = Directory.Exists(folder);
    held.Dispose();
    Expect(cmd.WaitForExit(12000), "não terminou");
    Expect(waited && !Directory.Exists(folder), "sobrou a pasta");
});

// ---------- 1.21.1 ----------
Check("T14", "o vigia novo espera o anterior terminar de fechar os programas, mesmo que demore", () =>
{
    if (ActivityWatcher.IsRunning || MultiInstance.RunningPlayers() > 0)
        return;
    string? before = Environment.GetEnvironmentVariable("BLOXCODE_ROBLOX_LOGS");
    Environment.SetEnvironmentVariable("BLOXCODE_ROBLOX_LOGS", Path.Combine(sandbox, "sem-logs"));
    // The one before: Roblox closed, and it is still closing the programs that opened with it.
    using var gate = new Semaphore(0, 1, "BloxCode-Activity");
    using var stop = new EventWaitHandle(false, EventResetMode.AutoReset, "BloxCode-Activity-Stop");
    try
    {
        var watch = Task.Run(() => ActivityWatcher.RunAsync(new HttpClient { Timeout = TimeSpan.FromSeconds(3) }, DateTime.UtcNow, _ => { }));
        Thread.Sleep(6000);
        Expect(!watch.IsCompleted, "desistiu, e a partida nova ficou sem vigia");
        stop.Reset();
        gate.Release();
        Thread.Sleep(1500);
        bool taken = !gate.WaitOne(0);
        if (!taken) gate.Release();
        stop.Set();
        Expect(watch.Wait(TimeSpan.FromSeconds(8)), "não parou quando pediram");
        Expect(taken, "não assumiu depois que o anterior saiu");
    }
    finally { Environment.SetEnvironmentVariable("BLOXCODE_ROBLOX_LOGS", before); }
});

Check("T15", "um log preso por outro programa é lido assim que solta", () =>
{
    if (ActivityWatcher.IsRunning || MultiInstance.RunningPlayers() > 0)
        return;
    string folder = Path.Combine(sandbox, "falso-preso"), logs = Path.Combine(sandbox, "falso-preso-logs");
    string? before = Environment.GetEnvironmentVariable("BLOXCODE_ROBLOX_LOGS");
    Environment.SetEnvironmentVariable("BLOXCODE_ROBLOX_LOGS", logs);
    Directory.CreateDirectory(folder);
    Directory.CreateDirectory(logs);
    string player = Path.Combine(folder, "RobloxPlayerBeta.exe"), log = Path.Combine(logs, "0.0_20261231T200000Z_Player_BBBB_last.log");
    File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), player);
    Tools.Update(d => d.Notes.Add(new GameNote { PlaceId = 43, Game = "Jogo", OpenOnJoin = true }));
    var notes = new System.Collections.Concurrent.ConcurrentQueue<GameNote>();
    using var roblox = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(player, "-n 60 127.0.0.1") { CreateNoWindow = true, RedirectStandardOutput = true })!;
    using var stop = new EventWaitHandle(false, EventResetMode.AutoReset, "BloxCode-Activity-Stop");
    try
    {
        File.WriteAllText(log, "inicio\n");
        Task watch;
        using (new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            watch = ActivityWatcher.RunAsync(new HttpClient { Timeout = TimeSpan.FromSeconds(3) }, DateTime.UtcNow, _ => { }, notes.Enqueue);
            Thread.Sleep(2500);
        }
        Thread.Sleep(7000);
        File.AppendAllText(log, "2026-12-31T20:03:59.049Z,350.04,1b98,7 " + $"[FLog::Output] ! Joining game '{Job}' place 43 at 10.0.0.1\n");
        File.AppendAllText(log, "2026-12-31T20:03:59.049Z,350.04,1b98,7 [FLog::Network] serverId: 10.0.0.1|1234\n");
        for (int i = 0; i < 80 && notes.IsEmpty; i++) Thread.Sleep(100);
        stop.Set();
        Expect(watch.Wait(TimeSpan.FromSeconds(8)), "não parou quando pediram");
        Expect(notes.Any(n => n.PlaceId == 43), "nunca mais leu o log daquela janela");
    }
    finally
    {
        if (!roblox.HasExited)
            roblox.Kill();
        Environment.SetEnvironmentVariable("BLOXCODE_ROBLOX_LOGS", before);
        File.Delete(Tools.FilePath);
    }
});

Check("A1", "remover dos recentes tira o jogo da lista, mas não o tempo jogado; jogar de novo traz de volta", () =>
{
    GameHistory.Clear();
    var start = DateTime.UtcNow.AddDays(-2);
    foreach (int i in new[] { 0, 1, 2 })
    {
        var visit = new GameSession(i == 2 ? 72 : 71, "r" + i, "1.2.3.4", ServerKind.Public, null, start.AddHours(i));
        GameHistory.Joined(visit, null);
        GameHistory.Left(visit, visit.JoinedAt.AddMinutes(30));
    }
    GameHistory.HideFromRecent(71);
    Expect(GameHistory.Recent(8).Select(g => g.PlaceId).SequenceEqual(new long[] { 72 }), "continuou nos recentes");
    Expect(BloxCode.UI.Pages.HomePage.GamesToShow(Array.Empty<PinnedGame>(), GameHistory.Load()).All(g => g.Info.PlaceId != 71), "continuou no Início");
    Expect(PlayStatsReport.Build(GameHistory.LoadAll(), null, DateTime.UtcNow).Total == TimeSpan.FromMinutes(90), "o tempo jogado sumiu das estatísticas");
    GameHistory.Joined(new GameSession(71, "r9", "1.2.3.4", ServerKind.Public, null, DateTime.UtcNow), null);
    Expect(GameHistory.Recent(8)[0].PlaceId == 71, "jogar de novo não trouxe de volta");
    GameHistory.Clear();
});

Check("A2", "Discord aberto como administrador: não mostra nada, mas também não quebra", () =>
{
    string real = DiscordRpc.PipeName;
    DiscordRpc.PipeName = "bughunt-admin-" + Guid.NewGuid().ToString("N")[..8] + "-";
    try
    {
        var security = new System.IO.Pipes.PipeSecurity();
        var me = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
        security.AddAccessRule(new System.IO.Pipes.PipeAccessRule(me, System.IO.Pipes.PipeAccessRights.ReadWrite, System.Security.AccessControl.AccessControlType.Deny));
        using var server = System.IO.Pipes.NamedPipeServerStreamAcl.Create(DiscordRpc.PipeName + "0", System.IO.Pipes.PipeDirection.InOut, 1,
            System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous, 0, 0, security);
        using var rpc = new DiscordRpc("1");
        rpc.SetActivityAsync(new JsonObject { ["details"] = "Jogo" }, CancellationToken.None).GetAwaiter().GetResult();
        Expect(!rpc.IsConnected, "conectou num Discord que recusa");
    }
    finally { DiscordRpc.PipeName = real; }
});

Check("A3", "servidor privado que falhou não deixa o próximo, público, marcado como privado", () =>
{
    var parser = new ActivityParser();
    void Join(int place)
    {
        parser.Feed(Line($"[FLog::Output] ! Joining game '{Job}' place {place} at 1.2.3.4"));
        parser.Feed(Line("[FLog::Network] serverId: 1.2.3.4|53260"));
    }
    parser.Feed(Line("[FLog::GameJoinUtil] GameJoinUtil::joinGamePostPrivateServer"));   // Full, or not allowed in: no "! Joining game".
    parser.Feed(Line("[FLog::GameJoinUtil] GameJoinUtil::joinGamePostStandard"));
    Join(1);
    Expect(parser.Current?.Kind == ServerKind.Public, $"o público ficou {parser.Current?.Kind}");
    parser.Feed(Line("[FLog::GameJoinUtil] GameJoinUtil::initiateTeleportToReservedServer"));
    Join(2);
    Expect(parser.Current?.Kind == ServerKind.Reserved, $"o reservado ficou {parser.Current?.Kind}");
    parser.Feed(Line("[FLog::GameJoinUtil] GameJoinUtil::joinGamePostPrivateServer"));
    Join(3);
    Expect(parser.Current?.Kind == ServerKind.Private, $"o privado ficou {parser.Current?.Kind}");
});

Check("A4", "baixar a próxima versão com um canal que não existe usa o canal padrão, como ao abrir", () =>
{
    Store.Load();
    var (version, channel) = (Store.State.VersionGuid, Store.Settings.Channel);
    Store.State.VersionGuid = "version-00000000000000ab";
    try
    {
        foreach (string typed in new[] { "nao-existe", "com espaço/barra" })
        {
            var asked = new System.Collections.Concurrent.ConcurrentQueue<string>();
            using var http = new HttpClient(new Answers(request =>
            {
                string url = request.RequestUri!.ToString();
                asked.Enqueue(url);
                if (url.EndsWith("/versionStudio", StringComparison.Ordinal))
                    return new HttpResponseMessage { Content = new StringContent("version-012732894899482c") };
                return url.Contains("/channel/", StringComparison.Ordinal)
                    ? new HttpResponseMessage(System.Net.HttpStatusCode.NotFound)
                    : new HttpResponseMessage { Content = new StringContent("{\"version\":\"0.1\",\"clientVersionUpload\":\"version-00000000000000ab\"}", System.Text.Encoding.UTF8, "application/json") };
            }));
            Store.Settings.Channel = typed;
            Expect(Prefetch.RunAsync(http, CancellationToken.None).GetAwaiter().GetResult() == 0, "baixou algo");
            Expect(asked.Any(u => u.EndsWith("/client-version/WindowsPlayer", StringComparison.Ordinal)), "não perguntou pelo canal padrão");
        }
    }
    finally { (Store.State.VersionGuid, Store.Settings.Channel) = (version, channel); }
});

Check("A5", "as Fast Flags são gravadas mesmo com um antivírus lendo o arquivo por um instante", () =>
{
    string version = Path.Combine(sandbox, "flags-presas"), file = Path.Combine(version, "ClientSettings", "ClientAppSettings.json");
    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
    File.WriteAllText(file, "{}");
    var held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
    var release = Task.Run(async () => { await Task.Delay(400); held.Dispose(); });
    try
    {
        typeof(Bootstrapper).GetMethod("WriteFastFlags", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, new object[] { version, new Dictionary<string, string> { ["FFlagDebugSkyGray"] = "True" } });
    }
    catch (System.Reflection.TargetInvocationException ex) { throw ex.InnerException!; }
    finally { release.Wait(); }
    Expect(File.ReadAllText(file).Contains("FFlagDebugSkyGray"), "não gravou");
    Expect(Directory.GetFiles(Path.GetDirectoryName(file)!).Length == 1, "sobrou um arquivo temporário");
});

Check("A6", "um perfil apagado deixa de aparecer como gráfico de um jogo, e outro com o mesmo nome não toma o lugar", () =>
{
    var flags = new Dictionary<string, string> { ["FFlagDebugSkyGray"] = "True" };
    try
    {
        Store.Settings.FastFlagProfiles["Apagar"] = new(flags);
        GameProfiles.Set(334, GameProfiles.ProfilePrefix + "Apagar");
        Expect(GameProfiles.Describe(GameProfiles.ChoiceFor(334)) is not null, "a preparação falhou");
        Store.Settings.FastFlagProfiles.Remove("Apagar");   // How versions before 1.21.1 deleted one.
        Expect(GameProfiles.ChoiceFor(334) is null, "ainda diz: " + GameProfiles.Describe(GameProfiles.ChoiceFor(334)));
        Store.Settings.FastFlagProfiles["Apagar"] = new(flags);
        GameProfiles.RemoveProfile("Apagar");
        Store.Settings.FastFlagProfiles["Apagar"] = new(flags);
        Expect(GameProfiles.ChoiceFor(334) is null, "um perfil novo com o nome antigo entrou no jogo sozinho");
    }
    finally { Store.Settings.FastFlagProfiles.Remove("Apagar"); GameProfiles.Set(334, null); }
});

Check("A7", "um ícone somente leitura pode ser trocado e tirado", () =>
{
    string first = Path.Combine(sandbox, "a.ico"), second = Path.Combine(sandbox, "b.ico"), copy = Path.Combine(Paths.Base, "CustomIcon.ico");
    File.WriteAllBytes(first, new byte[] { 0, 0, 1, 0 });
    File.WriteAllBytes(second, new byte[] { 0, 0, 1, 0, 9 });
    File.SetAttributes(first, FileAttributes.ReadOnly);
    File.SetAttributes(second, FileAttributes.ReadOnly);
    try
    {
        Installer.SetCustomIcon(first);
        Installer.SetCustomIcon(second);
        Expect(new FileInfo(copy).Length == 5, "ficou o antigo");
        Installer.SetCustomIcon(null);
        Expect(!File.Exists(copy) && Store.Settings.CustomIcon is null, "sobrou o ícone");
    }
    finally { SafeFile.AllowChanges(first); SafeFile.AllowChanges(second); SafeFile.AllowChanges(copy); File.Delete(copy); Store.Settings.CustomIcon = null; }
});

Check("A8", "importar de novo não troca um perfil que você mudou", () =>
{
    string folder = Path.Combine(sandbox, "outros"), file = Path.Combine(folder, "Fishstrap", "Modifications", "ClientSettings", "ClientAppSettings.json");
    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
    File.WriteAllText(file, "{\"DFIntDebugFRMQualityLevelOverride\":\"1\"}");
    var source = LauncherImport.Find(folder).Single();
    var profiles = Store.Settings.FastFlagProfiles;
    try
    {
        LauncherImport.Import(source);
        LauncherImport.Import(source);
        Expect(profiles.ContainsKey("Fishstrap") && !profiles.ContainsKey("Fishstrap 2"), "o mesmo perfil entrou duas vezes");
        profiles["Fishstrap"] = new() { ["FFlagDebugSkyGray"] = "True" };
        LauncherImport.Import(source);
        Expect(profiles["Fishstrap"].ContainsKey("FFlagDebugSkyGray"), "o perfil mudado foi trocado");
        Expect(profiles.TryGetValue("Fishstrap 2", out var again) && again.ContainsKey("DFIntDebugFRMQualityLevelOverride"), "o importado não entrou");
    }
    finally { profiles.Remove("Fishstrap"); profiles.Remove("Fishstrap 2"); }
});

Check("A9", "fechar a janela guarda o que ainda está sendo digitado", () =>
{
    Exception? error = null;
    string kept = "";
    var ui = new Thread(() =>
    {
        try
        {
            // Never shown: the focus inside a window doesn't need it on screen.
            var row = new System.Windows.Controls.TextBlock { Text = "antigo" };
            var box = new System.Windows.Controls.TextBox();
            box.SetBinding(System.Windows.Controls.TextBox.TextProperty, new System.Windows.Data.Binding("Text") { Source = row, Mode = System.Windows.Data.BindingMode.TwoWay });
            var window = new System.Windows.Window { Content = box };
            System.Windows.Input.FocusManager.SetFocusedElement(window, box);
            box.Text = "novo";
            if (row.Text != "antigo") throw new Exception("a preparação falhou: guardou antes da hora");
            typeof(BloxCode.UI.MainWindow).GetMethod("KeepTyped", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, new object[] { window });
            kept = row.Text;
        }
        catch (Exception ex) { error = ex; }
    }) { IsBackground = true };
    ui.SetApartmentState(ApartmentState.STA);
    ui.Start();
    Expect(ui.Join(TimeSpan.FromSeconds(15)), "não respondeu");
    if (error is not null) throw error;
    Expect(kept == "novo", $"ficou \"{kept}\"");
});

Check("A10", "desfazer o limite de FPS devolve qualquer valor de antes, espera o arquivo soltar, e vale ao desinstalar", () =>
{
    string file = Path.Combine(sandbox, "a10.xml");
    void Start(int cap)
    {
        File.WriteAllText(file, $"<roblox version=\"4\"><Item class=\"UserGameSettings\"><Properties><int name=\"FramerateCap\">{cap}</int></Properties></Item></roblox>");
        FreshPc();
        Optimizer.RobloxSettingsPath = file;
    }
    try
    {
        Start(75);   // Not one of the menu's: another launcher set it.
        Expect(Optimizer.SetFrameCap(144), "não gravou");
        Optimizer.RestoreFrameCap();
        Expect(RobloxSettingsFile.ReadFrameCap(file) == 75 && Store.State.FrameCap is null, $"ficou {RobloxSettingsFile.ReadFrameCap(file)}");

        foreach (var share in new[] { FileShare.Read, FileShare.None })
        {
            Start(-1);
            Expect(Optimizer.SetFrameCap(144), "não gravou");
            using (new FileStream(file, FileMode.Open, FileAccess.Read, share))
                Optimizer.RestoreFrameCap();
            Expect(OnDisk().FrameCap is not null && OnDisk().FrameCapUndoWaits, $"esqueceu o que faltava desfazer ({share})");
            Optimizer.Recover(watched: false);
            Expect(RobloxSettingsFile.ReadFrameCap(file) == -1 && !Optimizer.HasSomethingToUndo, "não desfez depois que soltou");
        }

        Start(-1);
        Expect(Optimizer.SetFrameCap(30), "não gravou");
        Optimizer.RestoreSystem();   // What uninstalling calls.
        Expect(RobloxSettingsFile.ReadFrameCap(file) == -1, "desinstalar deixou o limite");
    }
    finally { Optimizer.RobloxSettingsPath = null; Store.State.FrameCap = null; Store.State.FrameCapUndoWaits = false; Store.SaveState(); }
});

Check("A11", "PC dormindo com o jogo aberto não conta como tempo de jogo", () =>
{
    var now = DateTime.UtcNow;
    GameSession Slept(long place) => new(place, Job, "1.2.3.4", ServerKind.Public, null, now.AddHours(-9));
    double Hours(long place) => GameHistory.Load().Where(g => g.PlaceId == place).Sum(g => g.Played.TotalHours);
    GameHistory.Clear();
    try
    {
        // Still connected after waking up: the rest counts from there.
        GameHistory.Joined(Slept(1), null);
        GameHistory.Seen(new[] { Slept(1) }, now.AddHours(-8));
        GameHistory.Seen(new[] { Slept(1) }, now.AddMinutes(-30));
        for (int m = 29; m >= 1; m--)
            GameHistory.Seen(new[] { Slept(1) }, now.AddMinutes(-m));
        GameHistory.Left(Slept(1), now);
        Expect(Math.Abs(Hours(1) - 1.5) < 0.05, $"continuou jogando: {Hours(1):0.00} h em vez de 1,5");
        // Dropped as it woke up.
        GameHistory.Joined(Slept(2), null);
        GameHistory.Seen(new[] { Slept(2) }, now.AddHours(-8));
        GameHistory.Left(Slept(2), now);
        Expect(Math.Abs(Hours(2) - 1) < 0.05, $"caiu ao acordar: {Hours(2):0.00} h em vez de 1");
        // The log read again from the start says the same join again.
        int visits = GameHistory.Load().Count;
        GameHistory.Joined(Slept(2), null);
        Expect(GameHistory.Load().Count == visits, "a mesma entrada contou duas vezes");
    }
    finally { GameHistory.Clear(); }
});

Check("A12", "uma rede que bloqueia o Roblox não é \"canal errado\", e o outro endereço é tentado", () =>
{
    foreach (int code in new[] { 401, 403, 404 })
    {
        int asked = 0;
        using var http = new HttpClient(new Answers(_ => { asked++; return new HttpResponseMessage((System.Net.HttpStatusCode)code); }));
        Exception? error = null;
        try { Deployment.GetInfo(http, "production", CancellationToken.None).GetAwaiter().GetResult(); } catch (Exception ex) { error = ex; }
        var problem = LaunchProblem.From(error!);
        Expect(asked == 2 && problem.What.Contains("network refused"), $"{code}: {asked} endereço(s), \"{problem.What}\"");
    }
});

Check("A13", "cancelar na hora de abrir não abre o Roblox", () =>
{
    const string guid = "version-00000000000000a3";
    string dir = Path.Combine(Paths.Versions, guid);
    Store.Load();
    var (pinned, before) = (Store.Settings.PinnedVersion, Store.State.VersionGuid);
    using var http = new HttpClient(new Answers(request => request.RequestUri!.AbsolutePath.EndsWith("versionStudio", StringComparison.Ordinal)
        ? new HttpResponseMessage { Content = new StringContent("version-012732894899482c") }
        : new HttpResponseMessage(System.Net.HttpStatusCode.InternalServerError)));
    try
    {
        Directory.CreateDirectory(dir);
        File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), Path.Combine(dir, "RobloxPlayerBeta.exe"));
        Store.Settings.PinnedVersion = Store.State.VersionGuid = guid;
        Store.SaveState();
        using var cancel = new CancellationTokenSource();
        var boot = new Bootstrapper(http, LaunchSettings.ForPlayer(), new AtOnce(p => { if (p.Phase == BootstrapPhase.Launching) cancel.Cancel(); }));
        Exception? error = null;
        try { boot.RunAsync(cancel.Token).GetAwaiter().GetResult(); } catch (Exception ex) { error = ex; }
        Expect(error is OperationCanceledException && boot.LaunchedAt is null && !boot.PastStopping, $"abriu mesmo assim ({error?.Message ?? "sem erro"})");
    }
    finally
    {
        (Store.Settings.PinnedVersion, Store.State.VersionGuid) = (pinned, before);
        Store.State.ModManifest.Clear();
        Store.SaveState();
        Directory.Delete(dir, recursive: true);
    }
});

Check("A14", "o Blox Code só sai quando a última janela em uso fecha", () =>
{
    Exception? error = null;
    bool early = false, exited = false;
    var ui = new Thread(() =>
    {
        try
        {
            var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
            app.Exit += (_, _) => exited = true;
            var note = new System.Windows.Window { Left = -4000, Top = -4000, Width = 50, Height = 50, ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = System.Windows.WindowStartupLocation.Manual };
            note.Show();
            BloxCode.App.ExitOnceUnused(app);
            var later = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
            later.Tick += (_, _) => { later.Stop(); early = exited || !note.IsVisible; note.Close(); };
            later.Start();
            app.Run();
        }
        catch (Exception ex) { error = ex; }
    }) { IsBackground = true };
    ui.SetApartmentState(ApartmentState.STA);
    ui.Start();
    Expect(ui.Join(TimeSpan.FromSeconds(12)), "não saiu depois que a janela fechou");
    if (error is not null) throw error;
    Expect(!early && exited, "saiu com a janela aberta");
});

Check("A15", "desinstalar tira da área de trabalho os atalhos de jogos, e só eles", () =>
{
    string desk = Path.Combine(sandbox, "a15");
    Directory.CreateDirectory(desk);
    string Make(string name, string target, string arguments) { string lnk = Path.Combine(desk, name + ".lnk"); ShellLink.Create(lnk, target, arguments, name); return lnk; }
    string game = Make("Jogo", Paths.Application, $"-player \"{GameShortcuts.LaunchLink(42)}\"");
    string other = Make("Outro", Path.Combine(Environment.SystemDirectory, "notepad.exe"), "-player \"roblox://x\""), mine = Make("Meu", Paths.Application, "-menu");
    string broken = Path.Combine(desk, "quebrado.lnk");
    File.WriteAllText(broken, "não é um atalho");
    int removed = GameShortcuts.RemoveAll(desk);
    Expect(removed == 1 && !File.Exists(game), $"tirou {removed}");
    Expect(File.Exists(other) && File.Exists(mine) && File.Exists(broken), "apagou o que não era dele");
});

Check("A16", "o Roblox de outra conta do Windows não conta como seu", () =>
{
    string folder = Path.Combine(sandbox, "a16"), player = Path.Combine(folder, "RobloxPlayerBeta.exe");
    Directory.CreateDirectory(folder);
    File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), player);
    using var roblox = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(player, "-n 20 127.0.0.1") { CreateNoWindow = true, RedirectStandardOutput = true })!;
    try
    {
        var of = typeof(MultiInstance).GetMethod("PlayerIds", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static, new[] { typeof(int) })!;
        Expect(MultiInstance.PlayerIds().Contains(roblox.Id) && MultiInstance.RunningPlayers() > 0, "não viu o Roblox daqui");
        Expect(!((List<int>)of.Invoke(null, new object[] { roblox.SessionId + 1 })!).Contains(roblox.Id), "contou o de outra conta");
    }
    finally { roblox.Kill(); roblox.WaitForExit(3000); }
});

Check("A17", "o volume e o mudo valem por aparelho de som, uma vez em cada", () =>
{
    if (Audio.Default(microphone: false) is null)
        return;   // A PC without sound.
    int me = Environment.ProcessId;
    var wav = new byte[44 + 44100 * 2];   // A second of silence: enough for Windows to give this program a slider.
    using (var w = new BinaryWriter(new MemoryStream(wav)))
    {
        w.Write("RIFF"u8); w.Write(wav.Length - 8); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(44100); w.Write(88200); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(wav.Length - 44);
    }
    using var player = new System.Media.SoundPlayer(new MemoryStream(wav));
    player.PlayLooping();
    (float Volume, bool Muted)? before = null;
    for (int i = 0; i < 50 && (before = Audio.Volume(new[] { me })) is null; i++)
        Thread.Sleep(100);
    if (before is not { } was)
        throw new Exception("este programa não apareceu no mixer do Windows");
    try
    {
        var done = new HashSet<SoundSlider>();
        Expect(Audio.SetVolume(new[] { me }, 0.35f, done) && Math.Abs(Audio.Volume(new[] { me })!.Value.Volume - 0.35) < 0.01 && done.Count > 0 && done.All(s => s.Program == me && s.Device.Length > 0), "não mudou o volume");
        Audio.SetVolume(new[] { me }, 0.6f);   // By hand, in Windows' mixer.
        Expect(Audio.SetVolume(new[] { me }, 0.35f, done) && Math.Abs(Audio.Volume(new[] { me })!.Value.Volume - 0.6) < 0.01, "atropelou o que foi posto à mão");
        // As if the one it was set on were another device: headphones plugged in meanwhile.
        done = done.Select(s => s with { Device = "outro" }).ToHashSet();
        Expect(Audio.SetVolume(new[] { me }, 0.35f, done) && Math.Abs(Audio.Volume(new[] { me })!.Value.Volume - 0.35) < 0.01, "não valeu no aparelho novo");
        Expect(Audio.SetMuted(new[] { me }, true, new()) && Audio.Volume(new[] { me })!.Value.Muted, "não ficou mudo");
        Expect(Audio.SetMuted(new[] { me }, false) && !Audio.Volume(new[] { me })!.Value.Muted, "o som não voltou");

        // What follows the game does with it, as if this program were the game.
        Exception? error = null;
        var ui = new Thread(() =>
        {
            try
            {
                using var companion = new BloxCode.UI.PlayCompanion();
                var sound = typeof(BloxCode.UI.PlayCompanion).GetMethod("Sound", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
                var data = new ToolsData { RobloxVolume = 45, MuteInBackground = true };
                (float Volume, bool Muted) After(bool playing, bool again)
                {
                    sound.Invoke(companion, new object[] { data, new List<int> { me }, playing, again });
                    return Audio.Volume(new[] { me })!.Value;
                }
                var now = After(playing: true, again: false);
                Expect(Math.Abs(now.Volume - 0.45) < 0.01 && !now.Muted, $"no jogo: {now}");
                Expect(After(playing: false, again: false).Muted && Tools.Current.MutedNow, "não ficou mudo ao trocar de janela");
                Expect(After(playing: false, again: true).Muted, "olhar de novo desfez o mudo");
                now = After(playing: true, again: true);
                Expect(!now.Muted && !Tools.Current.MutedNow && Math.Abs(now.Volume - 0.45) < 0.01, $"de volta ao jogo: {now}");
                Expect(After(playing: false, again: false).Muted, "na segunda vez não ficou mudo");
                Expect(!After(playing: true, again: false).Muted, "na segunda vez o som não voltou");
            }
            catch (Exception ex) { error = ex; }
        }) { IsBackground = true };
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        Expect(ui.Join(TimeSpan.FromSeconds(15)), "o som não respondeu");
        if (error is not null) throw error;
    }
    finally { Audio.SetVolume(new[] { me }, was.Volume); Audio.SetMuted(new[] { me }, was.Muted); player.Stop(); }
});

// A Roblox made of ping, with logs of its own, and what the watcher says of it.
void Watched(string name, Action<string> prepare, Action<string, DateTime> play, System.Net.Http.HttpMessageHandler? web = null)
{
    if (ActivityWatcher.IsRunning || MultiInstance.RunningPlayers() > 0)
        return;
    GameHistory.Clear();
    string folder = Path.Combine(sandbox, name), logs = Path.Combine(sandbox, name + "-logs"), player = Path.Combine(folder, "RobloxPlayerBeta.exe");
    string? before = Environment.GetEnvironmentVariable("BLOXCODE_ROBLOX_LOGS");
    Environment.SetEnvironmentVariable("BLOXCODE_ROBLOX_LOGS", logs);
    Directory.CreateDirectory(folder);
    Directory.CreateDirectory(logs);
    File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), player);
    prepare(logs);
    using var roblox = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(player, "-n 60 127.0.0.1") { CreateNoWindow = true, RedirectStandardOutput = true })!;
    Task? watch = null;
    try
    {
        var launched = DateTime.UtcNow;
        File.WriteAllText(Path.Combine(logs, "0.0_B_Player_BBBB_last.log"), "inicio\n");
        watch = ActivityWatcher.RunAsync(new HttpClient(web ?? new Asked()), launched, _ => { }, _ => { });
        play(logs, launched);
    }
    finally
    {
        roblox.Kill();
        watch?.Wait(TimeSpan.FromSeconds(12));
        Environment.SetEnvironmentVariable("BLOXCODE_ROBLOX_LOGS", before);
        GameHistory.Clear();
    }
}
string Joining(DateTime at, long place) => string.Concat(new[] { $"[FLog::Output] ! Joining game '{Job}' place {place} at 10.0.0.1", "[FLog::Network] serverId: 10.0.0.1|1234" }
    .Select(l => $"{at:yyyy-MM-dd'T'HH:mm:ss.fff'Z'},350.04,1b98,7 {l}\n"));

Check("T16", "um jogo aberto num Roblox que já estava na bandeja é acompanhado", () =>
{
    FileStream? writer = null;
    try
    {
        Watched("bandeja", logs =>
        {
            string log = Path.Combine(logs, "0.0_A_Player_AAAA_last.log");
            File.WriteAllText(log, "inicio\n");
            File.SetCreationTimeUtc(log, DateTime.UtcNow.AddHours(-1));
            File.SetLastWriteTimeUtc(log, DateTime.UtcNow.AddMinutes(-10));
            writer = new FileStream(log, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        }, (_, _) =>
        {
            void Say(string text) { writer!.Write(System.Text.Encoding.UTF8.GetBytes(text)); writer.Flush(); }
            Thread.Sleep(2500);
            Say(Joining(DateTime.UtcNow, 42));
            bool seen = false;
            for (int i = 0; i < 12 && !seen; i++) { Thread.Sleep(1000); Say("conversa\n"); seen = ActivityWatcher.Playing is { PlaceId: 42 } && GameHistory.Load().Count == 1; }
            Expect(seen, $"jogando: {ActivityWatcher.Playing?.PlaceId.ToString() ?? "nada"}, visitas: {GameHistory.Load().Count}");
        });
    }
    finally { writer?.Dispose(); }
});

Check("T17", "depois de o Roblox travar, o jogo antigo não volta ao reabrir", () =>
    Watched("travou", logs =>
    {
        string log = Path.Combine(logs, "0.0_A_Player_AAAA_last.log");
        File.WriteAllText(log, Joining(DateTime.UtcNow.AddMinutes(-20), 42));
        File.SetCreationTimeUtc(log, DateTime.UtcNow.AddMinutes(-20));
        File.SetLastWriteTimeUtc(log, DateTime.UtcNow.AddMinutes(-1));
    }, (logs, _) =>
    {
        Thread.Sleep(5000);
        Expect(ActivityWatcher.Playing is null, $"na tela inicial do Roblox, o vigia diz que o jogo é o {ActivityWatcher.Playing?.PlaceId}");
        File.AppendAllText(Path.Combine(logs, "0.0_B_Player_BBBB_last.log"), Joining(DateTime.UtcNow, 43));
        Thread.Sleep(3500);
        Expect(ActivityWatcher.Playing is { PlaceId: 43 }, "não viu o jogo novo");
    }));

// ================= Os consertos da virada do ano =================

Check("T18", "uma visita curta entra no histórico, e o nome do jogo chega depois", () =>
    Watched("curta", _ => { }, (logs, _) =>
    {
        Thread.Sleep(2500);
        File.AppendAllText(Path.Combine(logs, "0.0_B_Player_BBBB_last.log"), Joining(DateTime.UtcNow, 9043) + $"{DateTime.UtcNow:yyyy-MM-dd'T'HH:mm:ss.fff'Z'},351.04,1b98,7 [FLog::Network] Time to disconnect replication data: 1\n");
        List<PlayedGame> Visits(Func<PlayedGame, bool> ready)
        {
            for (int i = 0; i < 80 && !GameHistory.Load().Any(ready); i++) Thread.Sleep(100);
            return GameHistory.Load();
        }
        var visits = Visits(g => g.LeftAt is not null);
        Expect(visits is [{ PlaceId: 9043, LeftAt: not null }], "a visita se perdeu: saiu antes de o nome do jogo chegar");
        visits = Visits(g => g.Name == "Jogo lento");
        Expect(visits is [{ Name: "Jogo lento", Creator: "Fulano" }], "o nome não chegou: " + string.Join(", ", visits.Select(g => g.Name)));
    }, new SlowName(TimeSpan.FromSeconds(2))));

Check("T19", "um Blox Code aberto como administrador conta como vigia e como launch em andamento, sem erro", () =>
{
    if (ActivityWatcher.IsRunning)
        return;
    var me = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
    string name = "bughunt-" + Guid.NewGuid().ToString("N");
    var launch = new System.Security.AccessControl.MutexSecurity();
    launch.AddAccessRule(new(me, System.Security.AccessControl.MutexRights.FullControl, System.Security.AccessControl.AccessControlType.Deny));
    using (MutexAcl.Create(false, name, out _, launch))
        Expect(LaunchGate.IsTaken(name), "o launch");
    var watch = new System.Security.AccessControl.SemaphoreSecurity();
    watch.AddAccessRule(new(me, System.Security.AccessControl.SemaphoreRights.FullControl, System.Security.AccessControl.AccessControlType.Deny));
    using (SemaphoreAcl.Create(1, 1, "BloxCode-Activity", out _, watch))
        Expect(ActivityWatcher.IsRunning, "o vigia");
});

Check("T20", "a foto do jogo que não veio de primeira é pedida de novo", () =>
{
    var web = new SlowName(TimeSpan.Zero) { Universe = 909044 };
    using var http = new HttpClient(web);
    GameInfo? Ask() => RobloxGames.GetAsync(http, 9044, 909044, CancellationToken.None).GetAwaiter().GetResult();
    Expect(Ask() is { Name: "Jogo lento", IconUrl: null }, "sem foto");
    web.Icon = "https://tr.rbxcdn.com/foto.png";
    Expect(Ask()?.IconUrl == web.Icon, "ficou sem foto até o vigia acabar");
    web.Icon = null;
    Expect(Ask()?.IconUrl is not null, "com tudo, não se pergunta de novo");
});

Check("O25", "modo de energia que não voltou de primeira é tentado de novo", () =>
{
    var pc = FreshPc();
    pc.Plans.RemoveAll(p => p.IsHighPerformance);
    pc.Mode = Guid.Empty;
    Optimizer.ApplyPowerPlan();
    pc.ModeRefuses = true;
    Optimizer.RestorePowerPlan();
    Expect(OnDisk().PowerMode is { } undo && undo.Previous == Guid.Empty, "esqueceu o modo de antes, e o PC fica no máximo para sempre");
    pc.ModeRefuses = false;
    Store.Load();
    Optimizer.Recover(watched: false);
    Expect(pc.Mode == Guid.Empty && OnDisk().PowerMode is null, "não voltou na abertura seguinte");
});

Check("Z10", "backup feito no Linux: um mod com nome que o Windows não aceita não para a restauração", () =>
{
    string path = Path.Combine(sandbox, "linux.zip"), folder = Path.Combine(Paths.Modifications, "content", "linux");
    using (var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create))
        foreach (var (name, text) in new[] { (Backup.SettingsEntry, "{\"Accent\":\"Rose\"}"), ("mods/content/linux/a.txt", "a"), ("mods/content/linux/b?.txt", "b"), ("mods/content/linux/c|d/e.txt", "e"), ("mods/content/linux/z.txt", "z") })
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(text);
        }
    try
    {
        var result = Backup.RestoreAsync(path).GetAwaiter().GetResult();
        Expect(result is { Mods: 2, SkippedMods: 2 } && File.Exists(Path.Combine(folder, "z.txt")), result.ToString());
        Expect(Store.Settings.Accent == AccentColor.Rose, "as configurações ficaram por voltar");
    }
    finally { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
});

Check("Z11", "backup com o histórico estragado ainda devolve o resto", () =>
{
    string path = Path.Combine(sandbox, "estragado.zip");
    using (var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create))
        foreach (var (name, text) in new[] { (Backup.SettingsEntry, "{\"Accent\":\"Sky\"}"), (Backup.HistoryEntry, new string('[', 400)), (Backup.NotesFolder + "77.txt", "nota boa"), (Backup.NotesFolder + "78.txt", new string('x', 400)) })
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(text);
        }
    byte[] bytes = File.ReadAllBytes(path);
    foreach (string name in new[] { Backup.HistoryEntry, Backup.NotesFolder + "78.txt" })
        // Right after its name come the packed bytes; these mean nothing to who unpacks.
        bytes.AsSpan(bytes.AsSpan().IndexOf(System.Text.Encoding.ASCII.GetBytes(name)) + name.Length, 4).Fill(0xFF);
    File.WriteAllBytes(path, bytes);
    try
    {
        var result = Backup.RestoreAsync(path).GetAwaiter().GetResult();
        Expect(Store.Settings.Accent == AccentColor.Sky && result is { Visits: 0, Notes: 1 } && GameNotes.Read(77).Text == "nota boa", result.ToString());
    }
    finally { if (GameNotes.HasText(77)) GameNotes.Delete(77); }
});

Check("A18", "reabrir o Roblox rápido não fecha os programas que abrem com ele", () =>
{
    string ping = Path.Combine(sandbox, "junto", "junto.exe");
    Directory.CreateDirectory(Path.GetDirectoryName(ping)!);
    File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), ping);
    System.Diagnostics.Process[] Open() => System.Diagnostics.Process.GetProcessesByName("junto");
    var real = Optimizer.Pc;
    var pc = FreshPc();
    try
    {
        Store.Settings.Integrations = new() { new Integration { Name = "Junto", Path = ping, Arguments = "-n 60 127.0.0.1", CloseWithRoblox = true } };
        Integrations.StartAll();
        Expect(Open().Length == 1 && Store.State.IntegrationProcesses.Count == 1, "não abriu");

        // The watcher of the last game gets to it when the next Roblox is already open.
        var player = pc.Start(Optimizer.PlayerProcess, DateTime.UtcNow, window: true);
        Integrations.CloseAll();
        Expect(Open().Length == 1, "fechou o programa com o Roblox aberto");
        Expect(OnDisk().IntegrationProcesses.Count == 1, "esqueceu de fechar quando o Roblox fechar");

        // The launch gets to it while that watcher is still closing them.
        using var closing = new ManualResetEventSlim();
        var watcher = new Thread(() =>
        {
            using var turn = Store.CrossProcessLock("BloxCode-Integrations");
            closing.Set();
            Thread.Sleep(1500);
            foreach (var p in Open()) { p.Kill(); p.WaitForExit(); }
        });
        watcher.Start();
        closing.Wait();
        Integrations.StartAll();
        watcher.Join();
        Expect(Open().Length == 1, "o launch tomou por aberto um programa que estava sendo fechado");

        pc.Running.Remove(player);
        Integrations.CloseAll();
        Expect(Open().Length == 0 && OnDisk().IntegrationProcesses.Count == 0, "não fechou no fim");
    }
    finally
    {
        foreach (var p in Open()) { p.Kill(); p.WaitForExit(); }
        Optimizer.Pc = real;
    }
});

Check("A19", "trocar de jogo antes de o Discord responder não deixa uma conexão pendurada nele", () =>
{
    string real = DiscordRpc.PipeName;
    DiscordRpc.PipeName = "bughunt-troca-" + Guid.NewGuid().ToString("N")[..8] + "-";
    try
    {
        using var server = new System.IO.Pipes.NamedPipeServerStream(DiscordRpc.PipeName + "0", System.IO.Pipes.PipeDirection.InOut, 1, System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous);
        using var rpc = new DiscordRpc("1");
        using var left = new CancellationTokenSource();
        var showing = rpc.SetActivityAsync(new JsonObject { ["details"] = "Jogo" }, left.Token);
        Expect(server.WaitForConnectionAsync().Wait(3000), "não conectou");
        byte[] buffer = new byte[4096];
        Expect(server.ReadAsync(buffer).AsTask().Wait(3000), "não se apresentou");
        left.Cancel();
        try { showing.Wait(3000); } catch (AggregateException) { }
        var gone = server.ReadAsync(buffer).AsTask();
        Expect(gone.Wait(2000) && gone.Result == 0, "a conexão continuou aberta");
    }
    finally { DiscordRpc.PipeName = real; }
});

Check("A20", "o atalho de um jogo não apaga o de outro com o mesmo nome", () =>
{
    string folder = Path.Combine(sandbox, "A20");
    Directory.CreateDirectory(folder);
    using var http = new System.Net.Http.HttpClient();
    string Make(long place) => GameShortcuts.CreateAsync(http, place, "Obby", null, folder).GetAwaiter().GetResult();
    string theirs = Path.Combine(folder, "Meu.lnk");
    ShellLink.Create(theirs, Path.Combine(Environment.SystemDirectory, "notepad.exe"), "", "");
    string first = Make(1), second = Make(2);
    Expect(first != second && ShellLink.Read(first).Arguments.EndsWith("placeId=1\"") && ShellLink.Read(second).Arguments.EndsWith("placeId=2\""), $"{Path.GetFileName(first)}, {Path.GetFileName(second)}");
    Expect(Make(1) == first && Make(2) == second && Directory.GetFiles(folder).Length == 3, "fazer de novo criou outro");
    GameShortcuts.CreateAsync(http, 3, "Meu", null, folder).GetAwaiter().GetResult();
    Expect(ShellLink.Read(theirs).Target.EndsWith("notepad.exe", StringComparison.OrdinalIgnoreCase), "trocou um atalho da pessoa");
});

const System.Reflection.BindingFlags inside = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
// ---------- N: the New Year's Eve style and what is hidden in it ----------
Check("N1", "a virada: qual ano, a contagem só no dia 31, e o primeiro jogo só em janeiro", () =>
{
    Expect(NewYear.Year(new DateTime(2026, 12, 31)) == 2027 && NewYear.Year(new DateTime(2027, 1, 1)) == 2027 && NewYear.Year(new DateTime(2027, 6, 30)) == 2027, "ano errado");
    Expect(NewYear.Headline(new DateTime(2026, 12, 30, 23, 59, 59)) is null, "contou antes do dia 31");
    Expect(NewYear.Headline(new DateTime(2026, 12, 31)) == "2027 in 24:00:00", $"{NewYear.Headline(new DateTime(2026, 12, 31))}");
    Expect(NewYear.Headline(new DateTime(2026, 12, 31, 23, 59, 59, 500)) == "2027 in 00:00:01", "disse zero antes da hora");
    Expect(NewYear.Headline(new DateTime(2027, 1, 1)) == "Happy 2027!" && NewYear.Headline(new DateTime(2027, 1, 2)) is null, "cumprimento no dia errado");
    PlayedGame On(int year) => new() { PlaceId = 1, JoinedAt = new DateTime(year, 1, 1, 12, 0, 0, DateTimeKind.Utc) };
    var january = new DateTime(2027, 1, 5);
    Expect(NewYear.AwaitsFirstGame(january, new[] { On(2026) }) && !NewYear.AwaitsFirstGame(january, new[] { On(2026), On(2027) }), "primeiro jogo do ano");
    Expect(!NewYear.AwaitsFirstGame(new DateTime(2027, 2, 1), Array.Empty<PlayedGame>()), "fevereiro não tem mais primeiro jogo");
});

Check("N2", "as palavras secretas valem no fim do que foi digitado, uma vez cada", () =>
{
    var now = new DateTime(2026, 12, 31);
    Secret Type(SecretWords words, string text) => text.Select(c => words.Type(c, now)).ToList().Last();
    var words = new SecretWords();
    Expect(Type(words, "xxfogos") == Secret.Fireworks && Type(words, "s") == Secret.None, "fogos");
    Expect(Type(words, "FIREWORKS") == Secret.Fireworks && Type(words, "uvas") == Secret.Midnight && Type(words, "grapes") == Secret.Midnight, "uvas");
    Expect(Type(words, "2027") == Secret.Year && Type(words, "2026") == Secret.LastYear && Type(words, "2028") == Secret.None, "anos");
    Expect(Type(words, "\u2191\u2191\u2193\u2193\u2190\u2192\u2190\u2192ba") == Secret.Gold, "código");
    Expect(Type(words, new string('a', 5000)) == Secret.None, "digitar muito");
    Secret Box(string text) => text.Select(c => words.Type(c, now, inBox: true)).ToList().Last();
    Expect(Box("uvas") == Secret.None && Box("fogos") == Secret.None && Box("bba") == Secret.None && !words.IsInCode, "na caixa, palavra é só palavra");
    Expect(Box("\u2191\u2191\u2191\u2193\u2193\u2190\u2192\u2190\u2192") == Secret.None && words.IsInCode && Box("ba") == Secret.Gold, "o código dentro da caixa");
    Expect(Type(words, "\u2191\u2191") == Secret.None && !words.IsInCode, "duas setas ainda andam pela tela");
});

Check("N3", "o céu: doze uvas chamam a meia-noite, sete ondas chamam os fogos, e clicar sem parar não enche a memória", () =>
{
    var now = new DateTime(2026, 10, 10, 12, 0, 0);
    try
    {
        NewYear.Now = () => now;
        var said = new List<string>();
        int turned = 0;
        var sky = new NewYearSky(5) { Width = 1200, Ground = 480, MoonX = 480, MoonY = 68, Home = true };
        sky.Said += said.Add;
        sky.Turned += () => turned++;
        void Run(double seconds) { for (double t = 0; t < seconds; t += .08) { now = now.AddMilliseconds(80); sky.Step(); } }

        for (int i = 0; i < 11; i++) sky.Click(480, 68);
        Expect(sky.Eaten == 11 && !sky.Grand && said.Count == 11, $"{sky.Eaten} uvas");
        sky.Click(500, 80);
        Expect(sky.Grand && turned == 0, "a contagem não começou");
        Run(9);
        Expect(turned == 0, "virou antes dos dez segundos");
        sky.Click(480, 68);
        Expect(sky.Eaten == 0, "a lua respondeu no meio da contagem");
        Run(2);
        Expect(turned == 1 && said.Last() == "Happy 2027!", $"{turned} {said.Last()}");
        Run(20);
        Expect(!sky.Grand && turned == 1, "o show não acabou");

        sky.Celebrate(2027);
        sky.Rest();
        Expect(!sky.Grand && sky.InTheAir == 0, "o show ficou congelado na janela de trás");

        for (int i = 0; i < 7; i++) sky.Jump(150);
        Expect(sky.Jumped == 0 && said.Last().Contains("2027"), said.Last());
        for (int i = 0; i < 500; i++) sky.Click(300, 100);
        Expect(sky.InTheAir < 30, $"{sky.InTheAir} fogos no ar");

        // Nothing it paints leaves the grid of 4, or has no colour.
        for (int i = 0; i < 400; i++)
        {
            sky.Step();
            sky.Paint((x, y, w, h, c) => Expect(x % 4 == 0 && y % 4 == 0 && w > 0 && h > 0 && c >= 0 && c < NewYearSky.Night.Length, $"{x} {y} {w} {h} {c}"));
        }
        Expect(NewYearSky.Night.Length == NewYearSky.Sunrise.Length, "cores faltando");

        // With the animations off nothing moves, but it still answers.
        var still = new NewYearSky(5) { Width = 1200, Ground = 480, MoonX = 480, MoonY = 68, Home = true, Still = true };
        string? word = null;
        still.Said += text => word = text;
        for (int i = 0; i < 12; i++) still.Click(480, 68);
        still.Click(300, 100);
        Expect(!still.Alive && !still.Grand && still.InTheAir == 0 && word == "Happy 2027!", $"{word}");
    }
    finally { NewYear.Now = () => DateTime.Now; }
});

Check("N4", "a meia-noite de verdade: conta os dez segundos, comemora uma vez, e quem abre logo depois ainda vê", () =>
{
    var now = new DateTime(2026, 12, 31, 23, 59, 45);
    try
    {
        NewYear.Now = () => now;
        NewYearSky.ForgetMidnight();
        int turned = 0;
        NewYearSky Open()
        {
            var sky = new NewYearSky(1) { Width = 1200, Ground = 480, Home = true };
            sky.Turned += () => turned++;
            return sky;
        }
        void Run(NewYearSky sky, double seconds) { for (double t = 0; t < seconds; t += .08) { now = now.AddMilliseconds(80); sky.Step(); } }
        var first = Open();
        Run(first, 3);
        Expect(!first.Grand, "começou cedo");
        Run(first, 11);
        Expect(first.Grand && turned == 0, "não contou");
        Run(first, 3);
        Expect(turned == 1, $"virou {turned} vezes");
        Run(first, 60);
        Run(Open(), 60);
        Expect(turned == 1, "comemorou de novo na mesma sessão");

        NewYearSky.ForgetMidnight();
        now = new DateTime(2027, 1, 1, 0, 40, 0);
        Run(Open(), 1);
        Expect(turned == 2, "quem chegou depois ficou sem festa");
        NewYearSky.ForgetMidnight();
        now = new DateTime(2027, 1, 1, 9, 0, 0);
        Run(Open(), 1);
        Expect(turned == 2, "comemorou de manhã");
    }
    finally { NewYear.Now = () => DateTime.Now; NewYearSky.ForgetMidnight(); }
});

Check("N5", "todas as paletas têm as mesmas cores", () =>
{
    var root = new DirectoryInfo(AppContext.BaseDirectory);
    while (root is not null && !File.Exists(Path.Combine(root.FullName, "windows", "BloxCode.csproj")))
        root = root.Parent;
    string Keys(string name) => string.Join(" ", System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(Path.Combine(root!.FullName, "windows", "UI", "Themes", name + ".xaml")), "x:Key=\"([^\"]+)\"").Select(m => m.Groups[1].Value).Order());
    string first = Keys("Manual.Light");
    foreach (string name in Enum.GetNames<AppStyle>().SelectMany(s => new[] { s + ".Light", s + ".Dark" }))
        Expect(Keys(name) == first, name);
});

Check("N6", "a janela na Virada: a lua, o Bit e as palavras respondem, e o campo do link não solta fogos", () => Ui.Do(() =>
{
    try
    {
        Store.Settings.Style = AppStyle.Virada;
        BloxCode.UI.ThemeManager.Apply(AppTheme.Dark);
        Expect(BloxCode.UI.ThemeManager.IsLevel && BloxCode.UI.ThemeManager.IsNewYear, "não é a Virada");
        foreach (var colour in Enum.GetValues<AccentColor>().Skip(1))
            Expect(((System.Windows.Media.SolidColorBrush)BloxCode.UI.ThemeManager.Swatch(colour)).Color != ((System.Windows.Media.SolidColorBrush)BloxCode.UI.ThemeManager.Swatch(AccentColor.Mint)).Color, $"{colour} sem cor própria");

        void Pump(int ms)
        {
            var frame = new System.Windows.Threading.DispatcherFrame();
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            System.Windows.Threading.Dispatcher.PushFrame(frame);
        }
        var window = new BloxCode.UI.MainWindow("Home") { WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -4000, Top = -4000, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        Pump(400);
        var page = (BloxCode.UI.Pages.HomeFase)window.Shell.PageHost.Content;
        T Part<T>(string name) => (T)page.GetType().GetField(name, inside)!.GetValue(page)!;
        var sky = Part<BloxCode.UI.FireworkSky>("Fireworks").Sky;
        var said = Part<System.Windows.Controls.TextBlock>("BalloonText");
        Expect(sky.Home && sky.Ground > 200 && sky.MoonX > 0, $"céu sem lugar: {sky.Ground} {sky.MoonX}");
        sky.Click(sky.MoonX, sky.MoonY);
        Expect(said.Text == "Grape 1 of 12. Make a wish!" && said.IsVisible, said.Text);

        var source = System.Windows.PresentationSource.FromVisual(window)!;
        void Type(string word)
        {
            foreach (char c in word)
                window.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, source, 0, System.Windows.Input.Key.A + (c - 'a')) { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent });
        }
        Type("fogos");
        Expect(sky.Grand && said.Text == $"Happy {NewYear.Year(DateTime.Now)}!", said.Text);

        // Every page opens, and the one that was left stops listening.
        foreach (var tab in window.Shell.Tabs.Skip(1).ToList())
        {
            tab.IsChecked = true;
            Pump(60);
            Expect(window.Shell.PageHost.Content is System.Windows.FrameworkElement { ActualHeight: > 100 }, $"{tab.Tag} não abriu");
        }
        said.Text = "";
        Type("uvas");
        Expect(said.Text == "", "ainda escuta depois de sair do Início");
        window.Close();
    }
    finally
    {
        Store.Settings.Style = AppStyle.Manual;
        BloxCode.UI.ThemeManager.Apply(AppTheme.Dark);
    }
}));

Check("N7", "o código das setas vale na tela de verdade: a seta para baixo não leva para o campo do link, e quem já está nele também consegue", () => Ui.Do(() =>
{
    try
    {
        Store.Settings.Style = AppStyle.Virada;
        BloxCode.UI.ThemeManager.Apply(AppTheme.Dark);
        foreach (string start in new[] { "PlayButton", "LinkInput" })
        {
            var window = Ui.Hidden(new BloxCode.UI.MainWindow("Home"));
            var page = window.Shell.PageHost.Content;
            T Part<T>(string name) => (T)page.GetType().GetField(name, inside)!.GetValue(page)!;
            var said = Part<System.Windows.Controls.TextBlock>("BalloonText");
            var link = Part<System.Windows.Controls.TextBox>("LinkInput");
            var source = System.Windows.PresentationSource.FromVisual(window)!;
            // The whole way a key goes, with what the arrows do to the keyboard's place.
            void Press(params System.Windows.Input.Key[] keys)
            {
                foreach (var key in keys)
                {
                    foreach (var way in new[] { System.Windows.Input.Keyboard.PreviewKeyDownEvent, System.Windows.Input.Keyboard.PreviewKeyUpEvent })
                        System.Windows.Input.InputManager.Current.ProcessInput(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = way });
                    Ui.Settle();
                }
            }
            var first = Part<System.Windows.Controls.Control>(start);
            first.Focus();
            Expect(System.Windows.Input.Keyboard.FocusedElement == first, $"a preparação falhou: {System.Windows.Input.Keyboard.FocusedElement}");
            var (up, down, left, right) = (System.Windows.Input.Key.Up, System.Windows.Input.Key.Down, System.Windows.Input.Key.Left, System.Windows.Input.Key.Right);
            Press(up, up, down, down, left, right, left, right, System.Windows.Input.Key.B, System.Windows.Input.Key.A);
            Expect(said.Text == "A golden Bit, for a golden year!", $"de {start}: \"{said.Text}\", o teclado parou em {System.Windows.Input.Keyboard.FocusedElement}");
            Expect(link.Text == "", $"escreveu \"{link.Text}\" no campo");

            // Words written in the box are only words.
            said.Text = "";
            link.Focus();
            Press(System.Windows.Input.Key.U, System.Windows.Input.Key.V, System.Windows.Input.Key.A, System.Windows.Input.Key.S);
            Expect(said.Text == "", "o campo do link soltou a festa");

            // Seven clicks on Bit, where he is.
            var bit = Part<BloxCode.UI.BitMascot>("Bit");
            var middle = bit.TranslatePoint(new System.Windows.Point(bit.ActualWidth / 2, bit.ActualHeight / 2), window);
            Expect(window.InputHitTest(middle) == bit, $"o clique no Bit cai em {window.InputHitTest(middle)}");
            for (int i = 0; i < 7; i++)
                bit.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = System.Windows.UIElement.MouseLeftButtonDownEvent });
            Expect(said.Text.StartsWith("Seven waves"), said.Text);
            window.Close();
        }
    }
    finally
    {
        Store.Settings.Style = AppStyle.Manual;
        BloxCode.UI.ThemeManager.Apply(AppTheme.Dark);
    }
}));
// In a group of its own, which shares the one App a program may have.
Check("H1", "fechar a janela enquanto o Roblox está abrindo só a esconde, até o que segue o jogo começar", () => Ui.Do(() =>
{
    using var http = new HttpClient(new Asked());
    var boot = new Bootstrapper(http, LaunchSettings.ForPlayer(), new Progress<BootstrapProgress>());
    var starting = typeof(BloxCode.UI.BootstrapperWindow).GetField("_starting", inside)!;
    BloxCode.UI.BootstrapperWindow Open(out Func<bool> closed)
    {
        var window = BloxCode.UI.BootstrapperWindow.ForSearch();
        bool gone = false;
        window.Closed += (_, _) => gone = true;
        closed = () => gone;
        Ui.Hidden(window);
        starting.SetValue(window, boot);
        return window;
    }

    var early = Open(out var earlyClosed);
    early.Close();
    Expect(earlyClosed(), "antes de o Roblox abrir, fechar devia cancelar");

    typeof(Bootstrapper).GetField("_pastStopping", inside)!.SetValue(boot, true);
    var late = Open(out var lateClosed);
    late.Close();
    Expect(!lateClosed() && !late.IsVisible, "fechou, e ninguém seguiria o jogo");
    starting.SetValue(late, null);   // It finished opening Roblox.
    late.Close();
    Expect(lateClosed(), "ficou escondida para sempre");
}));

Check("H2", "editor de flags: a flag nova aparece na tela numa lista comprida, e apagar uma avisa", () => Ui.Do(() =>
{
    var before = Store.Settings.FastFlags;
    Store.Settings.FastFlags = Enumerable.Range(0, 400).ToDictionary(i => $"DFIntTeste{i:000}", i => $"{i}");
    System.Windows.Window? window = null;
    try
    {
        var page = new BloxCode.UI.Pages.FastFlagEditorPage(null!);
        window = Ui.Hidden(new System.Windows.Window { Content = page, Width = 900, Height = 640 });
        T Part<T>(string name) where T : class => (T)page.FindName(name);
        var list = Part<System.Windows.Controls.ItemsControl>("FlagList");
        var last = (BloxCode.UI.Pages.FlagEntry)list.Items[^1]!;
        Expect(list.ItemContainerGenerator.ContainerFromItem(last) is null, "a preparação falhou: a última linha já estava pronta");
        page.GetType().GetMethod("ScrollTo", inside)!.Invoke(page, new object[] { last });
        Ui.Settle();
        Expect(list.ItemContainerGenerator.ContainerFromItem(last) is System.Windows.FrameworkElement row
            && row.TranslatePoint(new System.Windows.Point(), list).Y is var y && y >= 0 && y < list.ActualHeight, "a flag nova ficou fora da tela");

        var toast = Part<System.Windows.Controls.TextBlock>("Toast");
        page.GetType().GetMethod("OnDeleteRow", inside)!.Invoke(page, new object[] { new System.Windows.Controls.Button { DataContext = last }, new System.Windows.RoutedEventArgs() });
        Expect(!Store.Settings.FastFlags.ContainsKey(last.Name) && toast.Text == "Flag deleted.", $"apagou sem dizer nada: \"{toast.Text}\"");
        page.GetType().GetMethod("ShowToast", inside)!.Invoke(page, new object[] { "x", true });
        Expect(toast.Foreground == page.FindResource("Brush.Danger"), "um erro apareceu na cor de sucesso");
    }
    finally
    {
        window?.Close();
        Store.Settings.FastFlags = before;
        Store.SaveSettings();
    }
}));

Check("H3", "perguntas: o teclado começa na saída quando não dá para desfazer, e um texto comprido rola pelas teclas", () => Ui.Do(() =>
{
    BloxCode.UI.MessageDialog Open(string message, bool danger) => Ui.Hidden((BloxCode.UI.MessageDialog)Activator.CreateInstance(typeof(BloxCode.UI.MessageDialog), inside, null,
        new object?[] { null, "Apagar?", message, "Apagar", "Cancelar", danger }, null)!);
    object? On(System.Windows.Window window) => System.Windows.Input.FocusManager.GetFocusedElement(window);

    var danger = Open("Não dá para desfazer.", danger: true);
    Expect(On(danger) == danger.FindName("SecondaryButton"), "o teclado não começou em Cancelar");
    string name = System.Windows.Automation.AutomationProperties.GetName(danger);
    Expect(name.Contains("Apagar?") && name.Contains("desfazer"), $"um leitor de tela só ouviria \"{name}\"");
    danger.Close();

    var notes = Open(string.Join("\n", Enumerable.Range(0, 200)), danger: false);
    Expect(On(notes) == notes.FindName("PrimaryButton"), "o teclado não começou no botão principal");
    var scroll = (System.Windows.Controls.ScrollViewer)notes.FindName("MessageScroll");
    notes.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, System.Windows.PresentationSource.FromVisual(notes)!, 0, System.Windows.Input.Key.PageDown)
        { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent });
    Ui.Settle();
    Expect(scroll.VerticalOffset > 100, $"Page Down não rolou: {scroll.VerticalOffset}");
    notes.Close();
}));

Check("H4", "um aviso não some com o mouse em cima dele", () => Ui.Do(() =>
{
    var toast = Ui.Hidden((BloxCode.UI.ToastWindow)Activator.CreateInstance(typeof(BloxCode.UI.ToastWindow), inside, null, new object[] { new Notice("Teste", "Aviso") }, null)!);
    var hide = (System.Windows.Threading.DispatcherTimer)toast.GetType().GetField("_hide", inside)!.GetValue(toast)!;
    void Mouse(System.Windows.RoutedEvent what) =>
        toast.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = what });
    Expect(hide.IsEnabled, "o aviso não some nunca");
    Mouse(System.Windows.Input.Mouse.MouseEnterEvent);
    Expect(!hide.IsEnabled, "ia sumir com o mouse em cima");
    Mouse(System.Windows.Input.Mouse.MouseLeaveEvent);
    Expect(hide.IsEnabled, "sem o mouse, ficou para sempre");
    toast.Close();
}));

Check("H5", "um botão que trabalha devolve o teclado ao terminar, mas não o toma de quem foi para outro lugar", () => Ui.Do(() =>
{
    var work = new System.Windows.Controls.Button { Content = "1" };
    var other = new System.Windows.Controls.Button { Content = "2" };
    var window = Ui.Hidden(new System.Windows.Window { Width = 200, Height = 100, Content = new System.Windows.Controls.StackPanel { Children = { work, other } } });
    work.Focus();
    Expect(System.Windows.Input.Keyboard.FocusedElement == work, "a preparação falhou: o teclado não foi para o botão");
    using (work.Busy())
    {
        Ui.Settle();
        Expect(!work.IsEnabled && System.Windows.Input.Keyboard.FocusedElement != work, "continuou com o teclado");
    }
    Expect(work.IsEnabled && System.Windows.Input.Keyboard.FocusedElement == work, "o teclado não voltou");
    using (work.Busy())
        other.Focus();
    Expect(System.Windows.Input.Keyboard.FocusedElement == other, "tomou o teclado de volta");
    window.Close();
}));

Check("H6", "cronômetro: o que falta fica marcado, e um repetido é avisado em vez de sumir", () => Ui.Do(() =>
{
    var page = new BloxCode.UI.Pages.ToolsPage(null!);
    T Part<T>(string name) where T : class => (T)page.FindName(name);
    var (name, minutes, problem) = (Part<System.Windows.Controls.TextBox>("TimerName"), Part<System.Windows.Controls.TextBox>("TimerMinutes"), Part<System.Windows.Controls.TextBlock>("TimerProblem"));
    void Add() => page.GetType().GetMethod("OnAddTimer", inside)!.Invoke(page, new object[] { page, new System.Windows.RoutedEventArgs() });
    int before = Tools.Current.Timers.Count;

    Add();
    Expect(problem.Text == "Choose the game first.", problem.Text);
    page.GetType().GetField("_timerGame", inside)!.SetValue(page, new GameNote { PlaceId = 7007, Game = "Jogo" });
    (name.Text, minutes.Text) = ("Loja", "abc");
    Add();
    Expect(Look.GetError(minutes) && !Look.GetError(name), "não marcou os minutos");
    minutes.Text = "5";
    Expect(!Look.GetError(minutes), "continuou marcado depois de mudar");
    Add();
    Expect(Tools.Current.Timers.Count == before + 1 && name.Text == "" && problem.Text == "", "não criou");
    (name.Text, minutes.Text) = ("Loja", "5");
    Add();
    Expect(Tools.Current.Timers.Count == before + 1 && problem.Text == "This timer is on the list already." && name.Text == "Loja", $"repetido: \"{problem.Text}\"");
    Tools.Update(d => d.Timers.RemoveAll(t => t.PlaceId == 7007));
}));

Check("H8", "configurações: o botão e a caixa da versão do Roblox ficam na linha deles, em qualquer estilo", () => Ui.Do(() =>
{
    try
    {
        foreach (var style in Enum.GetValues<AppStyle>())
        {
            Store.Settings.Style = style;
            BloxCode.UI.ThemeManager.Apply(AppTheme.Dark);
            foreach (var language in new[] { AppLanguage.Portuguese, AppLanguage.English })
            {
                L.Use(language);
                var window = Ui.Hidden(new BloxCode.UI.MainWindow("Behaviour") { Width = 1240, Height = 760 });
                var page = window.Shell.PageHost.Content;
                System.Windows.FrameworkElement Part(string name) => (System.Windows.FrameworkElement)page.GetType().GetField(name, inside)!.GetValue(page)!;
                var (row, box, button) = (Part("PinRow"), Part("PinBox"), Part("PinButton"));
                double under = box.TranslatePoint(new System.Windows.Point(0, box.ActualHeight), row).Y;
                bool level = box.TranslatePoint(default, row).X > button.TranslatePoint(default, row).X;
                window.Close();
                Expect(level && under <= row.ActualHeight + 1, $"{style} {language}: a caixa vai até {under:0.#} numa linha de {row.ActualHeight:0.#}");
            }
        }
    }
    finally { L.Use(AppLanguage.English); Store.Settings.Style = AppStyle.Manual; BloxCode.UI.ThemeManager.Apply(AppTheme.Dark); }
}));
Check("H7", "opções do próprio Roblox: arrastar grava uma vez ao parar, e sair da página antes disso não perde nada", () => Ui.Do(() =>
{
    string file = Path.Combine(sandbox, "opcoes.xml");
    Environment.SetEnvironmentVariable("BLOXCODE_ROBLOX_SETTINGS", file);
    if (RobloxSettingsFile.DefaultPath != file)
    {
        Console.WriteLine("      H7 pulado: só roda no grupo H, para nunca tocar no arquivo de verdade");
        return;
    }
    // A pretend PC: on this one, another group of checks or the person may have a Roblox open, which locks the options.
    var pc = FreshPc();
    File.WriteAllText(file, "<roblox version=\"4\"><Item class=\"UserGameSettings\"><Properties><int name=\"FramerateCap\">-1</int><float name=\"MasterVolume\">0.5</float><float name=\"MouseSensitivity\">1</float></Properties></Item></roblox>");
    // Only what the page asks of its window: the real one would change the taskbar's menu.
    var menu = (BloxCode.UI.MainWindow)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(BloxCode.UI.MainWindow));
    var page = new BloxCode.UI.Pages.FastFlagsPage(menu);
    var window = Ui.Hidden(new System.Windows.Window { Content = page, Width = 900, Height = 640 });
    var volume = (System.Windows.Controls.Slider)page.FindName("Volume");
    Expect(volume.Value == 50, $"não leu o volume: {volume.Value}");

    for (int v = 51; v <= 70; v++)
        volume.Value = v;
    Expect(RobloxSettingsFile.Read()!.Volume == 0.5, "gravou no meio do caminho");
    var limit = System.Diagnostics.Stopwatch.StartNew();
    while (RobloxSettingsFile.Read()!.Volume != 0.7 && limit.Elapsed < TimeSpan.FromSeconds(5))
    {
        Ui.Settle();
        Thread.Sleep(20);
    }
    Expect(RobloxSettingsFile.Read()!.Volume == 0.7, "parou e não gravou");

    volume.Value = 20;
    window.Content = null;   // Another page, right away.
    Ui.Settle();
    Expect(RobloxSettingsFile.Read()!.Volume == 0.2, "trocar de página perdeu a mudança");
    window.Close();

    // Opened with a change still to be written: Roblox would undo it, so the page shows what there is and locks.
    page = new BloxCode.UI.Pages.FastFlagsPage(menu);
    window = Ui.Hidden(new System.Windows.Window { Content = page, Width = 900, Height = 640 });
    volume = (System.Windows.Controls.Slider)page.FindName("Volume");
    volume.Value = 90;
    pc.Start("RobloxPlayerBeta", DateTime.UtcNow);
    window.Content = null;
    Ui.Settle();
    Expect(RobloxSettingsFile.Read()!.Volume == 0.2 && volume.Value == 20 && !volume.IsEnabled, $"com o Roblox aberto: {RobloxSettingsFile.Read()!.Volume} {volume.Value} {volume.IsEnabled}");
    window.Close();
}));

Check("C1", "programa que pergunta se quer salvar, ou demora salvando, não é encerrado à força com o Roblox", () =>
{
    Store.Load();
    (System.Diagnostics.Process Process, string Sign) Open(string kind)
    {
        string file = Path.Combine(sandbox, "c1-" + kind);
        var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { ArgumentList = { "--window", kind, file }, UseShellExecute = false, CreateNoWindow = true })!;
        Store.State.IntegrationProcesses.Add(new StartedIntegration { Pid = process.Id, StartedAt = process.StartTime.ToUniversalTime(), Path = Environment.ProcessPath! });
        return (process, file);
    }
    Store.State.IntegrationProcesses.Clear();
    var (asks, saves, tray) = (Open("asks"), Open("saves"), Open("tray"));
    Store.SaveState();
    try
    {
        foreach (var (_, file) in new[] { asks, saves, tray })
            Expect(SpinWait.SpinUntil(() => File.Exists(file + ".pronto"), TimeSpan.FromSeconds(30)), "a janela de teste não abriu");
        CloseAllWithRobloxClosed();
        Expect(!asks.Process.HasExited, "encerrou à força um programa com uma pergunta na tela: o que não foi salvo se perdeu");
        Expect(saves.Process.WaitForExit(1000) && File.Exists(saves.Sign), "encerrou à força um programa que ainda estava salvando");
        Expect(tray.Process.WaitForExit(1000), "o que só se escondeu perto do relógio ficou aberto");
        Expect(Store.State.IntegrationProcesses.Count == 0, "a lista não foi limpa");
    }
    finally
    {
        foreach (var (process, _) in new[] { asks, saves, tray })
            using (process)
                if (!process.HasExited)
                    process.Kill();
    }
});

Check("C2", "o próximo Roblox vem devagar enquanto se joga, para ao ser desligado, e depois continua de onde parou", () =>
{
    Store.Load();
    var (version, pace) = (Store.State.VersionGuid, Prefetch.Pace);
    byte[] content = new byte[3 << 20];
    new Random(7).NextBytes(content);
    var package = new Package("RobloxApp.zip", Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(content)), content.Length, content.Length);
    string part = package.DownloadPath + ".part";
    long sent = 0;
    using var http = new HttpClient(new Answers(request =>
    {
        string path = request.RequestUri!.AbsolutePath;
        if (path.EndsWith("versionStudio", StringComparison.Ordinal))
            return new HttpResponseMessage { Content = new StringContent("version-012732894899482c") };
        if (path.Contains("client-version", StringComparison.Ordinal))
            return new HttpResponseMessage { Content = new StringContent("{\"version\":\"0.1\",\"clientVersionUpload\":\"version-00000000000000c2\"}", System.Text.Encoding.UTF8, "application/json") };
        if (path.EndsWith("rbxPkgManifest.txt", StringComparison.Ordinal))
            return new HttpResponseMessage { Content = new StringContent($"v0\n{package.Name}\n{package.Signature}\n{content.Length}\n{content.Length}\n") };
        int from = (int)(request.Headers.Range?.Ranges.Single().From ?? 0);
        sent += content.Length - from;
        var body = new ByteArrayContent(content, from, content.Length - from);
        if (from > 0)
            body.Headers.ContentRange = new(from, content.Length - 1, content.Length);
        return new HttpResponseMessage(from > 0 ? System.Net.HttpStatusCode.PartialContent : System.Net.HttpStatusCode.OK) { Content = body };
    }));
    try
    {
        Store.State.VersionGuid = "version-0000000000000001";
        Store.Settings.PrefetchUpdates = true;
        Prefetch.Pace = 1 << 20;
        var run = Task.Run(() => Prefetch.RunAsync(http, CancellationToken.None, whilePlaying: true));
        Expect(SpinWait.SpinUntil(() => File.Exists(part), TimeSpan.FromSeconds(10)), "não começou");
        Thread.Sleep(1000);
        Expect(!run.IsCompleted, "baixou tudo de uma vez, no meio do jogo");
        Store.Settings.PrefetchUpdates = false;
        Expect(run.Wait(3000) && run.Result == 0, "desligado no meio do jogo, continuou baixando");
        long came = new FileInfo(part).Length;
        Expect(came is > 200_000 and < 2_500_000, $"{came:N0} bytes em cerca de um segundo, com o limite de um milhão");

        // The game is over.
        Store.Settings.PrefetchUpdates = true;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        sent = 0;
        Expect(Prefetch.RunAsync(http, CancellationToken.None).GetAwaiter().GetResult() == 1 && File.ReadAllBytes(package.DownloadPath).SequenceEqual(content), "não terminou depois do jogo");
        Expect(sent == content.Length - came && !File.Exists(part), $"começou de novo: pediu {sent:N0} de {content.Length:N0} bytes");
        Expect(Prefetch.RunAsync(http, CancellationToken.None).GetAwaiter().GetResult() == 0, "baixou de novo o que já estava no cache");
    }
    finally
    {
        (Store.State.VersionGuid, Prefetch.Pace) = (version, pace);
        File.Delete(package.DownloadPath);
        File.Delete(part);
    }
});

Check("C3", "mods já aplicados não são lidos de novo a cada abertura, e um trocado por outro do mesmo tamanho entra", () =>
{
    string dir = Path.Combine(Paths.Versions, "version-00000000000000c3"), mod = Path.Combine(Paths.Modifications, "content", "c3.dds"), target = Path.Combine(dir, "content", "c3.dds");
    foreach (string file in new[] { mod, target })
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
    var stamp = new DateTime(1980, 1, 1, 12, 0, 0, DateTimeKind.Utc);   // What many zips give every file.
    void Put(string file, string text)
    {
        File.WriteAllText(file, text);
        File.SetLastWriteTimeUtc(file, stamp);
    }
    var apply = typeof(Bootstrapper).GetMethod("ApplyModifications", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    void Apply() => apply.Invoke(null, new object[] { dir });
    Store.State.ModManifest.Clear();
    Put(mod, "mod A");
    Thread.Sleep(50);
    Put(target, "dele!");   // Roblox's own file, of the same size and date.
    Apply();
    Expect(File.ReadAllText(target) == "mod A", "não aplicou por cima de um arquivo do mesmo tamanho e data");
    Put(target, "XXXXX");   // With the dates of the copy, only who reads it again would notice.
    typeof(Bootstrapper).Assembly.GetType("BloxCode.Core.FileStamp")!.GetMethod("Give")!.Invoke(null, new object[] { mod, target });
    Apply();
    Expect(File.ReadAllText(target) == "XXXXX", "leu de novo um mod que não mudou");
    Thread.Sleep(50);
    Put(mod, "mod B");   // Another pack, same size, same date.
    Apply();
    Expect(File.ReadAllText(target) == "mod B", "o mod trocado não entrou");
    Put(target, "XXXXX");   // Roblox's repair, say: same size, same date.
    Apply();
    Expect(File.ReadAllText(target) == "mod B", "não refez um arquivo mexido do mesmo tamanho");
    Put(target, "tamanho diferente");
    Apply();
    Expect(File.ReadAllText(target) == "mod B", "não refez um arquivo mexido");
    File.Delete(mod);
    Apply();
    Expect(File.ReadAllText(target) == "dele!", "o original não voltou");
    Store.State.ModManifest.Clear();
    Directory.Delete(dir, recursive: true);
});

Check("C7", "jogo de vários lugares: aparece uma vez no Início e na barra de tarefas, e abre por onde se entrou", () => Ui.Do(() =>
{
    FreshPc();
    var now = DateTime.UtcNow;
    PlayedGame Visit(long place, long? universe, int from, int to) =>
        new() { PlaceId = place, UniverseId = universe, Name = $"Jogo {place}", JoinedAt = now.AddMinutes(-from), LeftAt = now.AddMinutes(-to) };
    // The lobby took the person on to the map; another day the map was noted without its game.
    var history = new List<PlayedGame> { Visit(12, 1, 20, 5), Visit(11, 1, 21, 20), Visit(50, 5, 60, 50), Visit(12, null, 300, 200) };

    var shown = BloxCode.UI.Pages.HomePage.GamesToShow(Array.Empty<PinnedGame>(), history);
    Expect(shown.Select(g => g.Place).SequenceEqual(new long[] { 11, 50 }), "sem fixar: " + string.Join(", ", shown.Select(g => g.Place)));
    var pin = new PinnedGame { PlaceId = 11, Name = "Jogo 11" };
    shown = BloxCode.UI.Pages.HomePage.GamesToShow(new[] { pin }, history);
    Expect(shown.Select(g => (g.Place, g.Pinned)).SequenceEqual(new[] { (11L, true), (50L, false) }), "fixado: " + string.Join(", ", shown.Select(g => g.Place)));

    var settings = new Settings { PinnedGames = { pin } };
    var bar = JumpLists.Build(settings, history, @"C:\x\BloxCode.exe").Cast<System.Windows.Shell.JumpTask>().Select(t => t.Arguments).ToList();
    Expect(bar.Count(a => a.Contains("placeId=11")) == 1 && bar.All(a => !a.Contains("placeId=12")), "barra: " + string.Join(" | ", bar));
    var top = PlayStatsReport.Build(history, 7, now).TopGames;
    Expect(top.Count == 2 && top[0].PlaceId == 11, "estatísticas: " + string.Join(", ", top.Select(g => g.PlaceId)));
}));

Check("C4", "configurações que não puderam ser gravadas: a pessoa fica sabendo, uma vez, até voltar a dar certo", () => Ui.Do(() =>
{
    FreshPc();
    var window = Ui.Hidden(new BloxCode.UI.MainWindow("About"));
    var told = new List<Notice>();   // Not as a window: it would be on the screen of who uses the PC.
    var real = BloxCode.UI.MainWindow.Tell;
    BloxCode.UI.MainWindow.Tell = told.Add;
    void Change()
    {
        Store.Settings.BreakReminderMinutes++;
        Store.SaveSettings();
        Ui.Settle();
    }
    try
    {
        Change();
        Expect(told.Count == 0, "avisou sem ter falhado");
        for (int round = 0; round < 2; round++)
        {
            using (File.Open(Paths.SettingsFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Change();
                Expect(told.Count == round + 1, "não avisou que não gravou");
                Change();
                Expect(told.Count == round + 1, "avisou de novo a cada mudança");
            }
            Change();
            Expect(told.Count == round + 1 && File.ReadAllText(Paths.SettingsFile).Contains($"\"BreakReminderMinutes\": {Store.Settings.BreakReminderMinutes}"), "não voltou a gravar");
        }
    }
    finally
    {
        BloxCode.UI.MainWindow.Tell = real;
        window.Close();
    }
}));

Check("C6", "Virada com os jogos sem ser lembrados: não chama todo jogo de janeiro de primeiro do ano", () => Ui.Do(() =>
{
    FreshPc();
    try
    {
        NewYear.Now = () => new DateTime(2027, 1, 5, 15, 0, 0);
        Store.Settings.Style = AppStyle.Virada;
        BloxCode.UI.ThemeManager.Apply(AppTheme.Dark);
        string Note()
        {
            var window = Ui.Hidden(new BloxCode.UI.MainWindow("Home"));
            var page = (System.Windows.FrameworkElement)window.Shell.PageHost.Content;
            string text = ((System.Windows.Controls.TextBlock)page.FindName("PlayNote")).Text;
            window.Close();
            return text;
        }
        Expect(Note() == "your first game of 2027", "não avisou do primeiro jogo: " + Note());
        Store.Settings.RememberGames = false;
        Expect(Note() != "your first game of 2027", "continua dizendo que é o primeiro");
    }
    finally
    {
        NewYear.Now = () => DateTime.Now;
        Store.Settings.Style = AppStyle.Manual;
        Store.Settings.RememberGames = true;
        BloxCode.UI.ThemeManager.Apply(AppTheme.Light);
    }
}));

Check("C5", "estatísticas: o tempo de cada dia se ouve e se alcança pelo teclado, na língua do programa", () => Ui.Do(() =>
{
    var now = DateTime.UtcNow;
    File.WriteAllText(GameHistory.FilePath, JsonSerializer.Serialize(new[] { new PlayedGame { PlaceId = 1, Name = "A", JoinedAt = now.AddMinutes(-50), LeftAt = now.AddMinutes(-5) } }));
    var menu = (BloxCode.UI.MainWindow)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(BloxCode.UI.MainWindow));
    var culture = System.Globalization.CultureInfo.CurrentCulture;
    try
    {
        foreach (var (language, pc, day) in new[] { (AppLanguage.English, "pt-BR", "ddd"), (AppLanguage.Portuguese, "en-US", "ddd") })
        {
            System.Globalization.CultureInfo.CurrentCulture = new(pc);
            L.Use(language);
            var own = new System.Globalization.CultureInfo(language == AppLanguage.English ? "en-US" : "pt-BR");
            var window = Ui.Hidden(new System.Windows.Window { Content = new BloxCode.UI.Pages.StatsPage(menu), Width = 900, Height = 640 });
            var page = (System.Windows.FrameworkElement)window.Content;
            var chart = (System.Windows.Controls.Grid)page.FindName("DayChart");
            var names = ((System.Windows.Controls.Grid)page.FindName("DayNames")).Children.OfType<System.Windows.Controls.Border>().Select(b => ((System.Windows.Controls.TextBlock)b.Child).Text).ToList();
            string yesterday = DateTime.Today.AddDays(-1).ToString(day, own).TrimEnd('.');
            Expect(names.Count == 7 && names[5] == yesterday, $"{language} num PC {pc}: {string.Join(" ", names)}");
            var days = chart.Children.OfType<System.Windows.UIElement>().Where(e => e.Focusable).ToList();
            Expect(days.Count == 7, $"{days.Count} dias alcançáveis pelo teclado");
            var said = days.Select(d => System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(d)?.GetName() ?? "").ToList();
            Expect(said.All(s => s.Length > 0) && said.Distinct().Count() == 7 && said[5].Contains(yesterday), "o leitor de tela diz: " + string.Join(" | ", said));
            Expect(System.Windows.Input.KeyboardNavigation.GetTabNavigation(chart) == System.Windows.Input.KeyboardNavigationMode.Once, "o Tab para em cada dia");
            window.Close();
        }
    }
    finally
    {
        System.Globalization.CultureInfo.CurrentCulture = culture;
        L.Use(AppLanguage.English);
        File.Delete(GameHistory.FilePath);
    }
}));

// ---------- D: second review of the Windows side ----------
HttpResponseMessage Say(string text, System.Net.HttpStatusCode code = System.Net.HttpStatusCode.OK) => new(code) { Content = new StringContent(text) };
Exception? OpenRoblox(HttpClient http)
{
    try { new Bootstrapper(http, LaunchSettings.Parse(new[] { "-player", "-nolaunch" }), new Progress<BootstrapProgress>()).RunAsync(CancellationToken.None).GetAwaiter().GetResult(); return null; }
    catch (Exception ex) { return ex; }
}
string FakeRoblox(string version)
{
    string dir = Path.Combine(Paths.Versions, version);
    Directory.CreateDirectory(dir);
    File.WriteAllText(Path.Combine(dir, "RobloxPlayerBeta.exe"), "x");
    Store.State.VersionGuid = version;
    Store.State.ForceReinstall = false;
    Store.SaveState();
    return dir;
}

Check("D1", "gráficos escolhidos para um jogo de vários lugares aparecem na dica e valem ao voltar ao mesmo servidor", () =>
{
    FreshPc();
    var now = DateTime.UtcNow;
    var history = new List<PlayedGame>
    {
        new() { PlaceId = 12, UniverseId = 1, Name = "Mapa", JoinedAt = now.AddMinutes(-20), LeftAt = now.AddMinutes(-5), JobId = Job },
        new() { PlaceId = 11, UniverseId = 1, Name = "Entrada", JoinedAt = now.AddMinutes(-21), LeftAt = now.AddMinutes(-20) },
    };
    File.WriteAllText(GameHistory.FilePath, JsonSerializer.Serialize(history));
    try
    {
        var home = BloxCode.UI.Pages.HomePage.GamesToShow(Array.Empty<PinnedGame>(), history).Single();
        GameProfiles.Set(home.Place, GameProfiles.PresetPrefix + "Lowest");   // What the "Graphics for this game" menu does.
        Expect(home.Details.Contains("Lowest"), $"a dica diz só: {home.Details}");
    }
    finally { File.Delete(GameHistory.FilePath); }
});

Check("D1b", "\"Voltar ao mesmo servidor\" usa os gráficos do jogo", () =>
{
    FreshPc();
    var now = DateTime.UtcNow;
    File.WriteAllText(GameHistory.FilePath, JsonSerializer.Serialize(new List<PlayedGame>
    {
        new() { PlaceId = 12, UniverseId = 1, Name = "Mapa", JoinedAt = now.AddMinutes(-20), LeftAt = now.AddMinutes(-5), JobId = Job },
        new() { PlaceId = 11, UniverseId = 1, Name = "Entrada", JoinedAt = now.AddMinutes(-21), LeftAt = now.AddMinutes(-20) },
    }));
    try
    {
        GameProfiles.Set(11, GameProfiles.PresetPrefix + "Lowest");
        GameProfiles.FlagsForLaunch($"roblox://experiences/start?placeId=12&gameInstanceId={Job}", out string? used);   // HomePage's link: the place of the last visit.
        Expect(used == "Lowest preset", $"abriu com: {used ?? "as flags de sempre"}");
        GameProfiles.Set(12, null);   // "My usual flags", on a Home that now opens the game by its other place.
        Expect(GameProfiles.ChoiceFor(11) is null && GameProfiles.ChoiceFor(12) is null, "as flags de sempre não voltaram");
    }
    finally { File.Delete(GameHistory.FilePath); }
});

Check("D2", "Roblox já em dia abre mesmo com os servidores de download fora do ar", () =>
{
    FreshPc();
    const string version = "version-00000000000000d2";
    string dir = FakeRoblox(version);
    int probes = 0;
    using var http = new HttpClient(new Answers(r =>
    {
        string url = r.RequestUri!.ToString();
        if (url.Contains("client-version"))
            return Say($"{{\"version\":\"1\",\"clientVersionUpload\":\"{version}\",\"bootstrapperVersion\":\"1\"}}");
        Interlocked.Increment(ref probes);
        return Say("", System.Net.HttpStatusCode.ServiceUnavailable);
    }));
    var error = OpenRoblox(http);
    Directory.Delete(dir, recursive: true);
    Expect(error is null, $"{probes} pedidos a servidores de download, sem nada para baixar; veio {error?.GetType().Name}: {error?.Message}");
});

Check("D3", "mod aplicado numa abertura que falhou depois ainda pode ser tirado", () =>
{
    FreshPc();
    const string version = "version-00000000000000d4";
    string dir = FakeRoblox(version);
    string mod = Path.Combine(Paths.Modifications, "content", "d3.txt"), target = Path.Combine(dir, "content", "d3.txt"), flags = Path.Combine(dir, "ClientSettings", "ClientAppSettings.json");
    Directory.CreateDirectory(Path.GetDirectoryName(mod)!);
    Directory.CreateDirectory(Path.GetDirectoryName(flags)!);
    File.WriteAllText(mod, "mod");   // A file Roblox doesn't have.
    File.WriteAllText(flags, "{}");
    using var http = new HttpClient(new Answers(r => Say(r.RequestUri!.ToString().Contains("client-version")
        ? $"{{\"version\":\"1\",\"clientVersionUpload\":\"{version}\",\"bootstrapperVersion\":\"1\"}}" : "version-012732894899482c")));
    Exception? first;
    using (File.Open(flags, FileMode.Open, FileAccess.ReadWrite, FileShare.None))   // An antivirus, or an editor.
        first = OpenRoblox(http);
    Expect(first is not null && File.Exists(target), $"a preparação falhou: {first?.Message}");
    Store.Load();   // The person tries again: another Blox Code.
    Expect(OpenRoblox(http) is null, "a segunda não abriu");
    File.Delete(mod);
    Store.Load();
    Expect(OpenRoblox(http) is null, "a terceira não abriu");
    bool stayed = File.Exists(target);
    Directory.Delete(dir, recursive: true);
    Store.State.ModManifest.Clear();
    Expect(!stayed, "o mod foi apagado da pasta de mods e continua no Roblox");
});

Check("D3b", "mod tirado numa abertura que falhou depois devolve o arquivo do Roblox, e ele continua lá", () =>
{
    FreshPc();
    const string version = "version-00000000000000d5";
    string dir = FakeRoblox(version);
    string mod = Path.Combine(Paths.Modifications, "content", "d3b.txt"), target = Path.Combine(dir, "content", "d3b.txt"), flags = Path.Combine(dir, "ClientSettings", "ClientAppSettings.json");
    foreach (string file in new[] { mod, target, flags })
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
    File.WriteAllText(mod, "mod");
    File.WriteAllText(target, "Roblox");
    File.WriteAllText(flags, "{}");
    using var http = new HttpClient(new Answers(r => Say(r.RequestUri!.ToString().Contains("client-version")
        ? $"{{\"version\":\"1\",\"clientVersionUpload\":\"{version}\",\"bootstrapperVersion\":\"1\"}}" : "version-012732894899482c")));
    Expect(OpenRoblox(http) is null && File.ReadAllText(target) == "mod", "a preparação falhou");
    File.Delete(mod);
    using (File.Open(flags, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        Expect(OpenRoblox(http) is not null, "a preparação falhou: abriu");
    Store.Load();
    Expect(OpenRoblox(http) is null, "a segunda não abriu");
    string now = File.Exists(target) ? File.ReadAllText(target) : "(apagado)";
    Directory.Delete(dir, recursive: true);
    Store.State.ModManifest.Clear();
    Expect(now == "Roblox", $"o arquivo do Roblox ficou: {now}");
});

Check("D4", "Discord que recusou uma vez e depois aceitou volta a mostrar o jogo quando é reaberto", () =>
{
    string real = DiscordRpc.PipeName;
    DiscordRpc.PipeName = "bughunt-discord-" + Guid.NewGuid().ToString("N")[..8] + "-";
    System.IO.Pipes.NamedPipeServerStream Discord() => new(DiscordRpc.PipeName + "0", System.IO.Pipes.PipeDirection.InOut, 2, System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous);
    static async Task Answer(System.IO.Pipes.NamedPipeServerStream pipe, int op, string text)
    {
        await pipe.WaitForConnectionAsync();
        byte[] head = new byte[8];
        await pipe.ReadExactlyAsync(head);
        await pipe.ReadExactlyAsync(new byte[BitConverter.ToInt32(head, 4)]);
        byte[] body = System.Text.Encoding.UTF8.GetBytes(text);
        await pipe.WriteAsync(BitConverter.GetBytes(op).Concat(BitConverter.GetBytes(body.Length)).Concat(body).ToArray());
    }
    try
    {
        using var rpc = new DiscordRpc("1");
        using (var starting = Discord())
        {
            var no = Answer(starting, 2, "{\"code\":1000,\"message\":\"still starting\"}");
            rpc.SetActivityAsync(new JsonObject { ["details"] = "A" }, CancellationToken.None).Wait(5000);
            Expect(!rpc.IsConnected && no.Wait(5000), "a preparação falhou");
        }
        using (var open = Discord())
        {
            var yes = Answer(open, 1, "{\"evt\":\"READY\",\"data\":{\"user\":{\"username\":\"fulano\"}}}");
            rpc.SetActivityAsync(new JsonObject { ["details"] = "B" }, CancellationToken.None).Wait(5000);
            Expect(rpc.IsConnected, "a preparação falhou: não conectou");
        }
        for (int i = 0; i < 50 && rpc.IsConnected; i++) Thread.Sleep(50);
        using var again = Discord();   // The person restarted Discord in the middle of the game.
        Expect(rpc.CanCatchUp, "o Discord está aberto de novo e o jogo não será mostrado nele");
    }
    finally { DiscordRpc.PipeName = real; }
});

static IEnumerable<T> Inside<T>(System.Windows.DependencyObject of) where T : System.Windows.DependencyObject
{
    for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(of); i++)
    {
        var child = System.Windows.Media.VisualTreeHelper.GetChild(of, i);
        if (child is T t) yield return t;
        foreach (var deeper in Inside<T>(child)) yield return deeper;
    }
}
static string NameOf(object? control) => control is System.Windows.DependencyObject d && System.Windows.Automation.AutomationProperties.GetName(d) is { Length: > 0 } name ? name : $"{control?.GetType().Name ?? "nada"}";
// Lets the window go on by itself until that, or for that long.
static bool Until(Func<bool> done, double seconds)
{
    var clock = System.Diagnostics.Stopwatch.StartNew();
    while (!done() && clock.Elapsed.TotalSeconds < seconds)
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }
    return done();
}

Check("D5", "Mods: ligar um interruptor pelo teclado deixa o teclado nele, e não copia a fonte de novo", () => Ui.Do(() =>
{
    FreshPc();
    string font = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf");
    ModCatalog.Apply(ModCatalog.Font, font);
    var window = Ui.Hidden(new BloxCode.UI.MainWindow("Mods"));
    try
    {
        var page = (System.Windows.FrameworkElement)window.Shell.PageHost.Content;
        string copies = Path.Combine(Paths.Cache, "font-preview");
        int Copies() => Directory.Exists(copies) ? Directory.GetDirectories(copies).Length : 0;
        int before = Copies();
        var toggle = Inside<System.Windows.Controls.CheckBox>(page).First();
        string name = NameOf(toggle);
        toggle.Focus();
        Expect(System.Windows.Input.Keyboard.FocusedElement == toggle, "a preparação falhou");
        for (int i = 0, tries = 0; i < 4; i++)
        {
            Inside<System.Windows.Controls.CheckBox>(page).First().IsChecked = i % 2 == 0;
            Ui.Settle();
            // Nothing at all has it: another program's window took the keyboard just now. Once more.
            if (System.Windows.Input.Keyboard.FocusedElement is null && tries++ < 5)
            {
                Inside<System.Windows.Controls.CheckBox>(page).First().Focus();
                i = -1;
            }
        }
        string now = NameOf(System.Windows.Input.Keyboard.FocusedElement);
        Expect(now == name && Copies() == before, $"o teclado estava em \"{name}\" e foi para \"{now}\"; {Copies() - before} cópias novas da fonte");
    }
    finally { window.Close(); ModCatalog.Reset(ModCatalog.Font); }
}));

Check("D6", "Otimizar: jogo fechado durante a contagem do FPS é explicado, na língua do programa", () => Ui.Do(() =>
{
    var pc = FreshPc();
    pc.Start(Optimizer.PlayerProcess, DateTime.UtcNow, window: true);   // A process that isn't there any more when the counting starts.
    L.Use(AppLanguage.Portuguese);
    var window = Ui.Hidden(new BloxCode.UI.MainWindow("Optimize"));
    try
    {
        var page = (System.Windows.FrameworkElement)window.Shell.PageHost.Content;
        var button = (System.Windows.Controls.Button)page.FindName("MeasureButton");
        button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Expect(!button.IsEnabled, "a preparação falhou");
        Until(() => button.IsEnabled, 12);
        string said = ((BloxCode.UI.Block)page.FindName("MeasureSection")).Description;
        Expect(!said.Contains("Process") && !said.Contains("running"), said);
    }
    finally { window.Close(); L.Use(AppLanguage.English); }
}));

Check("D7", "Otimizar: a data das medições se lê na língua do programa", () => Ui.Do(() =>
{
    FreshPc();
    var culture = System.Globalization.CultureInfo.CurrentCulture;
    Store.State.FrameReadings.Insert(0, new FrameReading { At = new DateTime(2027, 1, 2, 15, 40, 0), Fps = 60, LowFps = 40, Setup = "Low" });
    System.Globalization.CultureInfo.CurrentCulture = new("en-US");   // A Windows in English, with Blox Code in Portuguese.
    L.Use(AppLanguage.Portuguese);
    var window = Ui.Hidden(new BloxCode.UI.MainWindow("Optimize"));
    try
    {
        var texts = Inside<System.Windows.Controls.TextBlock>((System.Windows.FrameworkElement)((System.Windows.FrameworkElement)window.Shell.PageHost.Content).FindName("Readings")).Select(t => t.Text).ToList();
        Expect(!texts.Any(t => t.Contains("1/2/2027")), "2 de janeiro aparece como: " + texts.Last());
    }
    finally { window.Close(); System.Globalization.CultureInfo.CurrentCulture = culture; L.Use(AppLanguage.English); Store.State.FrameReadings.Clear(); }
}));


Check("D10", "configurações do Roblox marcadas como \"somente leitura\" ou presas por um instante ainda podem ser mudadas", () =>
{
    string file = Path.Combine(sandbox, "d10", "GlobalBasicSettings_13.xml");
    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
    File.WriteAllText(file, "<roblox><Item class=\"UserGameSettings\"><Properties><int name=\"FramerateCap\">60</int></Properties></Item></roblox>");
    var held = File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    var letGo = Task.Run(async () => { await Task.Delay(300); held.Dispose(); });   // An antivirus looking at it.
    bool first = RobloxSettingsFile.WriteFrameCap(240, file);
    letGo.Wait();
    File.SetAttributes(file, FileAttributes.ReadOnly);   // What guides tell people to do, so Roblox keeps their FPS.
    bool second = RobloxSettingsFile.WriteFrameCap(120, file);
    bool stillLocked = File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly);
    string left = string.Join(", ", Directory.GetFiles(Path.GetDirectoryName(file)!).Select(Path.GetFileName));
    File.SetAttributes(file, FileAttributes.Normal);
    Expect(first && second && stillLocked, $"presa por 300 ms: {first}; somente leitura: {second}, continuou somente leitura: {stillLocked}; arquivos: {left}");
});

Check("D11", "fonte de emoji baixando: sair da página e voltar não deixa começar outra por cima", () => Ui.Do(() =>
{
    FreshPc();
    var handler = typeof(HttpMessageInvoker).GetField("_handler", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
    var real = handler.GetValue(BloxCode.App.Http);
    int asked = 0;
    handler.SetValue(BloxCode.App.Http, new Never(() => asked++));   // No real internet here.
    var window = Ui.Hidden(new BloxCode.UI.MainWindow("Mods"));
    try
    {
        void Pick(string emoji)
        {
            var page = (System.Windows.FrameworkElement)window.Shell.PageHost.Content;
            var choice = Inside<System.Windows.Controls.RadioButton>(page).Single(r => r.Content as string == emoji);
            if (choice.IsEnabled)
                choice.IsChecked = true;
            Ui.Settle();
        }
        Pick("Catmoji");
        Expect(asked == 1, $"a preparação falhou: {asked}");
        window.Navigate("Stats");
        Ui.Settle();
        window.Navigate("Mods");
        Ui.Settle();
        Pick("Windows 11");
        Expect(asked == 1, $"{asked} downloads ao mesmo tempo; o último a chegar fica, não o último escolhido");
    }
    finally { window.Close(); handler.SetValue(BloxCode.App.Http, real); }
}));


Check("D12", "Fast Flags: trocar de perfil ou apagar uma flag pelo teclado não faz o teclado voltar ao começo da janela", () => Ui.Do(() =>
{
    FreshPc();
    Store.Settings.FastFlags = new() { ["DFIntUm"] = "1", ["DFIntDois"] = "2", ["DFIntTres"] = "3" };
    Store.Settings.FastFlagProfiles["A"] = new() { ["DFIntUm"] = "1" };
    Store.Settings.FastFlagProfiles["B"] = new(Store.Settings.FastFlags);
    var window = Ui.Hidden(new BloxCode.UI.MainWindow("Home"));
    var where = new List<string>();
    try
    {
        void Press(System.Windows.Controls.Primitives.ButtonBase button)
        {
            button.Focus();
            Expect(System.Windows.Input.Keyboard.FocusedElement == button, "a preparação falhou");
            button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Ui.Settle();
            if (System.Windows.Input.Keyboard.FocusedElement is System.Windows.Window)
                where.Add(button is System.Windows.Controls.RadioButton ? "trocar de perfil" : "apagar uma flag");
        }
        var flags = new BloxCode.UI.Pages.FastFlagsPage(window);
        window.ShowPage(flags);
        Ui.Settle();
        Press(((System.Windows.Controls.Panel)flags.FindName("ProfileChips")).Children.OfType<System.Windows.Controls.RadioButton>().First());
        Store.Settings.FastFlags = new(Store.Settings.FastFlagProfiles["B"]);
        var editor = new BloxCode.UI.Pages.FastFlagEditorPage(window);
        window.ShowPage(editor);
        Ui.Settle();
        Press(Inside<System.Windows.Controls.Button>((System.Windows.DependencyObject)editor.FindName("FlagList")).First(b => NameOf(b).StartsWith("Delete ")));
        Expect(System.Windows.Input.Keyboard.FocusedElement is not { } next || NameOf(next).StartsWith("Delete "), $"depois de apagar, o teclado está em {NameOf(System.Windows.Input.Keyboard.FocusedElement)}");
        Expect(where.Count == 0, "o teclado volta ao começo da janela ao: " + string.Join(", ", where));
    }
    finally { window.Close(); Store.Settings.FastFlags = new(); Store.Settings.FastFlagProfiles.Clear(); Store.SaveSettings(); }
}));
// ================= Revisão do shared (janeiro) =================

Check("J1", "o relatório esconde os números e os códigos também quando o log os escreve em JSON", () =>
{
    string line = Line("[FLog::GameJoinUtil] GameJoinUtil::joinGamePostPrivateServer: URL: https://gamejoin.roblox.com/v1/join-private-game Body: {\"placeId\":920587237,\"linkCode\":\"SEGREDO77\",\"browserTrackerId\":\"920587237\",\"userId\" : 920587237}");
    string clean = Diagnostics.Mask(line);
    Expect(!clean.Contains("920587237") && !clean.Contains("SEGREDO77"), clean);
    foreach (string inside in new[] { "{\\\"placeId\\\":920587237,\\\"linkCode\\\":\\\"SEGREDO77\\\"}", "body=%7B%22placeId%22%3A920587237%2C%22linkCode%22%3A%22SEGREDO77%22%7D" })
        Expect(Diagnostics.Mask(inside) is var hidden && !hidden.Contains("920587237") && !hidden.Contains("SEGREDO77"), hidden);
});

Check("J1b", "o log do próprio Blox Code não guarda o código de um servidor privado escrito em JSON", () =>
{
    string clean = Logger.Mask("Body: {\"placeId\":1,\"accessCode\":\"SEGREDO77\"}");
    Expect(!clean.Contains("SEGREDO77"), clean);
});

Check("J2", "o Roblox está no ar e só aqui não abre: não manda só esperar", () =>
{
    PingResult Good(double ms) => PingResult.From(12, Enumerable.Repeat(ms, 12).ToList());
    var up = new ConnectionReport(true, Good(2), Good(20), true, new PingResult(12, 0, 0, 0, 0), false, new RobloxStatusReport(true, "Operational", Array.Empty<string>())).Explain();
    var down = new ConnectionReport(true, Good(2), Good(20), true, new PingResult(12, 0, 0, 0, 0), false, new RobloxStatusReport(false, "Major outage", new[] { "Website: outage" })).Explain();
    Expect(up != down, $"a mesma resposta com o Roblox no ar e fora do ar: {up.Title}. {up.Advice}");
});

Check("J3", "restaurar um backup antigo não joga fora a anotação escrita depois", () =>
{
    Store.Load();
    string zip = Path.Combine(sandbox, "nota-velha.zip");
    GameNotes.Write(61, "código velho: 111");
    Backup.WriteAsync(zip).GetAwaiter().GetResult();
    GameNotes.Write(61, "código velho: 111\r\ncódigo novo: 222, e duas páginas de dicas");
    Backup.RestoreAsync(zip).GetAwaiter().GetResult();
    string now = GameNotes.Read(61).Text;
    string[] kept = Directory.EnumerateFiles(GameNotes.Folder).Select(Path.GetFileName).ToArray()!;
    // Another text altogether: both stay, and restoring again adds nothing.
    GameNotes.Write(61, "só o que escrevi aqui");
    Backup.RestoreAsync(zip).GetAwaiter().GetResult();
    string both = GameNotes.Read(61).Text;
    Backup.RestoreAsync(zip).GetAwaiter().GetResult();
    string again = GameNotes.Read(61).Text;
    // Full: what is here isn't cut to make room.
    string full = new('x', GameNotes.MaxLength);
    GameNotes.Write(61, full);
    Backup.RestoreAsync(zip).GetAwaiter().GetResult();
    bool whole = GameNotes.Read(61).Text == full;
    GameNotes.Delete(61);
    Expect(now.Contains("222"), $"ficou \"{now}\"; arquivos: {string.Join(", ", kept)}");
    Expect(both.StartsWith("só o que escrevi aqui") && both.EndsWith("código velho: 111") && again == both && whole, $"ficou \"{both}\", de novo \"{again}\", cheia inteira: {whole}");
});

Check("J4", "apagar o histórico apaga também as cópias guardadas dele", () =>
{
    GameHistory.Clear();
    File.WriteAllText(GameHistory.FilePath, "[{\"PlaceId\":71,\"Name\":\"Jogo que quero esquecer\",\"JoinedAt\":\"2026-12-01T10:00:00Z\"},{\"PlaceId\":\"x\"}]");
    GameHistory.Joined(new GameSession(72, "j", "1.2.3.4", ServerKind.Public, null, DateTime.UtcNow), null);
    Expect(GameHistory.Clear(), "não apagou");
    var left = Directory.EnumerateFiles(Paths.StateDir, "*", SearchOption.AllDirectories).Where(f => File.ReadAllText(f).Contains("esquecer")).Select(Path.GetFileName);
    Expect(!left.Any(), "continua em: " + string.Join(", ", left));
    File.WriteAllText(GameHistory.FilePath, "[{\"PlaceId\":71,\"Name\":\"Jogo que quero esquecer\",");   // Cut in the middle: nothing in it can be read.
    Expect(GameHistory.Clear() && !left.Any(), "estragado inteiro, continua em: " + string.Join(", ", left));
});

Console.WriteLine($"\n{bugs} bug(s) reproduzido(s), {ok} verificação(ões) ok. Sandbox: {sandbox}");
try { Directory.Delete(sandbox, recursive: true); } catch { }
return bugs;

/// <summary>Unlike Progress, says it before going on.</summary>
internal sealed class AtOnce(Action<BootstrapProgress> say) : IProgress<BootstrapProgress>
{
    public void Report(BootstrapProgress value) => say(value);
}

/// <summary>Tells a game's name, but takes its time.</summary>
internal sealed class SlowName(TimeSpan wait) : System.Net.Http.HttpMessageHandler
{
    public long Universe = 909043;
    public string? Icon;

    protected override async Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request, CancellationToken ct)
    {
        string url = request.RequestUri!.ToString();
        bool universe = url.Contains("/universes/");
        if (universe)
            await Task.Delay(wait, ct);
        return new System.Net.Http.HttpResponseMessage { Content = new System.Net.Http.StringContent(universe ? $"{{\"universeId\":{Universe}}}"
            : Icon is not null && url.Contains("/games/icons?") ? $"{{\"data\":[{{\"state\":\"Completed\",\"imageUrl\":\"{Icon}\"}}]}}"
            : url.Contains("/v1/games?") ? "{\"data\":[{\"name\":\"Jogo lento\",\"creator\":{\"name\":\"Fulano\"}}]}" : "{\"data\":[]}") };
    }
}

/// <summary>Answers every request with an empty list, and counts them.</summary>
internal sealed class Asked : System.Net.Http.HttpMessageHandler
{
    public int Times;
    protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request, CancellationToken ct)
    {
        Times++;
        return Task.FromResult(new System.Net.Http.HttpResponseMessage { Content = new System.Net.Http.StringContent("{\"data\":[]}") });
    }
}

using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;

namespace BloxCode.Core;

/// <summary>
/// A program of its own that the Tools page offers. Blox Code only fetches it: the file comes from the program's own
/// repository, checked against what GitHub recorded, and from then on it installs, updates and removes itself.
/// Texts in English; the page translates them.
/// </summary>
public sealed record Companion(string Id, string Name, string Repository, string Description, string? Warning)
{
    public static IReadOnlyList<Companion> All { get; } = new Companion[]
    {
        new("BloxTurbo", "Blox Turbo", "singularityscripts-collab/blox-turbo",
            L.K("Makes the PC lighter: cleaning, what opens with Windows, disk space and a mode for playing."), null),
        new("BloxContas", "Blox Contas", "singularityscripts-collab/blox-contas",
            L.K("Keeps several Roblox accounts, each in its own place. It can cost you the accounts: read the warning."),
            L.K("It keeps several accounts, and can open them at the same time if you turn that on. Roblox names several windows at once among the things that break its rules: it can suspend or ban the accounts, for good.\n\nThe risk is real, and nobody here can undo a ban. Don't use accounts you can't lose.")),
    };

    /// <summary>Where it installs itself.</summary>
    public string Executable => Paths.IsXdg ? Path.Combine(Paths.Home, ".local", "bin", Id + ".exe") : Path.Combine(Paths.LocalAppData, Id, Id + ".exe");

    public bool IsInstalled => File.Exists(Executable);

    public bool Open()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Executable) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(Executable) })?.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            Logger.Warn("Companion::Open", $"{Id}: {ex.Message}");
            return false;
        }
    }

    // What is going on with each, whatever page is open. Only touched on the interface's thread.
    private static readonly Dictionary<string, int> Going = new();
    private static readonly Dictionary<string, string> Problems = new();

    /// <summary>How far its download is, 0 to 100; null when none is going on.</summary>
    public int? Progress => Going.TryGetValue(Id, out int percent) ? percent : null;

    /// <summary>Why the last download didn't work, in words for the screen.</summary>
    public string? Problem => IsInstalled ? null : Problems.GetValueOrDefault(Id);

    /// <summary>One of them moved on: see <see cref="Progress"/>, <see cref="Problem"/> and <see cref="IsInstalled"/>.</summary>
    public static event Action<Companion>? Changed;

    /// <summary>Fetches it in the background, once at a time. Called on the interface's thread.</summary>
    public async Task GetAsync(HttpClient http)
    {
        if (!Going.TryAdd(Id, 0))
            return;
        Problems.Remove(Id);
        Changed?.Invoke(this);
        try
        {
            await InstallAsync(http, new Progress<int>(percent =>
            {
                if (!Going.ContainsKey(Id))
                    return;   // Said after the end.
                Going[Id] = percent;
                Changed?.Invoke(this);
            }), CancellationToken.None);
        }
        catch (Exception ex)
        {
            Logger.Warn("Companion::Get", $"{Id}: {ex.Message}");
            Problems[Id] = Explain(ex);
        }
        finally
        {
            Going.Remove(Id);
            Changed?.Invoke(this);
        }
    }

    /// <summary>Downloads the latest version and lets it install itself; it opens when it is done.</summary>
    /// <param name="progress">From 0 to 100.</param>
    public async Task InstallAsync(HttpClient http, IProgress<int> progress, CancellationToken ct)
    {
        var release = await Updater.LatestAsync(http, Repository, Id + ".exe", TimeSpan.FromSeconds(15), null, ct) ?? throw new NotOutException();
        int last = -1;
        string file = await Updater.DownloadAsync(http, release, new Relay(p =>
        {
            int percent = (int)(100 * p.Done / p.Total);
            if (percent != last)
                progress.Report(last = percent);
        }), ct, Id);
        try
        {
            using var installer = Process.Start(new ProcessStartInfo(file) { UseShellExecute = false, ArgumentList = { "-install" } }) ?? throw new NotInstalledException();
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromMinutes(2));
            // It copies itself into place, starts that copy and closes.
            try { await installer.WaitForExitAsync(limit.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            if (!IsInstalled)
                throw new NotInstalledException();
            Logger.Info("Companion::Install", $"{Id} {release.Version} installed");
        }
        finally
        {
            // Windows, or the antivirus, may hold it for a moment after it closes. What stays goes on a later start.
            for (int i = 0; i < 10 && File.Exists(file); i++)
                try { File.Delete(file); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { await Task.Delay(200, CancellationToken.None); }
        }
    }

    public static string Explain(Exception ex) => ex switch
    {
        NotOutException or HttpRequestException { StatusCode: HttpStatusCode.NotFound } => L.T("It isn't out yet. Try again another day."),
        NotInstalledException or System.ComponentModel.Win32Exception => L.T("It was downloaded but didn't install. Try again."),
        _ => Updater.Explain(ex),
    };

    private sealed class NotOutException : Exception { public NotOutException() : base("No release") { } }
    private sealed class NotInstalledException : Exception { public NotInstalledException() : base("Not installed") { } }

    /// <summary>On the download's own thread: Progress would post one message for each piece.</summary>
    private sealed class Relay(Action<(long Done, long Total)> report) : IProgress<(long Done, long Total)>
    {
        public void Report((long Done, long Total) value) => report(value);
    }
}

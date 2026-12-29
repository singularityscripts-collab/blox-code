using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using BloxCode.Core;
using BloxCode.UI;

/// <summary>The parts of the Tools page that need real windows and real sound, tried on a stand-in for Roblox.</summary>
internal static class LiveTools
{
    // A window that plays a very quiet sound over and over, so it has a slider in the mixer.
    private const string Script = """
        Add-Type -AssemblyName System.Windows.Forms, System.Drawing
        $f = New-Object System.Windows.Forms.Form; $f.Text = 'BloxCodeTeste'; $f.Size = '900,600'; $f.StartPosition = 'CenterScreen'; $f.BackColor = 'DarkSlateGray'
        $p = New-Object System.Media.SoundPlayer $env:BLOXCODE_TONE; $f.Add_Shown({ $f.Activate(); $p.PlayLooping() }); [void]$f.ShowDialog()
        """;

    public static void Run(string sandbox, Action<bool, string> expect)
    {
        // It would lower and mute a real one too.
        expect(MultiInstance.RunningPlayers() == 0, "feche o Roblox antes deste teste");
        string shell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), fake = Path.Combine(sandbox, "RobloxPlayerBeta.exe");
        File.Copy(shell, fake, overwrite: true);
        byte[] tone = Audio.LeftRightTone();
        for (int i = 44; i + 1 < tone.Length; i += 2)
            BitConverter.TryWriteBytes(tone.AsSpan(i), (short)(BitConverter.ToInt16(tone, i) / 60));
        string wav = Path.Combine(sandbox, "tom.wav");
        File.WriteAllBytes(wav, tone);

        Process Start(string exe)
        {
            var info = new ProcessStartInfo(exe) { ArgumentList = { "-NoProfile", "-STA", "-Command", Script }, UseShellExecute = false, CreateNoWindow = true };
            info.Environment["BLOXCODE_TONE"] = wav;
            return Process.Start(info)!;
        }

        Exception? error = null;
        var ui = new Thread(() =>
        {
            Process? roblox = null, guide = null, second = null;
            try
            {
                // Only its styles: started for real, it would open the menu.
                var hooks = Dispatcher.CurrentDispatcher.Hooks;
                void Drop(object? s, DispatcherHookEventArgs e) => e.Operation.Abort();
                hooks.OperationPosted += Drop;
                var app = new BloxCode.App();
                hooks.OperationPosted -= Drop;
                app.InitializeComponent();
                ThemeManager.Apply(AppTheme.Dark);
                Tools.Update(d => (d.Bar.On, d.Bar.Corner, d.RobloxVolume, d.MuteInBackground) = (true, BarCorner.TopRight, 35, true));
                roblox = Start(fake);
                using var companion = new PlayCompanion();
                PlayBar? Bar() => (PlayBar?)typeof(PlayCompanion).GetField("_bar", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(companion);

                expect(Until(() => Bar() is { IsVisible: true }, 20), $"a barrinha não apareceu; na frente está o processo {FixedWindows.Foreground().Pid}, o falso é o {roblox.Id}");
                expect(Until(() => Audio.Volume(new[] { roblox.Id }) is { } v && Math.Abs(v.Volume - 0.35) < 0.01 && !v.Muted, 10), $"volume: {Audio.Volume(new[] { roblox.Id })}");
                expect(FixedWindows.Foreground().Pid == roblox.Id, "a barrinha tomou o teclado do jogo");
                Shoot(Path.Combine(Path.GetTempPath(), "bloxcode-barra.png"));

                var game = FixedWindows.Foreground().Window;
                IntPtr Handle() => new System.Windows.Interop.WindowInteropHelper(Bar()!).Handle;
                var barHandle = Handle();   // Asked here: the window answers only to its own thread.
                // How far the bar is from its corner of the game, in pixels.
                int Off()
                {
                    GetWindowRect(barHandle, out var bar);
                    var inside = FixedWindows.Inside(game)!.Value;
                    var place = PlayBar.Place(inside, bar.Right - bar.Left, bar.Bottom - bar.Top, BarCorner.TopRight);
                    return Math.Max(Math.Abs(place.X - bar.Left), Math.Abs(place.Y - bar.Top));
                }
                expect(!FixedWindows.IsOnTop(Handle()) && InFront(Handle(), game) && Off() < 2, "a barrinha não está logo acima do jogo");
                // Dragged: looked at a frame after each step.
                GetWindowRect(game, out var from);
                var behind = new List<int>();
                var drag = Task.Run(() =>
                {
                    for (int i = 1; i <= 60; i++)
                    {
                        SetWindowPos(game, 0, from.Left - i * 4, from.Top + i, 0, 0, 0x1 | 0x4 | 0x10);
                        Thread.Sleep(16);
                        behind.Add(Off());
                    }
                });
                expect(Until(() => drag.IsCompleted, 10), "não arrastou");
                drag.GetAwaiter().GetResult();
                Console.WriteLine($"      arrastando: certa em {behind.Count(o => o < 2)} de {behind.Count} passos, no pior a {behind.Max()} pontos");
                expect(behind.Count(o => o < 2) >= 48 && Off() < 2, "a barrinha ficou para trás");

                double Weigh()
                {
                    var me = Process.GetCurrentProcess();
                    var spent = me.TotalProcessorTime;
                    Thread.Sleep(0);
                    Until(() => false, 6);
                    me.Refresh();
                    return (me.TotalProcessorTime - spent).TotalMilliseconds / 6;
                }
                Weigh();   // The first seconds are the program warming up.
                double with = Weigh();
                Tools.Update(d => (d.Bar.On, d.RobloxVolume, d.MuteInBackground) = (false, null, false));
                double without = Weigh();
                Tools.Update(d => (d.Bar.On, d.RobloxVolume, d.MuteInBackground) = (true, 35, true));
                Console.WriteLine($"      peso: {with:0.0} ms de processador por segundo com a barrinha e o som, {without:0.0} sem");
                // Run with DOTNET_TieredCompilation=0: otherwise .NET still improving its own code drowns what the bar costs.
                expect(Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") != "0" || with - without < 40, $"a barrinha pesa {with - without:0.0} ms por segundo");
                expect(Until(() => Bar() is { IsVisible: true }, 4), $"a barrinha não voltou; na frente está o processo {FixedWindows.Foreground().Pid} ({Process.GetProcessById(FixedWindows.Foreground().Pid).ProcessName}), o falso é o {roblox.Id}");

                guide = Start(shell);
                expect(Until(() => FixedWindows.Foreground().Pid == guide.Id, 20), $"a segunda janela não veio para a frente; está o processo {FixedWindows.Foreground().Pid} ({Process.GetProcessById(FixedWindows.Foreground().Pid).ProcessName}), o falso é o {roblox.Id}");
                expect(Until(() => Audio.Volume(new[] { roblox.Id }) is { Muted: true }, 5) && Tools.Current.MutedNow, "não ficou mudo ao trocar de janela");
                // The bar stays with the game, under the window that came over it. That one is moved aside, so both are seen.
                var ahead = FixedWindows.Foreground().Window;
                expect(InFront(ahead, Handle()) && InFront(Handle(), game) && !FixedWindows.IsOnTop(Handle()), "a barrinha ficou por cima de outra janela");
                SetWindowPos(ahead, 0, 40, 40, 500, 300, 0x4 | 0x10);
                Until(() => false, 2);   // The clock goes round meanwhile.
                expect(Bar() is { IsVisible: true } && InFront(ahead, Handle()) && InFront(Handle(), game) && Off() < 2, "a barrinha saiu do jogo com outro programa na frente");
                ShowWindow(game, 6);
                expect(Until(() => Bar() is { IsVisible: false }, 1), "a barrinha ficou na tela com o jogo minimizado");
                ShowWindow(game, 4);     // Back, without coming to the front.
                expect(Until(() => Bar() is { IsVisible: true }, 3) && Off() < 2, "a barrinha não voltou com o jogo");
                // Minimizing sent the game behind everything on this PC: right under the other window again, to be the next one in front.
                foreach (var window in new[] { game, ahead })
                    foreach (int over in new[] { -1, -2 })
                        SetWindowPos(window, over, 0, 0, 0, 0, 0x1 | 0x2 | 0x10);
                SetForegroundWindow(ahead);
                expect(Audio.Volume(new[] { guide.Id }) is not { Muted: true }, "calou o programa errado");

                var open = FixedWindows.List().FirstOrDefault(w => w.Pid == guide.Id);
                expect(open is not null && FixedWindows.List().All(w => w.Pid != roblox.Id), "lista de janelas errada");
                var fixedWindow = new FixedWindow { Handle = open!.Handle, Pid = open.Pid, Title = open.Title };
                expect(FixedWindows.Fix(fixedWindow) && FixedWindows.SetOpacity(fixedWindow, 60) && fixedWindow.AddedLayer, "não fixou a janela");
                FixedWindows.Release(fixedWindow);
                expect(!fixedWindow.AddedLayer && !FixedWindows.IsOnTop(open.Handle), "não soltou a janela");
                fixedWindow.WasOnTop = true;   // As if it kept itself over the others before.
                expect(FixedWindows.Fix(fixedWindow), "não fixou de novo");
                FixedWindows.Release(fixedWindow);
                expect(FixedWindows.IsOnTop(open.Handle), "tirou da frente uma janela que já ficava na frente");

                // Another Roblox opened while the sound is off, and left again for the guide.
                second = Start(fake);
                expect(Until(() => FixedWindows.Foreground().Pid == second.Id, 20), $"o segundo Roblox não veio para a frente; está o processo {FixedWindows.Foreground().Pid} ({Process.GetProcessById(FixedWindows.Foreground().Pid).ProcessName})");
                expect(Until(() => Audio.Volume(new[] { roblox.Id }) is { Muted: false }, 5), "o som não voltou com o segundo Roblox");
                guide.Kill();
                guide = Start(shell);
                expect(Until(() => FixedWindows.Foreground().Pid == guide.Id, 20) && Until(() => Audio.Volume(new[] { roblox.Id }) is { Muted: true } && Audio.Volume(new[] { second.Id }) is { Muted: true }, 5), "um dos dois Roblox ficou com som");
                second.Kill();

                // Notices that wait for an answer don't cover each other; a plain one goes away for the next.
                var shown = (List<ToastWindow>)typeof(ToastWindow).GetField("Shown", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
                foreach (string title in new[] { "Um", "Dois", "Três" })
                    ToastWindow.Show(new Notice(title, "Texto", Button: "Voltar", Run: () => { }));
                ToastWindow.Show(new Notice("Simples", "Texto"));
                ToastWindow.Show(new Notice("Quatro", "Texto", Button: "Voltar", Run: () => { }));
                Until(() => false, 1);
                expect(shown.Count == 4, $"{shown.Count} avisos na tela");
                for (int i = 1; i < shown.Count; i++)
                    expect(shown[i - 1].Top + shown[i - 1].ActualHeight <= shown[i].Top + 1, $"o aviso {i} cobre o {i + 1}");
                foreach (var toast in shown.ToList())
                    toast.Close();

                guide.Kill();
                expect(Until(() => FixedWindows.Foreground().Pid == roblox.Id, 8), $"o falso não voltou para a frente; está o processo {FixedWindows.Foreground().Pid} ({Process.GetProcessById(FixedWindows.Foreground().Pid).ProcessName})");
                expect(Until(() => Audio.Volume(new[] { roblox.Id }) is { Muted: false }, 5) && !Tools.Current.MutedNow, "o som não voltou");

                Console.WriteLine($"      microfone: {Audio.Default(microphone: true)}; saída: {Audio.Default(microphone: false)}");
                if (Audio.Default(microphone: true) is not null)
                    using (var level = new Audio.MicrophoneLevel())
                    {
                        float loudest = 0;
                        Until(() => { loudest = Math.Max(loudest, level.Peak); return false; }, 2);
                        Console.WriteLine($"      nível ouvido: {loudest:0.0000}");
                    }
            }
            catch (Exception ex) { error = ex; }
            finally
            {
                foreach (var process in new[] { roblox, guide, second })
                    if (process is { HasExited: false })
                        process.Kill();
                File.Delete(Tools.FilePath);
            }
        }) { IsBackground = true };
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        expect(ui.Join(TimeSpan.FromSeconds(150)), "não terminou em 150 s");
        if (error is not null)
            throw error;
    }

    /// <summary>Waits with the interface alive.</summary>
    private static bool Until(Func<bool> done, int seconds)
    {
        for (var t = Stopwatch.StartNew(); t.Elapsed.TotalSeconds < seconds;)
        {
            if (done())
                return true;
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
        return done();
    }

    private struct Edges { public int Left, Top, Right, Bottom; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Edges edges);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int how);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint which);

    private static bool InFront(IntPtr one, IntPtr other)
    {
        for (var next = one; next != IntPtr.Zero; next = GetWindow(next, 2))
            if (next == other)
                return one != other;
        return false;
    }

    private static void Shoot(string path)
    {
        if (FixedWindows.Inside(FixedWindows.Foreground().Window) is not { } area)
            return;
        using var picture = new System.Drawing.Bitmap(area.Right - area.Left, area.Bottom - area.Top);
        using (var g = System.Drawing.Graphics.FromImage(picture))
            g.CopyFromScreen(area.Left, area.Top, 0, 0, picture.Size);
        picture.Save(path);
    }
}

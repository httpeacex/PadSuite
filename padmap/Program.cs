using System.Runtime.InteropServices;

namespace PadMap;

internal static class Program
{
    [DllImport("kernel32.dll")] private static extern bool AttachConsole(int dwProcessId);

    [STAThread]
    private static int Main(string[] args)
    {
        string profilePath = ArgValue(args, "--profile")
                             ?? Path.Combine(AppContext.BaseDirectory, "profile.json");

        if (args.Contains("--headless"))
            return Headless(profilePath, ArgValue(args, "--log"));

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm(profilePath));
        return 0;
    }

    private static string? ArgValue(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    // Runs the mapping engine without a window (also how the automated test drives it).
    private static int Headless(string profilePath, string? logPath)
    {
        AttachConsole(-1);
        logPath ??= Path.Combine(Path.GetDirectoryName(Path.GetFullPath(profilePath))!, "padmap.log");

        var profile = Profile.Load(profilePath);
        using var engine = new Engine();
        using var log = new StreamWriter(logPath, false) { AutoFlush = true };

        void Line(string s) { log.WriteLine(s); Console.WriteLine(s); }

        engine.Start(profile);
        Line($"headless start. profile={profilePath} binds={profile.Binds.Count}");

        var stop = new ManualResetEventSlim(false);
        Console.CancelKeyPress += (_, a) => { a.Cancel = true; stop.Set(); };

        while (!stop.Wait(500))
        {
            var g = engine.Last;
            Line($"slot={engine.Slot} connected={engine.Connected} btn=0x{g.wButtons:X4} " +
                 $"LT={g.bLeftTrigger} RT={g.bRightTrigger} LX={g.sThumbLX} LY={g.sThumbLY} RX={g.sThumbRX} RY={g.sThumbRY}");
        }

        engine.Stop();
        Line("stopped.");
        return 0;
    }
}

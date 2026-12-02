using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using KbmPad;

namespace KbmPad;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Contains("--selftest"))
            return SelfTest();

        string cfgPath = args.Length > 0 && !args[0].StartsWith('-')
            ? args[0]
            : Path.Combine(AppContext.BaseDirectory, "config.ini");

        Config cfg;
        try { cfg = ConfigLoader.Load(cfgPath); }
        catch (Exception e) { Console.Error.WriteLine("config error: " + e.Message); return 2; }

        cfg.AllowInjected = args.Contains("--allow-injected");

        using var client = new ViGEmClient();
        var pad = client.CreateXbox360Controller();
        pad.Connect();

        var state = new InputState();
        using var hooks = new Hooks(cfg, state);
        try { hooks.Install(); }
        catch (Exception e) { Console.Error.WriteLine(e.Message); return 3; }

        uint mainTid = Native.GetCurrentThreadId();

        Console.WriteLine("KbmPad up. Virtual Xbox 360 pad plugged in.");
        Console.WriteLine($"  config: {cfgPath}");
        Console.WriteLine("  toggle emulation: F12   exit: F11");
        Console.WriteLine("  started OFF. Press the toggle to begin. Aim with RMB per default.");
        Console.Out.Flush();

        var feeder = new Thread(() =>
        {
            while (true)
            {
                bool quit;
                lock (state.Lock) quit = state.Quit;
                if (quit) break;

                bool emulating;
                lock (state.Lock) emulating = state.Emulating;

                if (emulating) Mapping.Apply(pad, cfg, state);
                else { Mapping.Neutral(pad); lock (state.Lock) { state.Dx = 0; state.Dy = 0; } }

                Thread.Sleep(cfg.TickMs);
            }
            Native.PostThreadMessageW(mainTid, WM_QUIT, 0, 0);
        }) { IsBackground = true };
        feeder.Start();

        Native.MSG msg;
        while (Native.GetMessageW(out msg, 0, 0, 0) > 0)
        {
            Native.TranslateMessage(ref msg);
            Native.DispatchMessageW(ref msg);
        }

        lock (state.Lock) state.Quit = true;
        feeder.Join(500);

        pad.Disconnect();
        Console.WriteLine("bye.");
        return 0;
    }

    private static int SelfTest()
    {
        try
        {
            using var client = new ViGEmClient();
            var pad = client.CreateXbox360Controller();
            pad.Connect();
            Thread.Sleep(200);
            pad.SetAxisValue(Nefarius.ViGEm.Client.Targets.Xbox360.Xbox360Axis.LeftThumbX, 12345);
            pad.SubmitReport();
            Thread.Sleep(100);
            pad.Disconnect();
            Console.WriteLine("selftest OK: virtual Xbox 360 pad created, fed and removed.");
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("selftest FAILED: " + e);
            return 1;
        }
    }

    private const uint WM_QUIT = 0x12;
}

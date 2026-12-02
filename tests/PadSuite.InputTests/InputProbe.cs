using System.Reflection;
using System.Runtime.InteropServices;
using PadSuite;

internal static class InputProbe
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    internal static nint Key(KbHooks hooks, int message, int vk, uint flags = 0)
        => Invoke(hooks, "KbProc", message, new KbNative.KBDLLHOOKSTRUCT { vkCode = (uint)vk, flags = flags });

    internal static nint Mouse(KbHooks hooks, int message, int x = 100, int y = 100, uint flags = 0, uint data = 0)
        => Invoke(hooks, "MsProc", message, new KbNative.MSLLHOOKSTRUCT
            { pt = new KbNative.POINT { X = x, Y = y }, flags = flags, mouseData = data });

    private static nint Invoke<T>(KbHooks hooks, string method, int message, T packet) where T : struct
    {
        nint memory = Marshal.AllocHGlobal(Marshal.SizeOf<T>());
        try
        {
            Marshal.StructureToPtr(packet, memory, false);
            return (nint)typeof(KbHooks).GetMethod(method, PrivateInstance)!.Invoke(hooks,
                new object[] { 0, (nint)message, memory })!;
        }
        finally { Marshal.FreeHGlobal(memory); }
    }

    internal static void Ini(string text, Action<KbConfig> test)
    {
        string path = Path.Combine(Path.GetTempPath(), $"padsuite_input_{Guid.NewGuid():N}.ini");
        try { File.WriteAllText(path, text); test(KbConfigLoader.Load(path)); }
        finally { File.Delete(path); }
    }

    internal static void RoundTrip(KbConfig config, Action<KbConfig> test)
    {
        string path = Path.Combine(Path.GetTempPath(), $"padsuite_roundtrip_{Guid.NewGuid():N}.ini");
        try { KbConfigLoader.Save(config, path); test(KbConfigLoader.Load(path)); }
        finally { File.Delete(path); }
    }
}

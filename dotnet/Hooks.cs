using System.Runtime.InteropServices;
using KbmPad;

namespace KbmPad;

/// <summary>Global low-level keyboard + mouse hooks; updates a shared InputState.</summary>
public sealed class Hooks : IDisposable
{
    private readonly Config _cfg;
    private readonly InputState _st;

    // Keep delegates rooted: GC must not collect the callbacks while hooks are installed.
    private Native.HookProc? _kbProc, _msProc;
    private nint _kbHook, _msHook;
    private Native.POINT _last;
    private bool _haveLast;
    private readonly bool[] _suppressedKeys = new bool[256];
    private readonly bool[] _suppressedMouse = new bool[5];
    private int _toggleHeldSource;

    public Hooks(Config cfg, InputState st) { _cfg = cfg; _st = st; }

    private static bool SourceMatches(int expected, int actual)
    {
        if (expected == actual) return true;
        if (expected is 0x10 or 0x11 or 0x12)
        {
            int left = 0xA0 + (expected - 0x10) * 2;
            return actual == left || actual == left + 1;
        }
        return false;
    }

    private bool ShouldConsume(int source)
    {
        if (!_st.Emulating) return false;
        return Src.IsMouse(source)
            ? _cfg.MouseConsumed[Src.MouseIndex(source)]
            : (source > 0 && source < 256 && _cfg.Consumed[source]);
    }

    public void Install()
    {
        _kbProc = KbProc;
        _msProc = MsProc;
        nint hMod = Native.GetModuleHandleW(null);

        _kbHook = Native.SetWindowsHookExW(Native.WH_KEYBOARD_LL, _kbProc, hMod, 0);
        _msHook = Native.SetWindowsHookExW(Native.WH_MOUSE_LL, _msProc, hMod, 0);

        if (_kbHook == 0 || _msHook == 0)
            throw new Exception($"SetWindowsHookEx failed: {Marshal.GetLastWin32Error()}");
    }

    private nint KbProc(int code, nint wParam, nint lParam)
    {
        if (code == Native.HC_ACTION)
        {
            var k = Marshal.PtrToStructure<Native.KBDLLHOOKSTRUCT>(lParam);
            int vk = (int)k.vkCode;
            bool injected = (k.flags & Native.LLKHF_INJECTED) != 0;
            bool ignoreInjected = injected && !_cfg.AllowInjected;
            int msg = (int)wParam;
            bool down = msg == Native.WM_KEYDOWN || msg == Native.WM_SYSKEYDOWN;
            bool up = msg == Native.WM_KEYUP || msg == Native.WM_SYSKEYUP;

            if (!ignoreInjected && vk > 0 && vk < 256)
            {
                if (up)
                {
                    lock (_st.Lock)
                    {
                        if (_toggleHeldSource == vk) { _toggleHeldSource = 0; return 1; }
                    }
                }
                if (_cfg.ToggleKey != Src.None && SourceMatches(_cfg.ToggleKey, vk) && down)
                {
                    bool fire = false, on = false;
                    lock (_st.Lock)
                    {
                        if (_toggleHeldSource == 0)
                        {
                            _toggleHeldSource = vk;
                            _st.Emulating = !_st.Emulating;
                            on = _st.Emulating;
                            fire = true;
                        }
                    }
                    if (fire) Console.WriteLine(on ? "[emulation ON]" : "[emulation OFF]");
                    return 1;
                }
                if (_cfg.StopKey != Src.None && SourceMatches(_cfg.StopKey, vk) && down)
                {
                    lock (_st.Lock) _st.Quit = true;
                    return 1;
                }
                lock (_st.Lock)
                {
                    if (down)
                    {
                        bool wasDown = _st.Key[vk];
                        _st.Key[vk] = true;
                        if (!wasDown) _suppressedKeys[vk] = ShouldConsume(vk);
                        if (_suppressedKeys[vk]) return 1;
                    }
                    else if (up)
                    {
                        _st.Key[vk] = false;
                        if (_suppressedKeys[vk]) { _suppressedKeys[vk] = false; return 1; }
                    }
                }
            }
        }
        return Native.CallNextHookEx(_kbHook, code, wParam, lParam);
    }

    private nint MsProc(int code, nint wParam, nint lParam)
    {
        if (code == Native.HC_ACTION)
        {
            var m = Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(lParam);
            int msg = (int)wParam;

            int idx = -1;
            bool isDown = false, isUp = false;
            switch (msg)
            {
                case Native.WM_LBUTTONDOWN: idx = 0; isDown = true; break;
                case Native.WM_LBUTTONUP:   idx = 0; isUp = true; break;
                case Native.WM_RBUTTONDOWN: idx = 1; isDown = true; break;
                case Native.WM_RBUTTONUP:   idx = 1; isUp = true; break;
                case Native.WM_MBUTTONDOWN: idx = 2; isDown = true; break;
                case Native.WM_MBUTTONUP:   idx = 2; isUp = true; break;
                case Native.WM_XBUTTONDOWN:
                    idx = ((m.mouseData >> 16) == Native.XBUTTON1) ? 3 : 4;
                    isDown = true;
                    break;
                case Native.WM_XBUTTONUP:
                    idx = ((m.mouseData >> 16) == Native.XBUTTON1) ? 3 : 4;
                    isUp = true;
                    break;
            }

            lock (_st.Lock)
            {
                if (msg == Native.WM_MOUSEMOVE)
                {
                    if (_haveLast) { _st.Dx += m.pt.X - _last.X; _st.Dy += m.pt.Y - _last.Y; }
                    _last = m.pt; _haveLast = true;
                }
                else if (idx >= 0)
                {
                    int source = Src.MouseL + idx;
                    if (isUp && _toggleHeldSource == source) { _toggleHeldSource = 0; return 1; }
                    if (_cfg.ToggleKey == source && isDown)
                    {
                        if (_toggleHeldSource == 0)
                        {
                            _toggleHeldSource = source;
                            _st.Emulating = !_st.Emulating;
                            Console.WriteLine(_st.Emulating ? "[emulation ON]" : "[emulation OFF]");
                        }
                        return 1;
                    }
                    if (_cfg.StopKey == source && isDown)
                    {
                        _st.Quit = true;
                        return 1;
                    }
                    if (isDown)
                    {
                        bool wasDown = _st.Mouse[idx];
                        _st.Mouse[idx] = true;
                        if (!wasDown) _suppressedMouse[idx] = ShouldConsume(source);
                        if (_suppressedMouse[idx]) return 1;
                    }
                    else if (isUp)
                    {
                        _st.Mouse[idx] = false;
                        if (_suppressedMouse[idx]) { _suppressedMouse[idx] = false; return 1; }
                    }
                }
            }
        }
        return Native.CallNextHookEx(_msHook, code, wParam, lParam);
    }

    public void Dispose()
    {
        if (_kbHook != 0) { Native.UnhookWindowsHookEx(_kbHook); _kbHook = 0; }
        if (_msHook != 0) { Native.UnhookWindowsHookEx(_msHook); _msHook = 0; }
    }
}

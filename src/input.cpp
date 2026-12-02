#include "input.hpp"
#include <cstdio>
#include <cstdlib>

namespace {
HHOOK       g_kbHook = nullptr;
HHOOK       g_msHook = nullptr;
Config*     g_cfg    = nullptr;
InputState* g_st     = nullptr;
POINT       g_last{0, 0};
bool        g_haveLast = false;
bool        g_suppressedKeys[256] = {};
bool        g_suppressedMouse[5] = {};
int         g_toggleHeldSource = 0;

bool SourceMatches(int expected, int actual) {
    if (expected == actual) return true;
    if (expected == 0x10 || expected == 0x11 || expected == 0x12) {
        int left = 0xA0 + (expected - 0x10) * 2;
        return actual == left || actual == left + 1;
    }
    return false;
}

bool ShouldConsume(int source) {
    if (!g_st->emulating.load()) return false;
    return IsMouseSource(source)
        ? g_cfg->mouseConsumed[MouseIndex(source)]
        : (source > 0 && source < 256 && g_cfg->consumed[source]);
}

LRESULT CALLBACK KbProc(int code, WPARAM wParam, LPARAM lParam) {
    if (code == HC_ACTION && g_cfg && g_st) {
        auto* k = (KBDLLHOOKSTRUCT*)lParam;
        int  vk       = (int)k->vkCode;
        bool injected = (k->flags & LLKHF_INJECTED) != 0;
        bool down     = (wParam == WM_KEYDOWN || wParam == WM_SYSKEYDOWN);
        bool up       = (wParam == WM_KEYUP   || wParam == WM_SYSKEYUP);

        if (!injected && vk > 0 && vk < 256) {
            if (up && g_toggleHeldSource == vk) {
                g_toggleHeldSource = 0;
                return 1;
            }
            if (g_cfg->toggleKey != SRC_NONE && SourceMatches(g_cfg->toggleKey, vk) && down) {
                if (g_toggleHeldSource == 0) {
                    g_toggleHeldSource = vk;
                    bool on = !g_st->emulating.load();
                    g_st->emulating.store(on);
                    std::printf("[emulation %s]\n", on ? "ON" : "OFF");
                    std::fflush(stdout);
                }
                return 1;
            }
            if (g_cfg->stopKey != SRC_NONE && SourceMatches(g_cfg->stopKey, vk) && down) {
                g_st->quit.store(true);
                return 1;
            }
            if (down) {
                bool wasDown = g_st->key[vk].exchange(true);
                if (!wasDown) g_suppressedKeys[vk] = ShouldConsume(vk);
                if (g_suppressedKeys[vk]) return 1;
            } else if (up) {
                g_st->key[vk].store(false);
                if (g_suppressedKeys[vk]) {
                    g_suppressedKeys[vk] = false;
                    return 1;
                }
            }
        }
    }
    return CallNextHookEx(g_kbHook, code, wParam, lParam);
}

LRESULT CALLBACK MsProc(int code, WPARAM wParam, LPARAM lParam) {
    if (code == HC_ACTION && g_cfg && g_st) {
        auto* m = (MSLLHOOKSTRUCT*)lParam;

        int idx = -1;
        bool isDown = false, isUp = false;
        switch (wParam) {
            case WM_MOUSEMOVE:
                if (g_haveLast) {
                    g_st->dx.fetch_add(m->pt.x - g_last.x);
                    g_st->dy.fetch_add(m->pt.y - g_last.y);
                }
                g_last = m->pt;
                g_haveLast = true;
                break;
            case WM_LBUTTONDOWN: idx = 0; isDown = true; break;
            case WM_LBUTTONUP:   idx = 0; isUp = true; break;
            case WM_RBUTTONDOWN: idx = 1; isDown = true; break;
            case WM_RBUTTONUP:   idx = 1; isUp = true; break;
            case WM_MBUTTONDOWN: idx = 2; isDown = true; break;
            case WM_MBUTTONUP:   idx = 2; isUp = true; break;
            case WM_XBUTTONDOWN:
                idx = (HIWORD(m->mouseData) == XBUTTON1) ? 3 : 4;
                isDown = true;
                break;
            case WM_XBUTTONUP:
                idx = (HIWORD(m->mouseData) == XBUTTON1) ? 3 : 4;
                isUp = true;
                break;
            default: break;
        }

        if (idx >= 0) {
            int source = SRC_MOUSE_L + idx;
            if (isUp && g_toggleHeldSource == source) {
                g_toggleHeldSource = 0;
                return 1;
            }
            if (g_cfg->toggleKey == source && isDown) {
                if (g_toggleHeldSource == 0) {
                    g_toggleHeldSource = source;
                    bool on = !g_st->emulating.load();
                    g_st->emulating.store(on);
                    std::printf("[emulation %s]\n", on ? "ON" : "OFF");
                    std::fflush(stdout);
                }
                return 1;
            }
            if (g_cfg->stopKey == source && isDown) {
                g_st->quit.store(true);
                return 1;
            }
            if (isDown) {
                bool wasDown = g_st->mouse[idx].exchange(true);
                if (!wasDown) g_suppressedMouse[idx] = ShouldConsume(source);
                if (g_suppressedMouse[idx]) return 1;
            } else if (isUp) {
                g_st->mouse[idx].store(false);
                if (g_suppressedMouse[idx]) {
                    g_suppressedMouse[idx] = false;
                    return 1;
                }
            }
        }
    }
    return CallNextHookEx(g_msHook, code, wParam, lParam);
}
} // namespace

void InstallHooks(Config* cfg, InputState* st, DWORD /*mainThreadId*/) {
    g_cfg = cfg;
    g_st  = st;
    g_haveLast = false;

    HINSTANCE hInst = GetModuleHandleA(nullptr);
    g_kbHook = SetWindowsHookExA(WH_KEYBOARD_LL, KbProc, hInst, 0);
    g_msHook = SetWindowsHookExA(WH_MOUSE_LL,    MsProc, hInst, 0);

    if (!g_kbHook || !g_msHook) {
        std::fprintf(stderr, "SetWindowsHookEx failed: %lu\n", GetLastError());
        std::exit(3);
    }
}

void RemoveHooks() {
    if (g_kbHook) { UnhookWindowsHookEx(g_kbHook); g_kbHook = nullptr; }
    if (g_msHook) { UnhookWindowsHookEx(g_msHook); g_msHook = nullptr; }
}

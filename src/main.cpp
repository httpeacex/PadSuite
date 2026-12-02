#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <filesystem>
#include <thread>
#include <string>
#include <cstdio>
#include <exception>
#include "config.hpp"
#include "input.hpp"
#include "mapping.hpp"
#include "vigem.hpp"

namespace {

Config     g_cfg;
InputState g_state;

std::filesystem::path ExeDir() {
    wchar_t p[MAX_PATH];
    DWORD n = GetModuleFileNameW(nullptr, p, MAX_PATH);
    return std::filesystem::path(std::wstring(p, n)).parent_path();
}

std::filesystem::path ArgToPath(const char* arg) {
    int len = MultiByteToWideChar(CP_ACP, 0, arg, -1, nullptr, 0);
    if (len <= 0) return std::filesystem::path(arg);
    std::wstring w(len - 1, L'\0');
    MultiByteToWideChar(CP_ACP, 0, arg, -1, w.data(), len);
    return std::filesystem::path(w);
}

} // namespace

int main(int argc, char** argv) {
    SetConsoleOutputCP(CP_UTF8);

    std::filesystem::path cfgPath = (argc > 1) ? ArgToPath(argv[1]) : (ExeDir() / L"config.ini");

    try {
        g_cfg = LoadConfig(cfgPath);
    } catch (const std::exception& e) {
        std::fprintf(stderr, "config error: %s\n", e.what());
        return 2;
    }

    VirtualX360Pad pad;  // throws if ViGEmBus is missing

    DWORD mainTid = GetCurrentThreadId();
    InstallHooks(&g_cfg, &g_state, mainTid);

    std::printf("KbmPad up. Virtual Xbox 360 pad plugged in.\n");
    std::printf("  config: %s\n", cfgPath.u8string().c_str());
    std::printf("  toggle emulation: F12 (or your toggle_key)   exit: F11 (or stop_key)\n");
    std::printf("  started OFF. Press the toggle to begin. Aim with RMB per default.\n");
    std::fflush(stdout);

    std::thread feeder([&pad, mainTid]() {
        while (!g_state.quit.load()) {
            XUSB_REPORT r;
            if (g_state.emulating.load()) {
                r = BuildReport(g_cfg, g_state);
            } else {
                XUSB_REPORT_INIT(&r);
                g_state.dx.exchange(0);
                g_state.dy.exchange(0);
                g_state.stickRX = 0.0f;
                g_state.stickRY = 0.0f;
            }
            pad.Submit(r);
            Sleep(g_cfg.tickMs);
        }
        PostThreadMessageA(mainTid, WM_QUIT, 0, 0);
    });

    MSG msg;
    while (GetMessageA(&msg, nullptr, 0, 0)) {
        TranslateMessage(&msg);
        DispatchMessageA(&msg);
    }

    g_state.quit.store(true);
    feeder.join();
    RemoveHooks();
    std::printf("bye.\n");
    return 0;
}

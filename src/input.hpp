#pragma once
#include <windows.h>
#include <atomic>
#include "config.hpp"

// Shared between the hook thread (writer) and the feeder thread (reader).
// key/mouse are updated on every event, regardless of the emulation toggle,
// so a key held across a toggle cannot end up stuck.
struct InputState {
    std::atomic<bool> emulating{false};
    std::atomic<bool> quit{false};
    std::atomic<bool> key[256];
    std::atomic<bool> mouse[5];
    std::atomic<long> dx{0}, dy{0};   // accumulated mouse travel since last tick

    float stickRX = 0.0f;             // smoothing memory (feeder thread only)
    float stickRY = 0.0f;

    InputState() {
        for (auto& k : key)   k.store(false);
        for (auto& m : mouse) m.store(false);
    }
};

// Installs global low-level keyboard + mouse hooks. Calls exit(3) on failure.
void InstallHooks(Config* cfg, InputState* st, DWORD mainThreadId);
void RemoveHooks();

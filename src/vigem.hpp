#pragma once
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <ViGEm/Client.h>
#include <ViGEm/Common.h>
#include <stdexcept>
#include <string>
#include <cstdio>

// RAII wrapper over a ViGEm client + one emulated Xbox 360 pad.
// Requires the ViGEmBus driver at runtime; the target self-removes on destruction.
class VirtualX360Pad {
public:
    VirtualX360Pad() {
        client_ = vigem_alloc();
        if (!client_) throw std::runtime_error("vigem_alloc failed");

        auto err = vigem_connect(client_);
        if (!VIGEM_SUCCESS(err)) {
            vigem_free(client_); client_ = nullptr;
            throw std::runtime_error("vigem_connect failed: " + Hex(err) +
                                     " (is ViGEmBus installed?)");
        }

        pad_ = vigem_target_x360_alloc();
        err = vigem_target_add(client_, pad_);
        if (!VIGEM_SUCCESS(err)) {
            vigem_target_free(pad_); pad_ = nullptr;
            vigem_disconnect(client_); vigem_free(client_); client_ = nullptr;
            throw std::runtime_error("vigem_target_add failed: " + Hex(err));
        }
    }

    ~VirtualX360Pad() {
        if (pad_)    { vigem_target_remove(client_, pad_); vigem_target_free(pad_); }
        if (client_) { vigem_disconnect(client_); vigem_free(client_); }
    }

    VirtualX360Pad(const VirtualX360Pad&) = delete;
    VirtualX360Pad& operator=(const VirtualX360Pad&) = delete;

    void Submit(const XUSB_REPORT& r) { vigem_target_x360_update(client_, pad_, r); }

private:
    static std::string Hex(LONG e) {
        char b[16];
        std::snprintf(b, sizeof b, "0x%08lX", (unsigned long)e);
        return b;
    }
    PVIGEM_CLIENT client_ = nullptr;
    PVIGEM_TARGET pad_    = nullptr;
};

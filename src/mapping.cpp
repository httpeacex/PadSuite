#include "mapping.hpp"
#include <cmath>
#include <cstdlib>
#include <algorithm>

namespace {

float Clampf(float v, float lo, float hi) { return v < lo ? lo : (v > hi ? hi : v); }

SHORT ToAxis(float v) { return (SHORT)std::lround(Clampf(v, -1.0f, 1.0f) * 32767.0f); }

} // namespace

XUSB_REPORT BuildReport(const Config& c, InputState& st) {
    XUSB_REPORT r;
    XUSB_REPORT_INIT(&r);

    auto kdown = [&](int vk) -> bool {
        if (vk <= 0 || vk >= 256) return false;
        if (vk == 0x10 || vk == 0x11 || vk == 0x12) {
            int left = 0xA0 + (vk - 0x10) * 2;
            return st.key[vk].load() || st.key[left].load() || st.key[left + 1].load();
        }
        return st.key[vk].load();
    };
    auto pressed = [&](int src) -> bool {
        if (src == SRC_NONE) return false;
        return IsMouseSource(src) ? st.mouse[MouseIndex(src)].load() : kdown(src);
    };

    // --- left stick (digital) ---
    float lx = (kdown(c.lRight) ? 1.f : 0.f) - (kdown(c.lLeft) ? 1.f : 0.f);
    float ly = (kdown(c.lUp)    ? 1.f : 0.f) - (kdown(c.lDown) ? 1.f : 0.f);
    float len = std::sqrt(lx * lx + ly * ly);
    if (len > 1.0f) { lx /= len; ly /= len; }

    float mag = kdown(c.walkKey) ? 0.5f : 1.0f;
    SHORT lxs = ToAxis(lx * mag);
    SHORT lys = ToAxis(ly * mag);
    int dz = c.leftDeadzone * 32767 / 100;
    if (std::abs(lxs) < dz) lxs = 0;
    if (std::abs(lys) < dz) lys = 0;
    r.sThumbLX = lxs;
    r.sThumbLY = lys;

    // --- right stick ---
    float rx = (kdown(c.rRight) ? 1.f : 0.f) - (kdown(c.rLeft) ? 1.f : 0.f);
    float ry = (kdown(c.rUp)    ? 1.f : 0.f) - (kdown(c.rDown) ? 1.f : 0.f);

    bool aimActive = (c.mouseAimKey == SRC_NONE) || pressed(c.mouseAimKey);

    if (c.mouseEnabled && aimActive) {
        long dx = st.dx.exchange(0);
        long dy = st.dy.exchange(0);
        if (std::labs(dx) < c.mouseDeadzonePx) dx = 0;
        if (std::labs(dy) < c.mouseDeadzonePx) dy = 0;

        float range = (float)std::max(1, c.mouseRangePx);
        float tx = Clampf((float)dx * c.sensX / range, -1.0f, 1.0f);
        float ty = Clampf((float)(-dy) * c.sensY / range, -1.0f, 1.0f); // screen Y down -> stick up
        tx = std::copysign(std::pow(std::fabs(tx), c.curve), tx);
        ty = std::copysign(std::pow(std::fabs(ty), c.curve), ty);

        rx += tx;
        ry += ty;
        if (rx >  1.0f) rx =  1.0f;
        if (rx < -1.0f) rx = -1.0f;
        if (ry >  1.0f) ry =  1.0f;
        if (ry < -1.0f) ry = -1.0f;
    } else {
        st.dx.exchange(0);
        st.dy.exchange(0);
    }

    float s = Clampf(c.smooth, 0.0f, 1.0f);
    st.stickRX += (rx - st.stickRX) * s;
    st.stickRY += (ry - st.stickRY) * s;
    r.sThumbRX = ToAxis(st.stickRX);
    r.sThumbRY = ToAxis(st.stickRY);

    // --- buttons / triggers / dpad ---
    for (const auto& b : c.binds) {
        if (!pressed(b.source)) continue;
        switch (b.target) {
            case T_A:     r.wButtons |= XUSB_GAMEPAD_A;              break;
            case T_B:     r.wButtons |= XUSB_GAMEPAD_B;              break;
            case T_X:     r.wButtons |= XUSB_GAMEPAD_X;              break;
            case T_Y:     r.wButtons |= XUSB_GAMEPAD_Y;              break;
            case T_LB:    r.wButtons |= XUSB_GAMEPAD_LEFT_SHOULDER;  break;
            case T_RB:    r.wButtons |= XUSB_GAMEPAD_RIGHT_SHOULDER; break;
            case T_LS:    r.wButtons |= XUSB_GAMEPAD_LEFT_THUMB;     break;
            case T_RS:    r.wButtons |= XUSB_GAMEPAD_RIGHT_THUMB;    break;
            case T_START: r.wButtons |= XUSB_GAMEPAD_START;          break;
            case T_BACK:  r.wButtons |= XUSB_GAMEPAD_BACK;           break;
            case T_GUIDE: r.wButtons |= XUSB_GAMEPAD_GUIDE;          break;
            case T_UP:    r.wButtons |= XUSB_GAMEPAD_DPAD_UP;        break;
            case T_DOWN:  r.wButtons |= XUSB_GAMEPAD_DPAD_DOWN;      break;
            case T_LEFT:  r.wButtons |= XUSB_GAMEPAD_DPAD_LEFT;      break;
            case T_RIGHT: r.wButtons |= XUSB_GAMEPAD_DPAD_RIGHT;     break;
            case T_LT:    r.bLeftTrigger  = 255;                     break;
            case T_RT:    r.bRightTrigger = 255;                     break;
            default: break;
        }
    }

    return r;
}

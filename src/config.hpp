#pragma once
#include <windows.h>
#include <filesystem>
#include <string>
#include <vector>

// Input-source sentinels. Anything >= 0x1001 is a mouse button, not a VK.
enum : int {
    SRC_NONE     = 0,
    SRC_MOUSE_L  = 0x1001,
    SRC_MOUSE_R  = 0x1002,
    SRC_MOUSE_M  = 0x1003,
    SRC_MOUSE_X1 = 0x1004,
    SRC_MOUSE_X2 = 0x1005,
};
inline bool IsMouseSource(int s) { return s >= SRC_MOUSE_L && s <= SRC_MOUSE_X2; }
inline int  MouseIndex(int s)    { return s - SRC_MOUSE_L; } // 0..4

// Gamepad targets that a source can be bound to.
enum Target {
    T_NONE, T_A, T_B, T_X, T_Y, T_LB, T_RB, T_LT, T_RT,
    T_LS, T_RS, T_START, T_BACK, T_GUIDE, T_UP, T_DOWN, T_LEFT, T_RIGHT
};

struct Bind {
    Target target = T_NONE;
    int    source = SRC_NONE;
};

struct Config {
    int tickMs    = 4;
    int toggleKey = VK_F12;
    int stopKey   = VK_F11;

    // Left stick (digital keys)
    int lUp = 'W', lDown = 'S', lLeft = 'A', lRight = 'D';
    // Right stick (optional digital keys; 0 = unused)
    int rUp = 0, rDown = 0, rLeft = 0, rRight = 0;
    int leftDeadzone = 0;   // % of full deflection
    int walkKey      = 0;   // halves left-stick magnitude while held

    // Right stick from mouse
    bool  mouseEnabled    = true;
    int   mouseAimKey     = SRC_MOUSE_R;  // hold to feed mouse -> right stick; SRC_NONE = always
    float sensX           = 1.0f;
    float sensY           = 1.0f;
    float curve           = 1.0f;   // >1 = finer near centre, coarser at edge
    float smooth          = 1.0f;   // 1 = instant, lower = smoother
    int   mouseRangePx    = 20;     // pixels of travel for full deflection at sens 1
    int   mouseDeadzonePx = 0;

    std::vector<Bind> binds;

    bool consumed[256]    = {};     // keyboard VKs swallowed while emulating
    bool mouseConsumed[5] = {};     // mouse buttons swallowed while emulating
};

// Parses a key/mouse name to a VK or SRC_MOUSE_* code. Throws on unknown token.
int ParseKeyName(const std::string& raw);
// Parses a gamepad target token. Throws on unknown token.
Target ParseTarget(const std::string& raw);

// Reads config.ini. Missing file / keys fall back to the defaults above.
Config LoadConfig(const std::filesystem::path& path);
Config LoadConfig(const std::string& path);

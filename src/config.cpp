#include "config.hpp"
#include <cstring>
#include <cwchar>
#include <cctype>
#include <cstdlib>
#include <cstdio>
#include <stdexcept>
#include <unordered_map>

namespace {

std::string Trim(const std::string& s) {
    size_t a = s.find_first_not_of(" \t\r\n");
    if (a == std::string::npos) return "";
    size_t b = s.find_last_not_of(" \t\r\n");
    return s.substr(a, b - a + 1);
}

std::string Upper(std::string s) {
    for (char& c : s) c = (char)std::toupper((unsigned char)c);
    return s;
}

// The Win32 profile API keeps inline "; comment" text as part of the value.
std::string StripComment(const std::string& v) {
    size_t i = v.find(';');
    return Trim(i == std::string::npos ? v : v.substr(0, i));
}

std::string WideToUtf8(const std::wstring& w) {
    if (w.empty()) return "";
    int len = WideCharToMultiByte(CP_UTF8, 0, w.c_str(), (int)w.size(), nullptr, 0, nullptr, nullptr);
    std::string out(len, '\0');
    WideCharToMultiByte(CP_UTF8, 0, w.c_str(), (int)w.size(), out.data(), len, nullptr, nullptr);
    return out;
}

std::wstring Utf8ToWide(const std::string& s) {
    if (s.empty()) return L"";
    int len = MultiByteToWideChar(CP_UTF8, 0, s.c_str(), (int)s.size(), nullptr, 0);
    std::wstring out(len, L'\0');
    MultiByteToWideChar(CP_UTF8, 0, s.c_str(), (int)s.size(), out.data(), len);
    return out;
}

int ReadKey(const wchar_t* sec, const wchar_t* key, const wchar_t* def, const std::wstring& path) {
    wchar_t buf[128];
    GetPrivateProfileStringW(sec, key, def, buf, 128, path.c_str());
    return ParseKeyName(StripComment(WideToUtf8(buf)));
}

float ReadFloat(const wchar_t* sec, const wchar_t* key, float def, const std::wstring& path) {
    wchar_t d[32], buf[64];
    std::swprintf(d, 32, L"%g", (double)def);
    GetPrivateProfileStringW(sec, key, d, buf, 64, path.c_str());
    return (float)std::atof(StripComment(WideToUtf8(buf)).c_str());
}

} // namespace

int ParseKeyName(const std::string& raw) {
    std::string s = Upper(Trim(raw));
    if (s.empty() || s == "NONE") return SRC_NONE;

    if (s == "LMB" || s == "MOUSE1")                    return SRC_MOUSE_L;
    if (s == "RMB" || s == "MOUSE2")                    return SRC_MOUSE_R;
    if (s == "MMB" || s == "MOUSE3")                    return SRC_MOUSE_M;
    if (s == "X1"  || s == "MOUSE4" || s == "MB4")      return SRC_MOUSE_X1;
    if (s == "X2"  || s == "MOUSE5" || s == "MB5")      return SRC_MOUSE_X2;

    if (s.size() >= 2 && s[0] == 'F' && std::isdigit((unsigned char)s[1])) {
        int n = std::atoi(s.c_str() + 1);
        if (n >= 1 && n <= 24) return VK_F1 + (n - 1);
    }

    if (s.size() == 1) {
        char c = s[0];
        if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) return c;
    }

    static const std::unordered_map<std::string, int> named = {
        {"SPACE", VK_SPACE},   {"ESC", VK_ESCAPE},      {"ESCAPE", VK_ESCAPE},
        {"ENTER", VK_RETURN},  {"RETURN", VK_RETURN},   {"TAB", VK_TAB},
        {"BACKSPACE", VK_BACK},{"BACK", VK_BACK},       {"INSERT", VK_INSERT},
        {"INS", VK_INSERT},    {"DELETE", VK_DELETE},   {"DEL", VK_DELETE},
        {"HOME", VK_HOME},     {"END", VK_END},         {"PAGEUP", VK_PRIOR},
        {"PGUP", VK_PRIOR},    {"PAGEDOWN", VK_NEXT},   {"PGDN", VK_NEXT},
        {"UP", VK_UP},         {"DOWN", VK_DOWN},       {"LEFT", VK_LEFT},
        {"RIGHT", VK_RIGHT},   {"SHIFT", VK_LSHIFT},    {"LSHIFT", VK_LSHIFT},
        {"RSHIFT", VK_RSHIFT}, {"CTRL", VK_LCONTROL},   {"LCTRL", VK_LCONTROL},
        {"LCONTROL", VK_LCONTROL}, {"RCTRL", VK_RCONTROL}, {"RCONTROL", VK_RCONTROL},
        {"ALT", VK_LMENU},     {"LALT", VK_LMENU},      {"RALT", VK_RMENU},
        {"CAPSLOCK", VK_CAPITAL}, {"CAPS", VK_CAPITAL},
        {"MINUS", VK_OEM_MINUS}, {"EQUAL", VK_OEM_PLUS},
        {"COMMA", VK_OEM_COMMA}, {"PERIOD", VK_OEM_PERIOD},
        {"SLASH", VK_OEM_2},   {"SEMICOLON", VK_OEM_1},
        {"TILDE", VK_OEM_3},   {"LBRACKET", VK_OEM_4},  {"RBRACKET", VK_OEM_6},
    };
    auto it = named.find(s);
    if (it != named.end()) return it->second;

    bool allDigits = true;
    for (char ch : s) if (!std::isdigit((unsigned char)ch)) { allDigits = false; break; }
    if (allDigits) {
        int rawvk = std::atoi(s.c_str());
        if (rawvk >= 0 && rawvk < 256) return rawvk;
    }

    throw std::runtime_error("unknown key name: " + raw);
}

Target ParseTarget(const std::string& raw) {
    std::string s = Upper(Trim(raw));
    static const std::unordered_map<std::string, Target> m = {
        {"A", T_A}, {"B", T_B}, {"X", T_X}, {"Y", T_Y},
        {"LB", T_LB}, {"RB", T_RB}, {"LT", T_LT}, {"RT", T_RT},
        {"LS", T_LS}, {"L3", T_LS}, {"RS", T_RS}, {"R3", T_RS},
        {"START", T_START}, {"BACK", T_BACK}, {"GUIDE", T_GUIDE}, {"HOME", T_GUIDE},
        {"UP", T_UP}, {"DOWN", T_DOWN}, {"LEFT", T_LEFT}, {"RIGHT", T_RIGHT},
        {"DPAD_UP", T_UP}, {"DPAD_DOWN", T_DOWN},
        {"DPAD_LEFT", T_LEFT}, {"DPAD_RIGHT", T_RIGHT},
    };
    auto it = m.find(s);
    if (it == m.end()) throw std::runtime_error("unknown target: " + raw);
    return it->second;
}

Config LoadConfig(const std::string& path) {
    return LoadConfig(std::filesystem::path(Utf8ToWide(path)));
}

Config LoadConfig(const std::filesystem::path& path) {
    Config c;
    const std::wstring wpath = path.wstring();

    c.tickMs    = (int)GetPrivateProfileIntW(L"general", L"tick_ms", c.tickMs, wpath.c_str());
    c.toggleKey = ReadKey(L"general", L"toggle_key", L"F12", wpath);
    c.stopKey   = ReadKey(L"general", L"stop_key",   L"F11", wpath);

    c.lUp    = ReadKey(L"stick_left", L"up",    L"W", wpath);
    c.lDown  = ReadKey(L"stick_left", L"down",  L"S", wpath);
    c.lLeft  = ReadKey(L"stick_left", L"left",  L"A", wpath);
    c.lRight = ReadKey(L"stick_left", L"right", L"D", wpath);
    c.leftDeadzone = (int)GetPrivateProfileIntW(L"stick_left", L"deadzone", 0, wpath.c_str());
    c.walkKey      = ReadKey(L"stick_left", L"walk_key", L"", wpath);

    c.rUp    = ReadKey(L"stick_right", L"up",    L"", wpath);
    c.rDown  = ReadKey(L"stick_right", L"down",  L"", wpath);
    c.rLeft  = ReadKey(L"stick_right", L"left",  L"", wpath);
    c.rRight = ReadKey(L"stick_right", L"right", L"", wpath);

    c.mouseEnabled    = GetPrivateProfileIntW(L"stick_right", L"mouse", 1, wpath.c_str()) != 0;
    c.mouseAimKey     = ReadKey(L"stick_right", L"aim_key", L"RMB", wpath);
    c.sensX           = ReadFloat(L"stick_right", L"sens_x",         1.0f, wpath);
    c.sensY           = ReadFloat(L"stick_right", L"sens_y",         1.0f, wpath);
    c.curve           = ReadFloat(L"stick_right", L"curve",          1.0f, wpath);
    c.smooth          = ReadFloat(L"stick_right", L"smooth",         1.0f, wpath);
    c.mouseRangePx    = (int)GetPrivateProfileIntW(L"stick_right", L"range_px",        20, wpath.c_str());
    c.mouseDeadzonePx = (int)GetPrivateProfileIntW(L"stick_right", L"deadzone_px",      0, wpath.c_str());

    // [buttons]  target = source  (target = gamepad button, source = key/mouse)
    wchar_t sect[8192] = {};
    DWORD n = GetPrivateProfileSectionW(L"buttons", sect, 8192, wpath.c_str());

    auto addBind = [&](const char* t, const char* s) {
        Bind b;
        b.target = ParseTarget(t);
        b.source = ParseKeyName(s);
        if (b.source != SRC_NONE) c.binds.push_back(b);
    };

    if (n > 0) {
        for (wchar_t* p = sect; *p; p += std::wcslen(p) + 1) {
            std::string line = WideToUtf8(p);
            auto eq = line.find('=');
            if (eq == std::string::npos) continue;
            std::string t = line.substr(0, eq), v = StripComment(line.substr(eq + 1));
            if (v.empty()) continue;
            Bind b;
            b.target = ParseTarget(t);
            b.source = ParseKeyName(v);
            if (b.source != SRC_NONE) c.binds.push_back(b);
        }
    } else {
        addBind("A", "SPACE");  addBind("B", "LSHIFT"); addBind("X", "R");   addBind("Y", "F");
        addBind("LB", "Q");     addBind("RB", "E");     addBind("LT", "MMB");addBind("RT", "LMB");
        addBind("LS", "V");     addBind("RS", "B");
        addBind("START", "ENTER"); addBind("BACK", "BACKSPACE");
        addBind("UP", "UP");    addBind("DOWN", "DOWN");
        addBind("LEFT", "LEFT");addBind("RIGHT", "RIGHT");
    }

    auto markSource = [&](int s) {
        if (IsMouseSource(s)) {
            c.mouseConsumed[MouseIndex(s)] = true;
        } else if (s > 0 && s < 256) {
            c.consumed[s] = true;
            if (s == 0x10 || s == 0x11 || s == 0x12) {
                int left = 0xA0 + (s - 0x10) * 2;
                c.consumed[left] = c.consumed[left + 1] = true;
            }
        }
    };

    markSource(c.toggleKey); markSource(c.stopKey);
    markSource(c.lUp); markSource(c.lDown); markSource(c.lLeft); markSource(c.lRight);
    markSource(c.rUp); markSource(c.rDown); markSource(c.rLeft); markSource(c.rRight);
    markSource(c.walkKey); markSource(c.mouseAimKey);
    for (const auto& b : c.binds) markSource(b.source);

    return c;
}

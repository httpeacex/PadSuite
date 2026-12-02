#pragma once
#include <ViGEm/Common.h>
#include "config.hpp"
#include "input.hpp"

// Builds one XUSB report from the current input state. Called from the feeder thread.
XUSB_REPORT BuildReport(const Config& c, InputState& st);

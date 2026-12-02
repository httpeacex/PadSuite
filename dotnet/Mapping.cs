using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;

namespace KbmPad;

/// <summary>Builds one Xbox 360 report from the current input state and submits it.</summary>
public static class Mapping
{
    private static readonly Target[] Targets =
        Enum.GetValues<Target>().Where(t => t != Target.None).ToArray();

    private static short ToAxis(float v)
    {
        v = v < -1f ? -1f : (v > 1f ? 1f : v);
        return (short)Math.Round(v * 32767.0);
    }

    public static void Apply(IXbox360Controller pad, Config c, InputState st)
    {
        pad.AutoSubmitReport = false;
        // Snapshot under the same lock the hooks use.
        bool[] key;
        bool[] mouse;
        long dx, dy;
        lock (st.Lock)
        {
            key = (bool[])st.Key.Clone();
            mouse = (bool[])st.Mouse.Clone();
            dx = st.Dx; dy = st.Dy;
            st.Dx = 0; st.Dy = 0;
        }

        bool K(int vk)
        {
            if (vk <= 0 || vk >= key.Length) return false;
            if (vk is 0x10 or 0x11 or 0x12)
            {
                int left = 0xA0 + (vk - 0x10) * 2;
                return key[vk] || key[left] || key[left + 1];
            }
            return key[vk];
        }
        bool P(int src) => src == Src.None ? false
            : Src.IsMouse(src) ? mouse[Src.MouseIndex(src)] : K(src);

        // --- left stick ---
        float lx = (K(c.LRight) ? 1f : 0f) - (K(c.LLeft) ? 1f : 0f);
        float ly = (K(c.LUp) ? 1f : 0f) - (K(c.LDown) ? 1f : 0f);
        float len = MathF.Sqrt(lx * lx + ly * ly);
        if (len > 1f) { lx /= len; ly /= len; }

        float mag = K(c.WalkKey) ? 0.5f : 1.0f;
        short lxs = ToAxis(lx * mag), lys = ToAxis(ly * mag);
        int dz = c.LeftDeadzone * 32767 / 100;
        if (Math.Abs(lxs) < dz) lxs = 0;
        if (Math.Abs(lys) < dz) lys = 0;
        pad.SetAxisValue(Xbox360Axis.LeftThumbX, lxs);
        pad.SetAxisValue(Xbox360Axis.LeftThumbY, lys);

        // --- right stick ---
        float rx = (K(c.RRight) ? 1f : 0f) - (K(c.RLeft) ? 1f : 0f);
        float ry = (K(c.RUp) ? 1f : 0f) - (K(c.RDown) ? 1f : 0f);

        bool aimActive = c.MouseAimKey == Src.None || P(c.MouseAimKey);

        if (c.MouseEnabled && aimActive)
        {
            if (Math.Abs(dx) < c.MouseDeadzonePx) dx = 0;
            if (Math.Abs(dy) < c.MouseDeadzonePx) dy = 0;

            float range = Math.Max(1, c.MouseRangePx);
            float tx = Clamp(dx * c.SensX / range);
            float ty = Clamp(-dy * c.SensY / range);            // screen Y down -> stick up
            tx = MathF.CopySign(MathF.Pow(MathF.Abs(tx), c.Curve), tx);
            ty = MathF.CopySign(MathF.Pow(MathF.Abs(ty), c.Curve), ty);
            rx = Clamp(rx + tx);
            ry = Clamp(ry + ty);
        }

        float s = Math.Clamp(c.Smooth, 0f, 1f);
        st.StickRX += (rx - st.StickRX) * s;
        st.StickRY += (ry - st.StickRY) * s;
        pad.SetAxisValue(Xbox360Axis.RightThumbX, ToAxis(st.StickRX));
        pad.SetAxisValue(Xbox360Axis.RightThumbY, ToAxis(st.StickRY));

        // --- buttons / triggers / dpad ---
        foreach (var t in Targets)
        {
            bool pressed = false;
            foreach (var b in c.Binds)
                if (b.Target == t && P(b.Source)) { pressed = true; break; }
            switch (t)
            {
                case Target.A:     pad.SetButtonState(Xbox360Button.A, pressed); break;
                case Target.B:     pad.SetButtonState(Xbox360Button.B, pressed); break;
                case Target.X:     pad.SetButtonState(Xbox360Button.X, pressed); break;
                case Target.Y:     pad.SetButtonState(Xbox360Button.Y, pressed); break;
                case Target.LB:    pad.SetButtonState(Xbox360Button.LeftShoulder, pressed); break;
                case Target.RB:    pad.SetButtonState(Xbox360Button.RightShoulder, pressed); break;
                case Target.LS:    pad.SetButtonState(Xbox360Button.LeftThumb, pressed); break;
                case Target.RS:    pad.SetButtonState(Xbox360Button.RightThumb, pressed); break;
                case Target.Start: pad.SetButtonState(Xbox360Button.Start, pressed); break;
                case Target.Back:  pad.SetButtonState(Xbox360Button.Back, pressed); break;
                case Target.Guide: pad.SetButtonState(Xbox360Button.Guide, pressed); break;
                case Target.Up:    pad.SetButtonState(Xbox360Button.Up, pressed); break;
                case Target.Down:  pad.SetButtonState(Xbox360Button.Down, pressed); break;
                case Target.Left:  pad.SetButtonState(Xbox360Button.Left, pressed); break;
                case Target.Right: pad.SetButtonState(Xbox360Button.Right, pressed); break;
                case Target.LT:    pad.SetSliderValue(Xbox360Slider.LeftTrigger, (byte)(pressed ? 255 : 0)); break;
                case Target.RT:    pad.SetSliderValue(Xbox360Slider.RightTrigger, (byte)(pressed ? 255 : 0)); break;
            }
        }

        pad.SubmitReport();
    }

    public static void Neutral(IXbox360Controller pad)
    {
        pad.AutoSubmitReport = false;
        pad.ResetReport();
        pad.SubmitReport();
    }

    private static float Clamp(float v) => v < -1f ? -1f : (v > 1f ? 1f : v);
}

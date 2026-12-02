using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;

// Test helper: presents a virtual Xbox 360 pad and plays a short script, so the
// remapper can be exercised with no physical controller attached.
//
//   FeedPad [seconds]     default 6

int seconds = args.Length > 0 && int.TryParse(args[0], out var s) ? s : 6;

using var client = new ViGEmClient();
var pad = client.CreateXbox360Controller();
pad.Connect();
Console.WriteLine("virtual pad up. playing: A held + left stick right...");

var end = DateTime.UtcNow.AddSeconds(seconds);
while (DateTime.UtcNow < end)
{
    pad.SetButtonState(Xbox360Button.A, true);
    pad.SetAxisValue(Xbox360Axis.LeftThumbX, 30000);
    pad.SetAxisValue(Xbox360Axis.LeftThumbY, 0);
    pad.SubmitReport();
    Thread.Sleep(8);
}

pad.SetButtonState(Xbox360Button.A, false);
pad.SetAxisValue(Xbox360Axis.LeftThumbX, 0);
pad.SubmitReport();
Thread.Sleep(150);
pad.Disconnect();
Console.WriteLine("done.");

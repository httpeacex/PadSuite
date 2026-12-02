using System.Globalization;
using System.Text.Json;
using PadSuite;

internal static class InputReplay
{
    private static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);
    internal static int Run(string summaryPath, string outputPath)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(summaryPath));
        var profile = json.RootElement.GetProperty("profile");
        var c = new KbConfig {
            TickMs = profile.GetProperty("TickMs").GetInt32(),
            MouseVelocityWindowMs = profile.GetProperty("MouseVelocityWindowMs").GetInt32(),
            MouseNeutralMs = profile.GetProperty("MouseNeutralMs").GetInt32(),
            Smooth = profile.GetProperty("Smooth").GetSingle(),
            SensX = profile.GetProperty("SensX").GetSingle(), SensY = profile.GetProperty("SensY").GetSingle(),
            MouseFullPps = profile.GetProperty("MouseFullPps").GetInt32(),
            RadialMouseCurve = profile.GetProperty("RadialMouseCurve").GetBoolean(), UseImportedMouse = false
        };
        c.Curve = profile.TryGetProperty("Curve", out var curveProp) ? curveProp.GetSingle() : 1.0f;
        c.CustomMouseCurve = profile.TryGetProperty("CustomMouseCurve", out var customProp) && customProp.GetBoolean();
        c.SmoothMouseCurve = profile.TryGetProperty("SmoothMouseCurve", out var smoothCurveProp) && smoothCurveProp.GetBoolean();
        if (profile.TryGetProperty("MouseCurve10", out var c10) && c10.ValueKind == JsonValueKind.Number) c.MouseCurve10 = c10.GetInt32();
        if (profile.TryGetProperty("MouseCurve25", out var c25) && c25.ValueKind == JsonValueKind.Number) c.MouseCurve25 = c25.GetInt32();
        if (profile.TryGetProperty("MouseCurve40", out var c40) && c40.ValueKind == JsonValueKind.Number) c.MouseCurve40 = c40.GetInt32();
        if (profile.TryGetProperty("MouseCurve50", out var c50) && c50.ValueKind == JsonValueKind.Number) c.MouseCurve50 = c50.GetInt32();
        if (profile.TryGetProperty("MouseCurve65", out var c65) && c65.ValueKind == JsonValueKind.Number) c.MouseCurve65 = c65.GetInt32();
        if (profile.TryGetProperty("MouseCurve75", out var c75) && c75.ValueKind == JsonValueKind.Number) c.MouseCurve75 = c75.GetInt32();
        if (profile.TryGetProperty("MouseCurve90", out var c90) && c90.ValueKind == JsonValueKind.Number) c.MouseCurve90 = c90.GetInt32();
        c.GameDeadzone = profile.TryGetProperty("GameDeadzone", out var dzProp) ? dzProp.GetSingle() : 0f;
        if (profile.TryGetProperty("GameDeadzoneY", out var dzyProp) && dzyProp.ValueKind == JsonValueKind.Number) c.GameDeadzoneY = dzyProp.GetSingle();
        if (profile.TryGetProperty("GameDeadzoneSoft", out var dzSoftProp) && dzSoftProp.ValueKind == JsonValueKind.Number) c.GameDeadzoneSoft = dzSoftProp.GetSingle();
        if (profile.TryGetProperty("GameDeadzoneShape", out var dzShapeProp) && dzShapeProp.ValueKind == JsonValueKind.String
            && Enum.TryParse<DeadzoneShape>(dzShapeProp.GetString(), true, out var dzShape))
            c.GameDeadzoneShape = dzShape;
        if (profile.TryGetProperty("GameYRatio", out var yrProp) && yrProp.ValueKind == JsonValueKind.Number) c.GameYRatio = yrProp.GetSingle();
        c.MouseMaxDeflection = profile.TryGetProperty("MouseMaxDeflection", out var maxDeflProp) ? maxDeflProp.GetInt32() : 100;
        c.MouseNoisePx = profile.TryGetProperty("MouseNoisePx", out var noiseProp) ? noiseProp.GetInt32() : 0;
        c.MouseTransitionMs = profile.TryGetProperty("MouseTransitionMs", out var transition) ? transition.GetInt32() : 0;
        c.MouseFlickCarryMs = profile.TryGetProperty("MouseFlickCarryMs", out var carryProp) ? carryProp.GetInt32() : 0;
        c.OneEuroFilter = profile.TryGetProperty("OneEuroFilter", out var oeProp) && oeProp.GetBoolean();
        c.OneEuroMinCutoff = profile.TryGetProperty("OneEuroMinCutoff", out var oeMinProp) ? oeMinProp.GetSingle() : 10f;
        c.OneEuroBeta = profile.TryGetProperty("OneEuroBeta", out var oeBetaProp) ? oeBetaProp.GetSingle() : 0.025f;
        var rows = File.ReadLines(json.RootElement.GetProperty("csv_path").GetString()!).Skip(1).Select(line => {
            var s = line.Split(',');
            return (Ms:double.Parse(s[0],CultureInfo.InvariantCulture), Dt:F(s[1]), Enabled:s[2]=="1",
                Motion:s[4]=="1", Dx:long.Parse(s[6],CultureInfo.InvariantCulture), Dy:long.Parse(s[7],CultureInfo.InvariantCulture),
                RawGapMs:s.Length>12?F(s[12]):0f);
        }).ToArray();
        var nextMotion = new double[rows.Length]; double next = double.PositiveInfinity;
        for(int i=rows.Length-1;i>=0;i--){if(rows[i].Enabled && rows[i].Motion)next=rows[i].Ms;nextMotion[i]=next;}
        var motion = new MouseVelocity();
        var carryFilter = new FlickCarryFilter();
        var filter = new StickTransitionFilter();
        long noiseAccX = 0, noiseAccY = 0; float noiseAgeMs = 0f;
        double previousMotion=double.NegativeInfinity, lastTime=0, stepSum=0;
        float lastX=0,lastY=0,stepMax=0;int evaluated=0,zeroBetween=0,zeroWithMotion=0,largeSteps=0;
        using(var output=new StreamWriter(outputPath)) {
            output.WriteLine("ms,motion,x,y");
            for(int i=0;i<rows.Length;i++) {
                var s=rows[i];
                if(!s.Enabled){motion.Reset();carryFilter.Reset();filter.Reset();noiseAccX=noiseAccY=0;noiseAgeMs=0f;previousMotion=double.NegativeInfinity;lastX=lastY=0;lastTime=s.Ms;continue;}
                long dx = s.Dx, dy = s.Dy; bool hadMotion = s.Motion;
                int noise = c.MouseNoisePx;
                if (noise > 1) {
                    if (dx == 0 && dy == 0) {
                        noiseAgeMs += s.Dt;
                        if (noiseAgeMs > 2.5f) { noiseAccX = noiseAccY = 0; }
                        hadMotion = false;
                    } else {
                        if (noiseAgeMs + s.Dt > 2.5f) { noiseAccX = noiseAccY = 0; noiseAgeMs = 0f; }
                        else {
                            if (dx * noiseAccX < 0) noiseAccX = 0;
                            if (dy * noiseAccY < 0) noiseAccY = 0;
                        }
                        noiseAccX += dx; noiseAccY += dy; noiseAgeMs += s.Dt;
                        if ((double)noiseAccX * noiseAccX + (double)noiseAccY * noiseAccY < (double)noise * noise) {
                            dx = dy = 0; hadMotion = false;
                        } else {
                            dx = noiseAccX; dy = noiseAccY; noiseAccX = noiseAccY = 0; noiseAgeMs = 0f; hadMotion = true;
                        }
                    }
                } else if (noise == 1 && (dx != 0 || dy != 0) && (double)dx * dx + (double)dy * dy < 1.0) {
                    dx = dy = 0; hadMotion = false;
                }
                motion.Update(dx,dy,s.Dt,hadMotion,c,rawGapMs:s.RawGapMs);
                var carried=carryFilter.Update(motion.X/c.MouseFullPps,-motion.Y/c.MouseFullPps,s.Dt,c.MouseFlickCarryMs,c.RadialMouseCurve);
                var v=KbMapping.ShapeMouseVector(carried.X,carried.Y,c,null);
                v=filter.Update(v.X,v.Y,s.Dt,c.MouseTransitionMs);
                if(s.Ms>500) {
                    evaluated++;
                    if(s.Motion && v.X==0 && v.Y==0)zeroWithMotion++;
                    if(v.X==0 && v.Y==0 && s.Ms-previousMotion<=32 && nextMotion[i]-previousMotion<=32)zeroBetween++;
                    if(s.Ms-lastTime<4){
                        float step=MathF.Sqrt((v.X-lastX)*(v.X-lastX)+(v.Y-lastY)*(v.Y-lastY));
                        stepSum+=step*step;stepMax=Math.Max(stepMax,step);if(step>.5f)largeSteps++;
                    }
                }
                if(s.Motion)previousMotion=s.Ms;
                output.WriteLine(FormattableString.Invariant($"{s.Ms:F3},{(s.Motion?1:0)},{v.X:F5},{v.Y:F5}"));
                lastX=v.X;lastY=v.Y;lastTime=s.Ms;
            }
        }
        var result=new {evaluated,zero_between_packets_under_32ms=zeroBetween,zero_with_motion=zeroWithMotion,
            output_step_rms=Math.Sqrt(stepSum/Math.Max(1,evaluated)),max_output_step=stepMax,steps_over_half_range=largeSteps,
            note="Replays mouse-only output; first 500ms excluded. No layer offsets or game-camera model."};
        string report=JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true});
        File.WriteAllText(Path.ChangeExtension(outputPath,".json"),report);Console.WriteLine(report);
        return 0;
    }
}

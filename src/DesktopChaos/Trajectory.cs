namespace DesktopChaos;

using System;
using System.Collections.Generic;

public readonly record struct TrajectoryPoint(float X, float Y);

public sealed class Trajectory
{
    public string Name { get; init; } = "Untitled";
    public bool Loop { get; init; } = true;
    public float Duration { get; init; } = 6f;
    public List<TrajectoryPoint> Points { get; init; } = [];

    public TrajectoryPoint Evaluate(float t)
    {
        if (Points.Count == 0) return new(0, 0);
        if (Points.Count == 1) return Points[0];
        if (Loop) t = ((t % 1f) + 1f) % 1f;
        else t = Math.Clamp(t, 0f, 0.999f);
        float totalT = t * (Points.Count - 1);
        int segIdx = (int)totalT;
        float segT = totalT - segIdx;
        if (segIdx >= Points.Count - 1) return Points[^1];
        var p0 = Points[segIdx]; var p1 = Points[segIdx + 1];
        var pP = segIdx > 0 ? Points[segIdx - 1] : p0;
        var pN = segIdx < Points.Count - 2 ? Points[segIdx + 2] : p1;
        float x = CatmullRom(pP.X, p0.X, p1.X, pN.X, segT);
        float y = CatmullRom(pP.Y, p0.Y, p1.Y, pN.Y, segT);
        return new(x, y);
    }

    private static float CatmullRom(float a, float b, float c, float d, float t)
    { float t2 = t * t, t3 = t2 * t; return 0.5f * (2f * b + (-a + c) * t + (2f * a - 5f * b + 4f * c - d) * t2 + (-a + 3f * b - 3f * c + d) * t3); }
}

public static class TrajectoryFactory
{
    public static Trajectory Circle(float r = 250f, int s = 64)
    { var p = new List<TrajectoryPoint>(s + 1); for (int i = 0; i <= s; i++) { float a = MathF.Tau * i / s; p.Add(new(r * MathF.Cos(a), r * MathF.Sin(a))); } return new() { Name = "Circle", Loop = true, Duration = 6f, Points = p }; }

    public static Trajectory Spiral(float maxR = 300f, float turns = 3f, int s = 128)
    { var p = new List<TrajectoryPoint>(s + 1); for (int i = 0; i <= s; i++) { float t = (float)i / s; float a = turns * MathF.Tau * t; p.Add(new(maxR * t * MathF.Cos(a), maxR * t * MathF.Sin(a))); } return new() { Name = "Spiral", Loop = false, Duration = 8f, Points = p }; }

    public static Trajectory Figure8(float sz = 250f, int s = 96)
    { var p = new List<TrajectoryPoint>(s + 1); for (int i = 0; i <= s; i++) { float a = MathF.Tau * i / s; float d = 1f + MathF.Sin(a) * MathF.Sin(a); p.Add(new(sz * MathF.Cos(a) / d, sz * MathF.Sin(a) * MathF.Cos(a) / d)); } return new() { Name = "Figure8", Loop = true, Duration = 8f, Points = p }; }

    public static Trajectory Zigzag(float w = 600f, float h = 400f, int z = 6)
    { int n = z * 2 + 1; var p = new List<TrajectoryPoint>(n); for (int i = 0; i < n; i++) { p.Add(new((i % 2 == 0) ? -w / 2f : w / 2f, -h / 2f + h * i / (n - 1))); } return new() { Name = "Zigzag", Loop = false, Duration = 5f, Points = p }; }

    public static Trajectory Sine(float w = 800f, float amp = 200f, int s = 96)
    { var p = new List<TrajectoryPoint>(s + 1); for (int i = 0; i <= s; i++) { float t = (float)i / s; p.Add(new(-w / 2f + w * t, amp * MathF.Sin(MathF.Tau * t))); } return new() { Name = "Sine", Loop = false, Duration = 6f, Points = p }; }

    public static Trajectory Star(int pts = 5, float oR = 300f, float iR = 120f)
    { int n = pts * 2 + 2; var p = new List<TrajectoryPoint>(n); for (int i = 0; i <= pts * 2; i++) { float a = MathF.PI * i / pts - MathF.PI / 2f; p.Add(new(((i % 2 == 0) ? oR : iR) * MathF.Cos(a), ((i % 2 == 0) ? oR : iR) * MathF.Sin(a))); } p.Add(p[0]); return new() { Name = "Star", Loop = true, Duration = 8f, Points = p }; }

    public static Trajectory Helix(float r = 200f, float h = 400f, float turns = 3f, int s = 128)
    { var p = new List<TrajectoryPoint>(s + 1); for (int i = 0; i <= s; i++) { float t = (float)i / s; float a = turns * MathF.Tau * t; p.Add(new(r * MathF.Cos(a), -h / 2f + h * t + r * 0.3f * MathF.Sin(a))); } return new() { Name = "Helix", Loop = false, Duration = 8f, Points = p }; }

    public static Trajectory Heart(float sz = 250f, int s = 96)
    { var p = new List<TrajectoryPoint>(s + 1); for (int i = 0; i <= s; i++) { float t = MathF.Tau * i / s; p.Add(new(sz * 0.8f * MathF.Pow(MathF.Sin(t), 3), -sz * 0.8f * (13f * MathF.Cos(t) - 5f * MathF.Cos(2f * t) - 2f * MathF.Cos(3f * t) - MathF.Cos(4f * t)) / 16f)); } return new() { Name = "Heart", Loop = true, Duration = 7f, Points = p }; }

    public static List<Trajectory> GetAllBuiltin() => [Circle(), Spiral(), Figure8(), Zigzag(), Sine(), Star(), Helix(), Heart()];
}

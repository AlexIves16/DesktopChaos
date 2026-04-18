namespace DesktopChaos;

using System;
using System.Collections.Generic;

/// <summary>
/// Runtime state for a single effect.
/// </summary>
public class EffectState
{
    public string Name { get; }
    public string Label { get; }
    public string Emoji { get; }
    public bool Enabled { get; set; }
    public float Intensity { get; set; } = 0.5f;
    public string Color { get; }

    public EffectState(string name, string label, string emoji, string color)
    {
        Name = name;
        Label = label;
        Emoji = emoji;
        Color = color;
    }
}

// ── Effect Interface ────────────────────────────────────────────────────────

public interface IChaosEffect
{
    EffectState State { get; }
    (float dx, float dy) Apply(int idx, POINT orig, double t, POINT mouse);
    void Reset();
    /// <summary>If true, the engine applies dx/dy directly without intensity scaling.
    /// Use for effects that compute exact absolute target positions.</summary>
    bool IsAbsolute => false;
}

// ── Spin ────────────────────────────────────────────────────────────────────

public sealed class SpinEffect : IChaosEffect
{
    public EffectState State { get; } = new("spin", "Spin", "🌀", "#89b4fa");
    // Tight orbit — icon appears to "spin in place" around its own center
    // Small radius (15-20px) creates vibration-like visual effect
    private const float Radius = 18f;
    private const float Speed = 8.0f; // fast spin for visible effect

    public (float dx, float dy) Apply(int idx, POINT orig, double t, POINT mouse)
    {
        // Each icon spins with a phase offset so they don't all sync
        double phase = idx * 1.3;
        float r = Radius * State.Intensity;
        float dx = r * MathF.Cos((float)(t * Speed + phase));
        float dy = r * MathF.Sin((float)(t * Speed + phase));
        return (dx, dy);
    }

    public void Reset() { }
}

// ── Flee ────────────────────────────────────────────────────────────────────

public sealed class FleeEffect : IChaosEffect
{
    public EffectState State { get; } = new("flee", "Flee", "🏃", "#f38ba8");
    private const float FleeRadius = 300f;
    private const float MaxPush = 200f;

    public (float dx, float dy) Apply(int idx, POINT orig, double t, POINT mouse)
    {
        float dx = orig.X - mouse.X;
        float dy = orig.Y - mouse.Y;
        float dist = MathF.Sqrt(dx * dx + dy * dy);
        if (dist < 1) dist = 1;
        if (dist < FleeRadius)
        {
            float force = MaxPush * State.Intensity * (1f - dist / FleeRadius);
            force *= force * 0.01f; // quadratic falloff
            return (dx / dist * force, dy / dist * force);
        }
        return (0, 0);
    }

    public void Reset() { }
}

// ── Dance (Snake/Waltz/Circle) ──────────────────────────────────────────────

public sealed class DanceEffect : IChaosEffect
{
    public EffectState State { get; } = new("dance", "Dance", "💃", "#cba6f7");

    // Cycle: Snake(6s) → Waltz(6s) → Circle(6s) → Scatter(4s) = 22s total
    private enum Formation { Snake, Waltz, Circle, Scatter }
    private static readonly float[] FormationDurations = [6f, 6f, 6f, 4f];
    private const float CycleDuration = 22f;
    private const float TransitionTime = 1.5f; // smooth blend between formations

    // Screen center (set by Program.cs)
    public float CenterX { get; set; } = 960f;
    public float CenterY { get; set; } = 540f;

    // Per-icon state for smooth transitions
    private readonly Dictionary<int, (float x, float y)> _prevTarget = [];
    private readonly Dictionary<int, (float x, float y)> _currTarget = [];
    private double _lastFormationSwitchTime;
    private Formation _prevFormation;
    private Formation _currFormation;
    private bool _firstFrame = true;

    // We need to know total active icons to size formations correctly
    private int _knownCount = 15;

    /// <summary>Called by engine before each frame to pass active count</summary>
    public void SetActiveCount(int count) => _knownCount = count;

    public (float dx, float dy) Apply(int idx, POINT orig, double t, POINT mouse)
    {
        float intensity = State.Intensity;
        int n = Math.Max(_knownCount, idx + 1);

        // 1. Determine current formation from time
        float cycleT = (float)(t % CycleDuration);
        float accum = 0;
        Formation form = Formation.Snake;
        float formLocalT = 0;
        for (int i = 0; i < FormationDurations.Length; i++)
        {
            if (cycleT < accum + FormationDurations[i])
            {
                form = (Formation)i;
                formLocalT = cycleT - accum;
                break;
            }
            accum += FormationDurations[i];
        }

        _currFormation = form;

        // 2. Compute absolute target position for this icon in current formation
        var absTarget = ComputeAbsPosition(idx, n, form, t, formLocalT, intensity);

        // 3. Transition logic: blend from previous formation's target
        if (_firstFrame || _currFormation != _prevFormation)
        {
            _prevFormation = _currFormation;
            _prevTarget.Clear();
            foreach (var kv in _currTarget)
                _prevTarget[kv.Key] = kv.Value;
            _lastFormationSwitchTime = t;
            _firstFrame = false;
        }

        float blendT = MathF.Min(1f, (float)(t - _lastFormationSwitchTime) / TransitionTime);
        blendT = Smoothstep(blendT);

        if (!_prevTarget.TryGetValue(idx, out var prevAbs))
            prevAbs = (orig.X, orig.Y); // if no prev, start from original

        // Blended absolute target
        float absX = prevAbs.x * (1f - blendT) + absTarget.x * blendT;
        float absY = prevAbs.y * (1f - blendT) + absTarget.y * blendT;

        _currTarget[idx] = absTarget;

        // 4. Convert absolute target → offset from original position
        float dx = absX - orig.X;
        float dy = absY - orig.Y;

        return (dx, dy);
    }

    // ═══════════════════════════════════════════════════════════════════
    //  ABSOLUTE POSITION COMPUTATION
    //  Each formation returns an ABSOLUTE screen position for icon[idx]
    // ═══════════════════════════════════════════════════════════════════

    private (float x, float y) ComputeAbsPosition(int idx, int total, Formation f, double t, float localT, float intensity)
    {
        return f switch
        {
            Formation.Snake  => SnakePosition(idx, total, t, intensity),
            Formation.Waltz  => WaltzPosition(idx, total, t, intensity),
            Formation.Circle => CirclePosition(idx, total, t, intensity),
            Formation.Scatter => ScatterPosition(idx, total, t, localT, intensity),
            _ => (CenterX, CenterY)
        };
    }

    /// <summary>
    /// SNAKE: Icons line up in rows and slither across the screen.
    /// The whole formation moves as one organism — the head leads, body follows.
    /// </summary>
    private (float x, float y) SnakePosition(int idx, int total, double t, float intensity)
    {
        // Arrange into rows of 8-12 icons depending on count
        int cols = Math.Clamp(total / 3, 5, 12);
        int row = idx / cols;
        int col = idx % cols;
        int numRows = (total + cols - 1) / cols;

        float spacing = 85f;
        float rowH = 80f;

        // Base grid centered at screen center
        float baseX = CenterX + (col - cols / 2f) * spacing;
        float baseY = CenterY + (row - numRows / 2f) * rowH;

        // Snake motion: the entire formation slithers
        // Each row follows the one above with a delay (like a real snake)
        float snakeSpeed = 1.2f;
        float rowDelay = 0.4f; // seconds delay per row
        float phase = (float)(t * snakeSpeed - row * rowDelay);

        // Lateral sine wave — the "S" shape of the snake
        float lateralAmp = 120f * intensity;
        float lateralWave = lateralAmp * MathF.Sin(phase);

        // Forward movement — the snake glides along its heading
        float glideAmp = 40f * intensity;
        float glide = glideAmp * MathF.Cos(phase);

        float x = baseX + lateralWave;
        float y = baseY + glide;

        // Column-wise micro-undulation (scales ripple along the body)
        float scaleWave = 15f * intensity * MathF.Sin((float)(t * 3.0 + col * 0.6 + row * 0.3));
        y += scaleWave;

        return (x, y);
    }

    /// <summary>
    /// WALTZ: Icons form pairs and spin like ballroom dancers.
    /// Pairs are arranged in a large circle, slowly rotating as a group.
    /// Each pair spins around their shared center point.
    /// </summary>
    private (float x, float y) WaltzPosition(int idx, int total, double t, float intensity)
    {
        // Pair up icons
        int pairIdx = idx / 2;
        int role = idx % 2; // 0=lead, 1=follow
        int numPairs = (total + 1) / 2;

        // Arrange pairs in a large circle (ballroom)
        float ballroomRadius = 200f * intensity + 100f;
        float pairAngle = (MathF.Tau / numPairs) * pairIdx;

        // The ballroom slowly rotates
        float ballroomSpin = (float)(t * 0.3);
        pairAngle += ballroomSpin;

        // Center of this pair
        float pairCenterX = CenterX + ballroomRadius * MathF.Cos(pairAngle);
        float pairCenterY = CenterY + ballroomRadius * MathF.Sin(pairAngle);

        // Each pair spins around their center (Viennese waltz spin)
        float spinSpeed = 4.0f; // rad/s — fast waltz spin
        float spinAngle = (float)(t * spinSpeed + pairIdx * 1.2);
        float armLength = 28f * intensity + 10f; // distance from pair center
        float sign = role == 0 ? 1f : -1f;

        float x = pairCenterX + sign * armLength * MathF.Cos(spinAngle);
        float y = pairCenterY + sign * armLength * MathF.Sin(spinAngle);

        // Add a gentle rise-and-fall (classic waltz vertical movement)
        float riseFall = 8f * intensity * MathF.Sin(spinAngle * 2f);
        y += riseFall;

        return (x, y);
    }

    /// <summary>
    /// CIRCLE: All icons form a single circle, rotating together.
    /// The circle slowly rotates and breathes (expands/contracts).
    /// Occasionally the circle holds still and icons face inward like a clock.
    /// </summary>
    private (float x, float y) CirclePosition(int idx, int total, double t, float intensity)
    {
        float angleStep = MathF.Tau / Math.Max(total, 1);
        float baseAngle = angleStep * idx;

        // Circle rotation speed varies: sometimes fast, sometimes pauses
        float rotSpeed = 0.8f + 0.4f * MathF.Sin((float)(t * 0.3));
        float rotation = (float)(t * rotSpeed);

        float circleAngle = baseAngle + rotation;

        // Breathing radius
        float baseRadius = 220f * intensity + 80f;
        float breath = 30f * intensity * MathF.Sin((float)(t * 1.5));
        float radius = baseRadius + breath;

        float x = CenterX + radius * MathF.Cos(circleAngle);
        float y = CenterY + radius * MathF.Sin(circleAngle);

        return (x, y);
    }

    /// <summary>
    /// SCATTER: Icons fly outward from center (explosion),
    /// drift briefly, then pull back together (implosion)
    /// to prepare for the next Snake formation.
    /// </summary>
    private (float x, float y) ScatterPosition(int idx, int total, double t, float localT, float intensity)
    {
        float formationDuration = FormationDurations[(int)Formation.Scatter];
        float progress = localT / formationDuration; // 0..1

        // Each icon has a unique outward angle (golden angle for even distribution)
        float outAngle = (idx * 2.39996f) % MathF.Tau;
        float maxDist = 300f * intensity + 100f;

        // Phase 1 (0-0.3): Explode outward
        // Phase 2 (0.3-0.6): Drift
        // Phase 3 (0.6-1.0): Implode back to center

        float dist;
        if (progress < 0.3f)
        {
            // Explosion: fast outward
            float p = progress / 0.3f;
            dist = maxDist * EaseOutCubic(p);
        }
        else if (progress < 0.6f)
        {
            // Drift: hold at max distance with gentle wobble
            float wobble = 25f * MathF.Sin((float)(t * 2.0 + idx * 1.5));
            dist = maxDist + wobble;
        }
        else
        {
            // Implosion: pull back to center
            float p = (progress - 0.6f) / 0.4f;
            dist = maxDist * (1f - EaseInCubic(p));
        }

        float x = CenterX + dist * MathF.Cos(outAngle);
        float y = CenterY + dist * MathF.Sin(outAngle);

        return (x, y);
    }

    // ═══════════════════════════════════════════════════════════════════
    //  EASING FUNCTIONS
    // ═══════════════════════════════════════════════════════════════════

    private static float Smoothstep(float t) => t * t * (3f - 2f * t);
    private static float EaseOutCubic(float t) => 1f - MathF.Pow(1f - t, 3f);
    private static float EaseInCubic(float t) => t * t * t;

    public void Reset()
    {
        _prevTarget.Clear();
        _currTarget.Clear();
        _firstFrame = true;
    }
}

// ── Jitter ──────────────────────────────────────────────────────────────────

public sealed class JitterEffect : IChaosEffect
{
    public EffectState State { get; } = new("jitter", "Jitter", "🫨", "#f9e2af");
    private const float MaxOffset = 12f;
    private readonly Dictionary<int, (float dx, float dy)> _offsets = [];
    private double _lastUpdate;
    private const double UpdateInterval = 0.05; // 50ms

    public (float dx, float dy) Apply(int idx, POINT orig, double t, POINT mouse)
    {
        if (t - _lastUpdate > UpdateInterval)
        {
            _lastUpdate = t;
            _offsets.Clear();
        }

        if (!_offsets.TryGetValue(idx, out var off))
        {
            float amp = MaxOffset * State.Intensity;
            off = (Random.Shared.NextSingle() * amp * 2 - amp,
                   Random.Shared.NextSingle() * amp * 2 - amp);
            _offsets[idx] = off;
        }
        return off;
    }

    public void Reset()
    {
        _offsets.Clear();
        _lastUpdate = 0;
    }
}

// ── Wave ────────────────────────────────────────────────────────────────────

public sealed class WaveEffect : IChaosEffect
{
    public EffectState State { get; } = new("wave", "Wave", "🌊", "#94e2d5");
    private const float Amplitude = 50f;
    private const float Wavelength = 200f;
    private const float Speed = 3.0f;

    public (float dx, float dy) Apply(int idx, POINT orig, double t, POINT mouse)
    {
        float a = Amplitude * State.Intensity;
        float phase = orig.X / Wavelength + (float)t * Speed;
        float dy = a * MathF.Sin(phase);
        float dx = a * 0.3f * MathF.Cos(phase);
        return (dx, dy);
    }

    public void Reset() { }
}

// ── Gravity ─────────────────────────────────────────────────────────────────

public sealed class GravityEffect : IChaosEffect
{
    public EffectState State { get; } = new("gravity", "Gravity", "⬇️", "#fab387");
    private const float GravityAccel = 800f; // px/s^2
    private const float BounceCoeff = 0.6f;
    private int _floorY = 1000;

    private readonly Dictionary<int, float> _velocities = [];
    private readonly Dictionary<int, float> _positions = [];

    public void SetFloor(int floorY) => _floorY = floorY;

    public (float dx, float dy) Apply(int idx, POINT orig, double t, POINT mouse)
    {
        float floor = _floorY - orig.Y; // relative floor from icon's position
        const float dt = 0.033f; // ~30fps timestep

        if (!_velocities.TryGetValue(idx, out float vy))
            vy = 0;

        vy += GravityAccel * State.Intensity * dt;

        if (!_positions.TryGetValue(idx, out float totalDy))
            totalDy = 0;

        totalDy += vy * dt;

        if (totalDy > floor)
        {
            totalDy = floor;
            vy = -MathF.Abs(vy) * BounceCoeff;
            if (MathF.Abs(vy) < 5) vy = 0;
        }

        _velocities[idx] = vy;
        _positions[idx] = totalDy;
        return (0, totalDy);
    }

    public void Reset()
    {
        _velocities.Clear();
        _positions.Clear();
    }
}

// ── Magnet ──────────────────────────────────────────────────────────────────

public sealed class MagnetEffect : IChaosEffect
{
    public EffectState State { get; } = new("magnet", "Magnet", "🧲", "#a6e3a1");
    private const float AttractRadius = 500f;
    private const float MaxPull = 100f;

    public (float dx, float dy) Apply(int idx, POINT orig, double t, POINT mouse)
    {
        float dx = mouse.X - orig.X;
        float dy = mouse.Y - orig.Y;
        float dist = MathF.Sqrt(dx * dx + dy * dy);
        if (dist < 1) dist = 1;
        if (dist < AttractRadius)
        {
            float force = MaxPull * State.Intensity * (1f - dist / AttractRadius);
            return (dx / dist * force, dy / dist * force);
        }
        return (0, 0);
    }

    public void Reset() { }
}

// ── Effect Engine ───────────────────────────────────────────────────────────

public sealed class EffectEngine
{
    public List<IChaosEffect> Effects { get; } = [];
    public float SpeedMultiplier { get; set; } = 1.0f;
    public float MasterIntensity { get; set; } = 0.7f;
    public bool Active { get; set; }

    private long _startTimestamp;

    // Icon pool: only affect a subset of icons at a time
    public IconPool Pool { get; } = new();

    public EffectEngine()
    {
        Effects =
        [
            new SpinEffect(),
            new FleeEffect(),
            new DanceEffect(),
            new JitterEffect(),
            new WaveEffect(),
            new GravityEffect(),
            new MagnetEffect(),
            new TextEffect(),
            new PathEffect(),
        ];
        ResetTime();
    }

    public EffectState GetEffectState(string name)
    {
        foreach (var e in Effects)
            if (e.State.Name == name) return e.State;
        throw new KeyNotFoundException($"Unknown effect: {name}");
    }

    /// <summary>
    /// Compute new positions for icons based on active effects.
    /// Only icons in the active pool are affected; others stay at original positions.
    /// </summary>
    public Dictionary<int, (float X, float Y)> ComputePositions(
        Dictionary<int, POINT> originalPositions, POINT mousePos)
    {
        double t = (DateTime.UtcNow.Ticks - _startTimestamp) * 1e-7 * SpeedMultiplier;
        var result = new Dictionary<int, (float, float)>(originalPositions.Count);

        // Update pool (rotate subset every few seconds)
        Pool.Update(1.0 / 30.0);

        // Tell Dance effect how many icons are active
        int activeCount = Pool.ActiveIndices.Count;
        foreach (var effect in Effects)
        {
            if (effect is DanceEffect dance)
                dance.SetActiveCount(activeCount);
            if (effect is TextEffect text)
                text.SetActiveCount(activeCount);
            if (effect is PathEffect path)
                path.SetActiveCount(activeCount);
        }

        foreach (var (idx, orig) in originalPositions)
        {
            // Icons NOT in the active pool stay at original positions
            if (!Pool.IsActive(idx))
            {
                result[idx] = (orig.X, orig.Y);
                continue;
            }

            float dxTotal = 0, dyTotal = 0;

            foreach (var effect in Effects)
            {
                if (!effect.State.Enabled) continue;
                var (edx, edy) = effect.Apply(idx, orig, t, mousePos);
                if (effect.IsAbsolute)
                {
                    dxTotal += edx;
                    dyTotal += edy;
                }
                else
                {
                    float scale = effect.State.Intensity * MasterIntensity;
                    dxTotal += edx * scale;
                    dyTotal += edy * scale;
                }
            }

            result[idx] = (orig.X + dxTotal, orig.Y + dyTotal);
        }

        return result;
    }

    public void ResetPhysics()
    {
        foreach (var e in Effects)
            e.Reset();
    }

    public void ResetTime()
    {
        _startTimestamp = DateTime.UtcNow.Ticks;
    }
}

// ── Text (Word Formation) ──────────────────────────────────────────────────

public sealed class TextEffect : IChaosEffect
{
    public EffectState State { get; } = new("text", "Text", "A", "#74c7ec");
    public bool IsAbsolute => true;

    public float ViewportWidth { get; set; } = 1920f;
    public float ViewportHeight { get; set; } = 1080f;

    // Words to cycle through
    private string[] _words = ["HELLO", "CHAOS", "DESKTOP"];
    private int _currentWordIdx;
    private double _wordStartTime;
    private const float WordDuration = 6f;
    private const float TransitionTime = 2.5f;

    private readonly TextFormation _formation = new();

    // Cache current and previous word positions (absolute screen coords)
    private List<(float X, float Y)> _prevPositions = [];
    private List<(float X, float Y)> _currPositions = [];
    private int _knownCount = 15;

    public string[] Words
    {
        get => _words;
        set { _words = value; _currentWordIdx = 0; _formation.ClearCache(); }
    }

    public void SetActiveCount(int count) => _knownCount = count;

    public void SetViewport(float w, float h)
    {
        ViewportWidth = w; ViewportHeight = h;
        _formation.ViewportWidth = w; _formation.ViewportHeight = h;
        _formation.ClearCache();
    }

    public (float dx, float dy) Apply(int idx, POINT orig, double t, POINT mouse)
    {
        int n = Math.Max(_knownCount, idx + 1);

        // Advance word based on time
        double elapsed = t - _wordStartTime;
        int wordIdx = ((int)(elapsed / WordDuration)) % _words.Length;
        if (wordIdx != _currentWordIdx)
        {
            _prevPositions = new List<(float X, float Y)>(_currPositions);
            _currentWordIdx = wordIdx;
            _currPositions = _formation.GetPositions(_words[_currentWordIdx], n);
        }

        if (_currPositions.Count == 0)
            _currPositions = _formation.GetPositions(_words[_currentWordIdx], n);
        if (_prevPositions.Count == 0)
            _prevPositions = _currPositions;

        // Time within current word cycle
        double wordElapsed = elapsed - _currentWordIdx * WordDuration;
        float wordT = (float)(wordElapsed % WordDuration);

        // Smooth transition at start of each word, then STOP (blendT = 1)
        float blendT = MathF.Min(1f, wordT / TransitionTime);
        blendT = blendT * blendT * (3f - 2f * blendT); // smoothstep

        // Get target positions for this icon
        float currX, currY;
        if (idx < _currPositions.Count)
            (currX, currY) = _currPositions[idx];
        else
            (currX, currY) = (ViewportWidth / 2f, ViewportHeight / 2f);

        float prevX, prevY;
        if (idx < _prevPositions.Count)
            (prevX, prevY) = _prevPositions[idx];
        else
            (prevX, prevY) = (orig.X, orig.Y);

        // Blend from previous to current word positions
        float absX = prevX + (currX - prevX) * blendT;
        float absY = prevY + (currY - prevY) * blendT;

        // Return as offset from original desktop position
        float dx = absX - orig.X;
        float dy = absY - orig.Y;

        return (dx, dy);
    }

    public void Reset()
    {
        _currentWordIdx = 0;
        _wordStartTime = 0;
        _prevPositions.Clear();
        _currPositions.Clear();
    }
}

// ── Path (G-code Trajectory) ───────────────────────────────────────────────

public sealed class PathEffect : IChaosEffect
{
    public EffectState State { get; } = new("path", "Path", "~", "#f5c2e7");

    public float CenterX { get; set; } = 960f;
    public float CenterY { get; set; } = 540f;

    // Currently active trajectory
    private Trajectory? _trajectory;
    private int _knownCount = 15;

    // All available trajectories
    public List<Trajectory> AvailableTrajectories { get; } = TrajectoryFactory.GetAllBuiltin();

    public int CurrentTrajectoryIndex { get; set; }

    public void SetActiveCount(int count) => _knownCount = count;

    public void SetCenter(float cx, float cy) { CenterX = cx; CenterY = cy; }

    public void SelectTrajectory(int index)
    {
        if (index >= 0 && index < AvailableTrajectories.Count)
        {
            CurrentTrajectoryIndex = index;
            _trajectory = AvailableTrajectories[index];
        }
    }

    public (float dx, float dy) Apply(int idx, POINT orig, double t, POINT mouse)
    {
        if (_trajectory == null)
            _trajectory = AvailableTrajectories[0];

        float intensity = State.Intensity;
        int n = Math.Max(_knownCount, idx + 1);

        // Each icon follows the same path but offset in time
        // This creates a "snake following a trail" effect
        float pathDuration = _trajectory.Duration;
        float timeOffset = (float)idx / n * pathDuration; // spread icons along path

        float paramT = ((float)(t + timeOffset) / pathDuration);
        if (_trajectory.Loop)
            paramT = ((paramT % 1f) + 1f) % 1f;
        else
            paramT = Math.Clamp(paramT, 0f, 1f);

        var pos = _trajectory.Evaluate(paramT);

        // Absolute target = center + trajectory offset * intensity
        float absX = CenterX + pos.X * intensity;
        float absY = CenterY + pos.Y * intensity;

        // Small trail wiggle
        float wiggle = 5f * intensity * MathF.Sin((float)(t * 4.0 + idx * 1.2));
        absY += wiggle;

        // Convert to offset
        float dx = absX - orig.X;
        float dy = absY - orig.Y;

        return (dx, dy);
    }

    public void Reset()
    {
        _trajectory = null;
    }
}

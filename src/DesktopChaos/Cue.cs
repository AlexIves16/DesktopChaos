namespace DesktopChaos;

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// A single effect's state within a cue.
/// </summary>
public class CueEffectState
{
    public string Name { get; set; } = "";
    public bool Enabled { get; set; }
    public float Intensity { get; set; }
}

/// <summary>
/// A cue is a snapshot of ALL effect states at a given moment.
/// Like a DMX scene — stores every fader position.
/// </summary>
public class Cue
{
    public string Name { get; set; } = "Cue";
    public string Color { get; set; } = "#89b4fa"; // accent color for UI
    public List<CueEffectState> Effects { get; set; } = [];
    
    // Master controls stored in the cue
    public float MasterIntensity { get; set; } = 0.7f;
    public float Speed { get; set; } = 1.0f;
    public float SpringStiffness { get; set; } = 0.25f;
    public float SpringDamping { get; set; } = 0.75f;
    
    // Pool settings
    public double PoolFraction { get; set; } = 0.15;
    public double PoolRotateInterval { get; set; } = 5.0;

    /// <summary>
    /// Create a cue from the current state of the effect engine.
    /// </summary>
    public static Cue CaptureFromEngine(EffectEngine engine)
    {
        var cue = new Cue
        {
            Name = $"Cue {DateTime.Now:HH:mm:ss}",
            MasterIntensity = engine.MasterIntensity,
            Speed = engine.SpeedMultiplier,
            SpringStiffness = 0.25f, // TODO: get from desktop
            SpringDamping = 0.75f,
            PoolFraction = engine.Pool.PoolFraction,
            PoolRotateInterval = engine.Pool.RotateInterval,
        };

        foreach (var effect in engine.Effects)
        {
            cue.Effects.Add(new CueEffectState
            {
                Name = effect.State.Name,
                Enabled = effect.State.Enabled,
                Intensity = effect.State.Intensity,
            });
        }

        return cue;
    }

    /// <summary>
    /// Apply this cue's state to the effect engine (instant, no fade).
    /// </summary>
    public void ApplyToEngine(EffectEngine engine, DesktopInterop desktop)
    {
        engine.MasterIntensity = MasterIntensity;
        engine.SpeedMultiplier = Speed;
        engine.Pool.PoolFraction = PoolFraction;
        engine.Pool.RotateInterval = PoolRotateInterval;
        desktop.SpringStiffness = SpringStiffness;
        desktop.SpringDamping = SpringDamping;

        foreach (var cueEffect in Effects)
        {
            try
            {
                var state = engine.GetEffectState(cueEffect.Name);
                state.Enabled = cueEffect.Enabled;
                state.Intensity = cueEffect.Intensity;
            }
            catch (KeyNotFoundException) { /* effect removed? skip */ }
        }
    }

    /// <summary>
    /// Create an interpolated cue between two cues (for fade transitions).
    /// </summary>
    public static Cue Lerp(Cue from, Cue to, float t)
    {
        var result = new Cue
        {
            Name = t < 0.5f ? from.Name : to.Name,
            Color = t < 0.5f ? from.Color : to.Color,
            MasterIntensity = LerpVal(from.MasterIntensity, to.MasterIntensity, t),
            Speed = LerpVal(from.Speed, to.Speed, t),
            SpringStiffness = LerpVal(from.SpringStiffness, to.SpringStiffness, t),
            SpringDamping = LerpVal(from.SpringDamping, to.SpringDamping, t),
            PoolFraction = LerpVal(from.PoolFraction, to.PoolFraction, t),
            PoolRotateInterval = LerpVal(from.PoolRotateInterval, to.PoolRotateInterval, t),
        };

        // Interpolate effect states
        foreach (var fromEffect in from.Effects)
        {
            var toEffect = to.Effects.Find(e => e.Name == fromEffect.Name);
            if (toEffect != null)
            {
                result.Effects.Add(new CueEffectState
                {
                    Name = fromEffect.Name,
                    // Enabled = whichever is closer (can't lerp booleans)
                    Enabled = t < 0.5f ? fromEffect.Enabled : toEffect.Enabled,
                    Intensity = LerpVal(fromEffect.Intensity, toEffect.Intensity, t),
                });
            }
            else
            {
                result.Effects.Add(new CueEffectState
                {
                    Name = fromEffect.Name,
                    Enabled = fromEffect.Enabled,
                    // Fade out if not in target cue
                    Intensity = fromEffect.Intensity * (1f - t),
                });
            }
        }

        // Add effects that exist only in target cue (fade in)
        foreach (var toEffect in to.Effects)
        {
            if (result.Effects.Find(e => e.Name == toEffect.Name) == null)
            {
                result.Effects.Add(new CueEffectState
                {
                    Name = toEffect.Name,
                    Enabled = toEffect.Enabled,
                    Intensity = toEffect.Intensity * t,
                });
            }
        }

        return result;
    }

    private static float LerpVal(float a, float b, float t) => a + (b - a) * t;
    private static double LerpVal(double a, double b, double t) => a + (b - a) * t;
}

/// <summary>
/// A sequence is an ordered list of cues with transition timing.
/// Like a DMX chase or cuelist.
/// </summary>
public class Sequence
{
    public string Name { get; set; } = "Sequence";
    public List<SequenceStep> Steps { get; set; } = [];
    public bool Loop { get; set; } = true;
    
    /// <summary>
    /// Add a cue to the sequence with specified hold and fade times.
    /// </summary>
    public void AddStep(Cue cue, float holdTime = 5f, float fadeTime = 2f, string? note = null)
    {
        Steps.Add(new SequenceStep
        {
            Cue = cue,
            HoldTime = holdTime,
            FadeTime = fadeTime,
            Note = note ?? "",
        });
    }
}

/// <summary>
/// A single step in a sequence — references a cue with timing info.
/// </summary>
public class SequenceStep
{
    public Cue Cue { get; set; } = new();
    
    /// <summary>How long to hold this cue before fading to next (seconds)</summary>
    public float HoldTime { get; set; } = 5f;
    
    /// <summary>Fade transition time to next cue (seconds)</summary>
    public float FadeTime { get; set; } = 2f;
    
    /// <summary>Optional note for the operator</summary>
    public string Note { get; set; } = "";
}

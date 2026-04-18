namespace DesktopChaos;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

/// <summary>
/// Sequencer engine — plays back cues with smooth crossfades.
/// Like a DMX lighting console's playback engine.
/// 
/// State machine:
///   STOPPED → (Go) → HOLDING → (hold expires) → FADING → (fade done) → HOLDING → ...
///   Any → (Stop) → STOPPED
///   Any → (Go) → jump to next cue with fade
/// </summary>
public sealed class SequencerEngine
{
    public enum PlayState { Stopped, Holding, Fading }

    // ── Public State ─────────────────────────────────────────────────────

    public PlayState State { get; private set; } = PlayState.Stopped;
    
    /// <summary>Current active sequence</summary>
    public Sequence? CurrentSequence { get; set; }
    
    /// <summary>Index of the current step in the sequence</summary>
    public int CurrentStepIndex { get; private set; } = -1;
    
    /// <summary>Fade progress 0..1 during FADING state</summary>
    public float FadeProgress { get; private set; }
    
    /// <summary>Whether auto-advance is on (automatically go to next cue after hold)</summary>
    public bool AutoAdvance { get; set; } = true;
    
    /// <summary>Current effective cue (either held or interpolated during fade)</summary>
    public Cue? CurrentCue { get; private set; }

    // ── Events ───────────────────────────────────────────────────────────

    public event Action<SequencerEngine>? StateChanged;
    public event Action<int, Cue>? CueChanged; // (stepIndex, cue)
    
    // ── Private State ────────────────────────────────────────────────────

    private double _holdTimer;      // time spent holding current cue
    private double _fadeTimer;      // time spent fading
    private Cue? _fromCue;          // cue fading FROM
    private Cue? _toCue;            // cue fading TO
    
    // Cue list (standalone cues not in a sequence — like direct selects)
    private readonly List<Cue> _cueList = [];
    public IReadOnlyList<Cue> CueList => _cueList;
    
    // Sequences library
    private readonly List<Sequence> _sequences = [];
    public IReadOnlyList<Sequence> Sequences => _sequences;

    // ── Playback Control ─────────────────────────────────────────────────

    /// <summary>
    /// GO — advance to the next cue. If fading, snap to target first.
    /// </summary>
    public void Go()
    {
        if (CurrentSequence == null || CurrentSequence.Steps.Count == 0) return;

        // If currently fading, snap to target
        if (State == PlayState.Fading && _toCue != null)
        {
            CurrentCue = _toCue;
        }

        int nextIndex;
        if (CurrentStepIndex < 0)
        {
            nextIndex = 0;
        }
        else if (CurrentStepIndex < CurrentSequence.Steps.Count - 1)
        {
            nextIndex = CurrentStepIndex + 1;
        }
        else if (CurrentSequence.Loop)
        {
            nextIndex = 0;
        }
        else
        {
            // End of non-looping sequence
            Stop();
            return;
        }

        var nextStep = CurrentSequence.Steps[nextIndex];
        _fromCue = CurrentCue;
        _toCue = nextStep.Cue;
        CurrentStepIndex = nextIndex;

        if (_fromCue != null && nextStep.FadeTime > 0)
        {
            // Start fade transition
            State = PlayState.Fading;
            _fadeTimer = 0;
            FadeProgress = 0;
        }
        else
        {
            // Instant cut (no fade)
            CurrentCue = _toCue;
            State = PlayState.Holding;
            _holdTimer = 0;
            CueChanged?.Invoke(nextIndex, _toCue);
        }

        StateChanged?.Invoke(this);
    }

    /// <summary>
    /// GO to a specific cue by index.
    /// </summary>
    public void GoToCue(int index, float fadeTime = -1f)
    {
        if (CurrentSequence == null || index < 0 || index >= CurrentSequence.Steps.Count) return;

        var step = CurrentSequence.Steps[index];
        _fromCue = CurrentCue;
        _toCue = step.Cue;
        CurrentStepIndex = index;

        float ft = fadeTime >= 0 ? fadeTime : step.FadeTime;

        if (_fromCue != null && ft > 0)
        {
            State = PlayState.Fading;
            _fadeTimer = 0;
            FadeProgress = 0;
        }
        else
        {
            CurrentCue = _toCue;
            State = PlayState.Holding;
            _holdTimer = 0;
            CueChanged?.Invoke(index, _toCue);
        }

        StateChanged?.Invoke(this);
    }

    /// <summary>
    /// Stop playback. Icons continue with current effect state (frozen).
    /// </summary>
    public void Stop()
    {
        State = PlayState.Stopped;
        CurrentStepIndex = -1;
        _fromCue = null;
        _toCue = null;
        StateChanged?.Invoke(this);
    }

    /// <summary>
    /// Update each frame. Must be called from the animation loop.
    /// Returns the current effective cue (with fade interpolation applied).
    /// </summary>
    public Cue? Update(double dt)
    {
        switch (State)
        {
            case PlayState.Holding:
                _holdTimer += dt;
                if (CurrentSequence != null && AutoAdvance && CurrentStepIndex >= 0)
                {
                    float holdTime = CurrentSequence.Steps[CurrentStepIndex].HoldTime;
                    if (_holdTimer >= holdTime)
                    {
                        Go(); // auto-advance
                    }
                }
                return CurrentCue;

            case PlayState.Fading:
                if (_fromCue == null || _toCue == null) return CurrentCue;

                float fadeTime = 2f;
                if (CurrentSequence != null && CurrentStepIndex >= 0)
                    fadeTime = CurrentSequence.Steps[CurrentStepIndex].FadeTime;
                if (fadeTime <= 0) fadeTime = 0.1f;

                _fadeTimer += dt;
                FadeProgress = Math.Clamp((float)(_fadeTimer / fadeTime), 0f, 1f);

                // Use smooth ease-in-out curve
                float t = FadeProgress;
                t = t * t * (3f - 2f * t); // smoothstep

                CurrentCue = Cue.Lerp(_fromCue, _toCue, t);

                if (FadeProgress >= 1f)
                {
                    // Fade complete
                    CurrentCue = _toCue;
                    State = PlayState.Holding;
                    _holdTimer = 0;
                    CueChanged?.Invoke(CurrentStepIndex, _toCue);
                    StateChanged?.Invoke(this);
                }
                return CurrentCue;

            default:
                return CurrentCue;
        }
    }

    // ── Cue List Management ──────────────────────────────────────────────

    /// <summary>
    /// Record current state as a new cue and add to the cue list.
    /// </summary>
    public Cue RecordCue(EffectEngine engine)
    {
        var cue = Cue.CaptureFromEngine(engine);
        _cueList.Add(cue);
        return cue;
    }

    /// <summary>
    /// Delete a cue from the cue list.
    /// </summary>
    public void DeleteCue(int index)
    {
        if (index >= 0 && index < _cueList.Count)
            _cueList.RemoveAt(index);
    }

    /// <summary>
    /// Move a cue up/down in the list.
    /// </summary>
    public void MoveCue(int fromIndex, int toIndex)
    {
        if (fromIndex < 0 || fromIndex >= _cueList.Count) return;
        if (toIndex < 0 || toIndex >= _cueList.Count) return;
        var cue = _cueList[fromIndex];
        _cueList.RemoveAt(fromIndex);
        _cueList.Insert(toIndex, cue);
    }

    /// <summary>
    /// Create a sequence from the current cue list with specified timing.
    /// </summary>
    public Sequence CreateSequence(string name, float holdTime = 5f, float fadeTime = 2f)
    {
        var seq = new Sequence { Name = name };
        foreach (var cue in _cueList)
        {
            seq.AddStep(cue, holdTime, fadeTime);
        }
        _sequences.Add(seq);
        return seq;
    }

    // ── Persistence ──────────────────────────────────────────────────────

    private static readonly string AppDataPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DesktopChaos"
    );

    public void SaveCueList()
    {
        try
        {
            Directory.CreateDirectory(AppDataPath);
            var json = JsonSerializer.Serialize(_cueList, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(Path.Combine(AppDataPath, "cuelist.json"), json);
            Log.Info($"Saved {_cueList.Count} cues");
        }
        catch (Exception ex)
        {
            Log.Warn($"Failed to save cues: {ex.Message}");
        }
    }

    public void LoadCueList()
    {
        try
        {
            var path = Path.Combine(AppDataPath, "cuelist.json");
            if (!File.Exists(path)) return;
            var json = File.ReadAllText(path);
            var loaded = JsonSerializer.Deserialize<List<Cue>>(json);
            if (loaded != null)
            {
                _cueList.Clear();
                _cueList.AddRange(loaded);
                Log.Info($"Loaded {_cueList.Count} cues");
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Failed to load cues: {ex.Message}");
        }
    }

    public void SaveSequences()
    {
        try
        {
            Directory.CreateDirectory(AppDataPath);
            var json = JsonSerializer.Serialize(_sequences, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(Path.Combine(AppDataPath, "sequences.json"), json);
            Log.Info($"Saved {_sequences.Count} sequences");
        }
        catch (Exception ex)
        {
            Log.Warn($"Failed to save sequences: {ex.Message}");
        }
    }

    public void LoadSequences()
    {
        try
        {
            var path = Path.Combine(AppDataPath, "sequences.json");
            if (!File.Exists(path)) return;
            var json = File.ReadAllText(path);
            var loaded = JsonSerializer.Deserialize<List<Sequence>>(json);
            if (loaded != null)
            {
                _sequences.Clear();
                _sequences.AddRange(loaded);
                Log.Info($"Loaded {_sequences.Count} sequences");
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Failed to load sequences: {ex.Message}");
        }
    }
}

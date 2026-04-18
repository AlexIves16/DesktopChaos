namespace DesktopChaos;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

/// <summary>
/// Main application entry point and controller.
/// Connects DesktopInterop, EffectEngine, and ControlPanel.
/// Manages global hotkeys and the animation loop.
/// Uses a dedicated background thread for the animation loop to avoid
/// blocking the UI thread with synchronous SendMessage calls.
/// </summary>

public static class Program
{
    private static DesktopInterop _desktop = null!;
    private static EffectEngine _engine = null!;
    private static ControlPanel _panel = null!;
    private static IconRotator _rotator = null!;
    private static SequencerEngine _sequencer = null!;
    private static System.Windows.Forms.Timer _fpsTimer = null!;
    private static int _frameCount;
    private static int _fps;
    private static bool _consoleVisible = true;
    private static Thread? _animThread;
    private static volatile bool _animRunning;

    [STAThread]
    public static void Main(string[] args)
    {
        // Allocate console for debug output
        NativeMethods.AllocConsole();
        Console.WriteLine("=== Desktop Chaos Controller ===");
        Console.WriteLine();

        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

        _desktop = new DesktopInterop();
        _engine = new EffectEngine();
        _sequencer = new SequencerEngine();
        _panel = new ControlPanel();

        // Wire up panel events
        _panel.StartRequested += StartChaos;
        _panel.StopRequested += StopChaos;
        _panel.PanicRequested += Panic;
        _panel.RestoreRequested += Restore;
        _panel.EffectToggled += OnEffectToggled;
        _panel.EffectIntensityChanged += OnEffectIntensityChanged;
        _panel.SpeedChanged += OnSpeedChanged;
        _panel.MasterIntensityChanged += OnMasterIntensityChanged;
        _panel.SpringStiffnessChanged += OnSpringStiffnessChanged;
        _panel.SpringDampingChanged += OnSpringDampingChanged;
        _panel.PoolFractionChanged += OnPoolFractionChanged;

        // Text/Path wiring
        _panel.TextWordsChanged += OnTextWordsChanged;
        _panel.PathTrajectorySelected += OnPathTrajectorySelected;

        // Wire up sequencer events
        _panel.RecordCueRequested += OnRecordCue;
        _panel.GoCueRequested += OnGoCue;
        _panel.StopCueRequested += OnStopCue;
        _panel.PrevCueRequested += OnPrevCue;
        _panel.NextCueRequested += OnNextCue;
        _panel.DeleteCueRequested += OnDeleteCue;
        _panel.GoToCueRequested += OnGoToCue;
        _panel.MoveCueUpRequested += OnMoveCueUp;
        _panel.MoveCueDownRequested += OnMoveCueDown;
        _panel.AutoAdvanceChanged += OnAutoAdvanceChanged;
        _panel.SequenceSelected += OnSequenceSelected;

        // Connect to desktop
        Log.Info("Connecting to desktop...");
        if (!_desktop.Connect())
        {
            Log.Error("Failed to connect to desktop. Make sure desktop icons are visible.");
            Console.WriteLine("Press any key to exit...");
            Console.ReadKey();
            return;
        }

        // Save original positions
        var saved = _desktop.SaveOriginalPositions();
        Log.Info($"Desktop connected. {saved.Count} icons found.");

        // Initialize icon pool
        _engine.Pool.Initialize(saved);
        Log.Info($"Icon pool initialized: {_engine.Pool.ActiveIndices.Count} active icons (of {saved.Count})");

        // Initialize icon rotator for real HICON rotation
        _rotator = new IconRotator(_desktop.ListViewHandle, _desktop.ProcessHandle, _desktop.SharedMemHandle);
        if (_rotator.Initialize())
            Log.Info("Icon rotator initialized (real HICON rotation available)");
        else
            Log.Warn("Icon rotator failed - will use position-based effects only");

        // Set gravity floor + dance center
        var screen = Screen.PrimaryScreen;
        if (screen != null)
        {
            foreach (var e in _engine.Effects)
            {
                if (e is GravityEffect grav)
                    grav.SetFloor(screen.Bounds.Height - 80);
                if (e is DanceEffect dance)
                {
                    dance.CenterX = screen.WorkingArea.Width / 2f;
                    dance.CenterY = screen.WorkingArea.Height / 2f;
                }
                if (e is TextEffect textEff)
                    textEff.SetViewport(screen.WorkingArea.Width, screen.WorkingArea.Height);
                if (e is PathEffect pathEff)
                    pathEff.SetCenter(screen.WorkingArea.Width / 2f, screen.WorkingArea.Height / 2f);
            }
        }

        // FPS display timer (runs on UI thread)
        _fpsTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _fpsTimer.Tick += (_, _) =>
        {
            _fps = Interlocked.Exchange(ref _frameCount, 0);
            if (_engine.Active)
            {
                int count = _desktop.IconCount;
                _panel.UpdateStatus($"{_fps} FPS | {count} icons");
            }
        };

        // Register global hotkeys on a hidden message-only window
        var hotkeyWindow = new HotkeyWindow();
        hotkeyWindow.HotkeyPressed += OnHotkey;

        uint mods = NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT;
        NativeMethods.RegisterHotKey(hotkeyWindow.Handle, NativeMethods.HOTKEY_TOGGLE_PANEL, mods, NativeMethods.VK_H);
        NativeMethods.RegisterHotKey(hotkeyWindow.Handle, NativeMethods.HOTKEY_PANIC, mods, NativeMethods.VK_P);
        NativeMethods.RegisterHotKey(hotkeyWindow.Handle, NativeMethods.HOTKEY_QUIT, mods, NativeMethods.VK_Q);
        NativeMethods.RegisterHotKey(hotkeyWindow.Handle, NativeMethods.HOTKEY_TOGGLE_CONSOLE, mods, NativeMethods.VK_C);
        Log.Info("Global hotkeys registered (Ctrl+Shift+H/P/Q/C)");

        // Load saved cues and sequences
        _sequencer.LoadCueList();
        _sequencer.LoadSequences();
        _panel.UpdateCueList(new List<Cue>(_sequencer.CueList));
        _panel.UpdateSequenceList(new List<Sequence>(_sequencer.Sequences));

        // Show panel
        _panel.FadeIn();
        Log.Info("Control panel shown. Ready!");

        Application.Run();

        // Cleanup
        Panic();
        _animRunning = false;
        _animThread?.Join(1000);
        NativeMethods.UnregisterHotKey(hotkeyWindow.Handle, NativeMethods.HOTKEY_TOGGLE_PANEL);
        NativeMethods.UnregisterHotKey(hotkeyWindow.Handle, NativeMethods.HOTKEY_PANIC);
        NativeMethods.UnregisterHotKey(hotkeyWindow.Handle, NativeMethods.HOTKEY_QUIT);
        NativeMethods.UnregisterHotKey(hotkeyWindow.Handle, NativeMethods.HOTKEY_TOGGLE_CONSOLE);
        _desktop.Dispose();
        Log.Info("Goodbye!");
    }

    // ── Chaos Control ───────────────────────────────────────────────────────

    private static void StartChaos()
    {
        _engine.Active = true;
        _engine.ResetPhysics();
        _engine.ResetTime();

        // Start background animation thread
        if (_animThread == null || !_animThread.IsAlive)
        {
            _animRunning = true;
            _animThread = new Thread(AnimationLoop)
            {
                Name = "ChaosAnim",
                IsBackground = true,
                Priority = ThreadPriority.AboveNormal,
            };
            _animThread.Start();
        }

        _fpsTimer.Start();
        _panel.UpdateStatus("ACTIVE");
        Log.Info("Chaos STARTED!");
    }

    private static void StopChaos()
    {
        _engine.Active = false;
        _fpsTimer.Stop();
        _desktop.SmoothRestoreOriginalPositions();
        _engine.ResetPhysics();
        _panel.UpdateStatus("STOPPED");
        Log.Info("Chaos stopped. Animating icons back.");
    }

    private static void Panic()
    {
        _engine.Active = false;
        _animRunning = false;
        _fpsTimer.Stop();
        _rotator.RestoreAll();
        _desktop.RestoreAutoArrange();
        _desktop.RestoreGridAlignment();
        _desktop.RestoreOriginalPositions();
        _engine.ResetPhysics();
        _panel.UpdateStatus("PANIC!");
        Log.Info("PANIC! Icons restored immediately.");
    }

    private static void Restore()
    {
        _desktop.SmoothRestoreOriginalPositions();
        _engine.ResetPhysics();
        _engine.ResetTime();
        _panel.UpdateStatus("Restoring...");
        Log.Info("Smoothly restoring icons...");
    }

    // ── Panel Event Handlers ────────────────────────────────────────────────

    private static void OnEffectToggled(string name, bool enabled)
    {
        var state = _engine.GetEffectState(name);
        state.Enabled = enabled;
        if (enabled)
        {
            foreach (var e in _engine.Effects)
                if (e.State.Name == name) e.Reset();
        }
        Log.Info($"Effect '{name}' {(enabled ? "ENABLED" : "DISABLED")}");
    }

    private static void OnEffectIntensityChanged(string name, float intensity)
    {
        var state = _engine.GetEffectState(name);
        state.Intensity = intensity;
    }

    private static void OnSpeedChanged(float speed)
    {
        _engine.SpeedMultiplier = speed;
    }

    private static void OnMasterIntensityChanged(float val)
    {
        _engine.MasterIntensity = val;
    }

    private static void OnSpringStiffnessChanged(float stiffness)
    {
        _desktop.SpringStiffness = stiffness;
    }

    private static void OnSpringDampingChanged(float damping)
    {
        _desktop.SpringDamping = damping;
    }

    private static void OnPoolFractionChanged(float fraction)
    {
        _engine.Pool.PoolFraction = fraction;
        Log.Info($"Pool fraction: {fraction:P0}");
    }

    private static void OnTextWordsChanged(string words)
    {
        foreach (var e in _engine.Effects)
        {
            if (e is TextEffect textEff)
            {
                textEff.Words = words.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                Log.Info($"Text words: {words}");
            }
        }
    }

    private static void OnPathTrajectorySelected(int index)
    {
        foreach (var e in _engine.Effects)
        {
            if (e is PathEffect pathEff)
            {
                pathEff.SelectTrajectory(index);
                Log.Info($"Path trajectory: {pathEff.AvailableTrajectories[index].Name}");
            }
        }
    }

    // ── Sequencer Event Handlers ──────────────────────────────────────────

    private static void OnRecordCue()
    {
        var cue = _sequencer.RecordCue(_engine);
        _panel.UpdateCueList(new List<Cue>(_sequencer.CueList));
        _sequencer.SaveCueList();
        Log.Info($"Recorded cue: {cue.Name}");
    }

    private static void OnGoCue()
    {
        // If no sequence is loaded, create one from cue list on-the-fly
        if (_sequencer.CurrentSequence == null && _sequencer.CueList.Count > 0)
        {
            var (holdTime, fadeTime) = _panel.GetCueTiming();
            var seq = new Sequence { Name = "Live", Loop = true };
            foreach (var cue in _sequencer.CueList)
                seq.AddStep(cue, holdTime, fadeTime);
            _sequencer.CurrentSequence = seq;
        }

        if (!_engine.Active) StartChaos();
        _sequencer.Go();
        Log.Info("Sequencer: GO");
    }

    private static void OnStopCue()
    {
        _sequencer.Stop();
        Log.Info("Sequencer: STOP");
    }

    private static void OnPrevCue()
    {
        if (_sequencer.CurrentStepIndex > 0)
        {
            _sequencer.GoToCue(_sequencer.CurrentStepIndex - 1);
            Log.Info($"Sequencer: PREV → cue {_sequencer.CurrentStepIndex}");
        }
    }

    private static void OnNextCue()
    {
        if (_sequencer.CurrentSequence != null &&
            _sequencer.CurrentStepIndex < _sequencer.CurrentSequence.Steps.Count - 1)
        {
            _sequencer.GoToCue(_sequencer.CurrentStepIndex + 1);
            Log.Info($"Sequencer: NEXT → cue {_sequencer.CurrentStepIndex}");
        }
    }

    private static void OnDeleteCue(int index)
    {
        _sequencer.DeleteCue(index);
        _panel.UpdateCueList(new List<Cue>(_sequencer.CueList));
        _sequencer.SaveCueList();
    }

    private static void OnGoToCue(int index)
    {
        if (!_engine.Active) StartChaos();

        // Build sequence from cue list if needed
        if (_sequencer.CurrentSequence == null && _sequencer.CueList.Count > 0)
        {
            var (holdTime, fadeTime) = _panel.GetCueTiming();
            var seq = new Sequence { Name = "Live", Loop = true };
            foreach (var cue in _sequencer.CueList)
                seq.AddStep(cue, holdTime, fadeTime);
            _sequencer.CurrentSequence = seq;
        }

        _sequencer.GoToCue(index);
        Log.Info($"Sequencer: GO TO cue {index}");
    }

    private static void OnMoveCueUp(int index)
    {
        _sequencer.MoveCue(index, index - 1);
        _panel.UpdateCueList(new List<Cue>(_sequencer.CueList));
        _sequencer.SaveCueList();
    }

    private static void OnMoveCueDown(int index)
    {
        _sequencer.MoveCue(index, index + 1);
        _panel.UpdateCueList(new List<Cue>(_sequencer.CueList));
        _sequencer.SaveCueList();
    }

    private static void OnAutoAdvanceChanged(bool auto)
    {
        _sequencer.AutoAdvance = auto;
    }

    private static void OnSequenceSelected(int index)
    {
        if (index >= 0 && index < _sequencer.Sequences.Count)
        {
            _sequencer.CurrentSequence = _sequencer.Sequences[index];
            Log.Info($"Loaded sequence: {_sequencer.Sequences[index].Name}");
        }
    }

    // ── Background Animation Loop ───────────────────────────────────────────

    private static void AnimationLoop()
    {
        Log.Info("Animation thread started");
        var sw = new Stopwatch();
        sw.Start();

        while (_animRunning)
        {
            try
            {
                if (!_desktop.IsConnected)
                {
                    Thread.Sleep(100);
                    continue;
                }

                var original = _desktop.OriginalPositions;
                if (original.Count == 0)
                {
                    Thread.Sleep(16);
                    continue;
                }

                // Step 0: Apply sequencer cue if playing (crossfade between cues)
                if (_sequencer.State != SequencerEngine.PlayState.Stopped)
                {
                    var cue = _sequencer.Update(1.0 / 30.0);
                    cue?.ApplyToEngine(_engine, _desktop);
                    _panel.UpdateSequencerState(_sequencer);
                    if (cue != null)
                        _panel.UpdateFaderFromCue(cue);
                }

                // Step 1: Compute target positions from effects
                if (_engine.Active)
                {
                    var mousePos = DesktopInterop.GetCursorPos();
                    var targetPositions = _engine.ComputePositions(original, mousePos);
                    _desktop.SetTargetPositions(targetPositions);
                }

                // Step 2: Interpolate visual positions toward targets (spring physics)
                _desktop.Interpolate(1f / 30f);

                // Step 3: Send ALL positions directly
                _desktop.SendVisualPositions(batchSize: 150);

                Interlocked.Increment(ref _frameCount);

                // Yield
                var elapsed = sw.ElapsedMilliseconds;
                var targetMs = 16;
                if (elapsed < targetMs)
                    Thread.Sleep((int)(targetMs - elapsed));
                sw.Restart();
            }
            catch (Exception ex)
            {
                Log.Error($"Anim error: {ex.Message}");
                Thread.Sleep(100);
            }
        }

        Log.Info("Animation thread stopped");
    }

    // ── Hotkey Handler ──────────────────────────────────────────────────────

    private static void OnHotkey(int id)
    {
        switch (id)
        {
            case NativeMethods.HOTKEY_TOGGLE_PANEL:
                _panel.ToggleVisibility();
                Log.Info("Hotkey: Toggle panel");
                break;
            case NativeMethods.HOTKEY_PANIC:
                Panic();
                break;
            case NativeMethods.HOTKEY_QUIT:
                Log.Info("Hotkey: Quit requested");
                Application.Exit();
                break;
            case NativeMethods.HOTKEY_TOGGLE_CONSOLE:
                ToggleConsole();
                break;
        }
    }

    private static void ToggleConsole()
    {
        if (_consoleVisible)
        {
            var hwnd = NativeMethods.GetConsoleWindow();
            if (hwnd != IntPtr.Zero)
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_HIDE);
            _consoleVisible = false;
        }
        else
        {
            var hwnd = NativeMethods.GetConsoleWindow();
            if (hwnd != IntPtr.Zero)
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOW);
            else
                NativeMethods.AllocConsole();
            _consoleVisible = true;
        }
    }
}

/// <summary>
/// Hidden message-only window that receives WM_HOTKEY messages.
/// </summary>
public sealed class HotkeyWindow : NativeWindow
{
    public event Action<int>? HotkeyPressed;

    public HotkeyWindow()
    {
        CreateHandle(new CreateParams
        {
            Parent = new IntPtr(-3), // HWND_MESSAGE (message-only window)
        });
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_HOTKEY)
        {
            HotkeyPressed?.Invoke((int)m.WParam);
        }
        base.WndProc(ref m);
    }
}

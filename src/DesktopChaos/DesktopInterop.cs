namespace DesktopChaos;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

/// <summary>
/// Manages desktop icon positions with smooth interpolation.
/// 
/// The key insight: SendMessage(LVM_SETITEMPOSITION) is synchronous cross-process IPC,
/// each call takes ~5-15ms. With 100+ icons, we can't move them all every frame.
/// 
/// Solution: Maintain "visual positions" in our process (fast), interpolate them
/// toward "target positions" from effects (smooth), then send only the visual
/// positions to the desktop. Use round-robin batching to spread SendMessage calls
/// across frames.
/// </summary>
public sealed class DesktopInterop : IDisposable
{
    private IntPtr _listview = IntPtr.Zero;
    private IntPtr _process = IntPtr.Zero;
    private IntPtr _sharedMem = IntPtr.Zero;
    private bool _connected;
    private int _originalListViewStyle; // saved to restore later

    private Dictionary<int, POINT> _originalPositions = [];

    // ── Smooth Interpolation State ──────────────────────────────────────
    // Target positions: where effects want icons to be (updated every frame)
    private Dictionary<int, float> _targetX = [];
    private Dictionary<int, float> _targetY = [];

    // Visual positions: where icons appear to be (smoothed, sent to desktop)
    private Dictionary<int, float> _visualX = [];
    private Dictionary<int, float> _visualY = [];

    // Velocity for spring/damping interpolation
    private Dictionary<int, float> _velX = [];
    private Dictionary<int, float> _velY = [];

    // What we last actually sent to the desktop (to skip redundant sends)
    private Dictionary<int, POINT> _lastSentPositions = [];

    // Interpolation settings
    public float LerpFactor { get; set; } = 0.12f;       // 0.0..1.0, higher = snappier
    public float SpringStiffness { get; set; } = 0.25f;  // spring force (was 0.08, too slow)
    public float SpringDamping { get; set; } = 0.75f;    // 0.0..1.0, higher = more bounce (was 0.85)
    public bool UseSpringPhysics { get; set; } = true;   // spring vs simple lerp

    // Round-robin batch index
    private int _staggerIndex;

    private static readonly string AppDataPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DesktopChaos"
    );
    private static readonly string PositionsFilePath = Path.Combine(AppDataPath, "positions.json");

    public bool IsConnected => _connected;
    public int IconCount => _connected ? GetIconCount() : 0;
    public Dictionary<int, POINT> OriginalPositions => new(_originalPositions);

    // Expose handles for IconRotator
    public IntPtr ListViewHandle => _listview;
    public IntPtr ProcessHandle => _process;
    public IntPtr SharedMemHandle => _sharedMem;

    /// <summary>
    /// Connect to the desktop ListView control.
    /// </summary>
    public bool Connect()
    {
        try
        {
            _listview = FindDesktopListView();
            if (_listview == IntPtr.Zero)
            {
                Log.Error("Could not find desktop ListView window");
                return false;
            }

            NativeMethods.GetWindowThreadProcessId(_listview, out uint pid);
            _process = NativeMethods.OpenProcess(
                NativeMethods.PROCESS_VM_OPERATION | NativeMethods.PROCESS_VM_READ | NativeMethods.PROCESS_VM_WRITE,
                false, pid
            );
            if (_process == IntPtr.Zero)
            {
                Log.Error("Could not open explorer process");
                return false;
            }

            _sharedMem = NativeMethods.VirtualAllocEx(
                _process, IntPtr.Zero,
                (IntPtr)System.Runtime.InteropServices.Marshal.SizeOf<POINT>(),
                NativeMethods.MEM_COMMIT | NativeMethods.MEM_RESERVE,
                NativeMethods.PAGE_READWRITE
            );
            if (_sharedMem == IntPtr.Zero)
            {
                Log.Error("Could not allocate shared memory");
                return false;
            }

            _connected = true;

            // Save original ListView style and disable auto-arrange
            _originalListViewStyle = NativeMethods.GetWindowLong(_listview, NativeMethods.GWL_STYLE);
            DisableAutoArrange();

            // Disable grid alignment via registry (requires explorer restart to take full effect)
            DisableGridAlignment();

            Log.Info($"Connected to desktop ListView (handle=0x{_listview:X8})");
            Log.Info($"ListView style: 0x{_originalListViewStyle:X8} (auto-arrange disabled)");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error($"Connection failed: {ex.Message}");
            return false;
        }
    }

    public void Dispose()
    {
        RestoreAutoArrange();

        if (_sharedMem != IntPtr.Zero && _process != IntPtr.Zero)
        {
            NativeMethods.VirtualFreeEx(_process, _sharedMem, IntPtr.Zero, NativeMethods.MEM_RELEASE);
            _sharedMem = IntPtr.Zero;
        }
        if (_process != IntPtr.Zero)
        {
            NativeMethods.CloseHandle(_process);
            _process = IntPtr.Zero;
        }
        _listview = IntPtr.Zero;
        _connected = false;
        Log.Info("Disconnected from desktop ListView");
    }

    public int GetIconCount()
    {
        if (_listview == IntPtr.Zero) return 0;
        return (int)NativeMethods.SendMessage(_listview, NativeMethods.LVM_GETITEMCOUNT, IntPtr.Zero, IntPtr.Zero);
    }

    public POINT GetIconPosition(int index)
    {
        if (_listview == IntPtr.Zero || _sharedMem == IntPtr.Zero || _process == IntPtr.Zero)
            return default;

        NativeMethods.SendMessage(_listview, NativeMethods.LVM_GETITEMPOSITION, (IntPtr)index, _sharedMem);
        NativeMethods.ReadProcessMemory(_process, _sharedMem, out POINT point,
            (IntPtr)System.Runtime.InteropServices.Marshal.SizeOf<POINT>(), out _);
        return point;
    }

    public void SetIconPosition(int index, int x, int y)
    {
        if (_listview == IntPtr.Zero) return;
        IntPtr lParam = (IntPtr)((y & 0xFFFF) << 16 | (x & 0xFFFF));
        NativeMethods.SendMessage(_listview, NativeMethods.LVM_SETITEMPOSITION, (IntPtr)index, lParam);
    }

    public Dictionary<int, POINT> GetAllPositions()
    {
        int count = GetIconCount();
        var positions = new Dictionary<int, POINT>(count);
        for (int i = 0; i < count; i++)
        {
            positions[i] = GetIconPosition(i);
        }
        return positions;
    }

    // ── Smooth Animation System ────────────────────────────────────────────

    /// <summary>
    /// Update target positions from the effects engine.
    /// Called every animation frame before Interpolate().
    /// </summary>
    public void SetTargetPositions(Dictionary<int, (float X, float Y)> targets)
    {
        foreach (var (idx, (tx, ty)) in targets)
        {
            _targetX[idx] = tx;
            _targetY[idx] = ty;

            // Initialize visual position if this is a new icon
            if (!_visualX.ContainsKey(idx))
            {
                _visualX[idx] = tx;
                _visualY[idx] = ty;
                _velX[idx] = 0f;
                _velY[idx] = 0f;
            }
        }
    }

    /// <summary>
    /// Interpolate visual positions toward target positions.
    /// Uses spring physics (stiffness + damping) for natural-looking motion,
    /// or simple exponential lerp for snappier response.
    /// Call this every frame, then call SendVisualPositions().
    /// </summary>
    public void Interpolate(float dt = 1f / 30f)
    {
        if (UseSpringPhysics)
        {
            foreach (var (idx, tx) in _targetX)
            {
                if (!_visualY.TryGetValue(idx, out _)) continue;

                float vx = _velX.GetValueOrDefault(idx, 0f);
                float vy = _velY.GetValueOrDefault(idx, 0f);
                float cx = _visualX[idx];
                float cy = _visualY[idx];
                float ty = _targetY[idx];

                // Spring force toward target
                float forceX = (tx - cx) * SpringStiffness;
                float forceY = (ty - cy) * SpringStiffness;

                // Apply force with damping
                vx = (vx + forceX) * SpringDamping;
                vy = (vy + forceY) * SpringDamping;

                // Clamp velocity to prevent explosion
                const float maxVel = 500f;
                vx = Math.Clamp(vx, -maxVel, maxVel);
                vy = Math.Clamp(vy, -maxVel, maxVel);

                _visualX[idx] = cx + vx;
                _visualY[idx] = cy + vy;
                _velX[idx] = vx;
                _velY[idx] = vy;
            }
        }
        else
        {
            // Simple exponential lerp
            float t = Math.Clamp(LerpFactor, 0.01f, 1f);
            float oneMinusT = 1f - t;

            foreach (var (idx, tx) in _targetX)
            {
                if (!_visualY.TryGetValue(idx, out _)) continue;
                _visualX[idx] = _visualX[idx] * oneMinusT + tx * t;
                _visualY[idx] = _visualY[idx] * oneMinusT + _targetY[idx] * t;
            }
        }
    }

    /// <summary>
    /// Send visual positions to the desktop, using round-robin batching
    /// to avoid blocking. Only sends icons whose visual position differs
    /// from what was last sent.
    /// </summary>
    public void SendVisualPositions(int batchSize = 25)
    {
        int sent = 0;
        int skipped = 0;
        var keys = new List<int>(_visualX.Keys);
        int count = keys.Count;

        for (int i = 0; i < count && (sent + skipped) < batchSize + 50; i++)
        {
            int arrayIdx = (_staggerIndex + i) % count;
            int idx = keys[arrayIdx];

            int x = (int)_visualX[idx];
            int y = (int)_visualY[idx];

            // Skip if position unchanged since last send
            if (_lastSentPositions.TryGetValue(idx, out var last))
            {
                if (last.X == x && last.Y == y)
                {
                    skipped++;
                    continue;
                }
            }

            SetIconPosition(idx, x, y);
            _lastSentPositions[idx] = new POINT(x, y);
            sent++;
            if (sent >= batchSize) break;
        }

        _staggerIndex = (_staggerIndex + batchSize) % Math.Max(count, 1);

        // Debug: log every 60 frames
        _sendDebugCounter++;
        if (_sendDebugCounter >= 60)
        {
            _sendDebugCounter = 0;
            if (_visualX.Count > 0 && _targetX.Count > 0)
            {
                int dbgIdx = 0;
                if (_visualX.ContainsKey(dbgIdx) && _targetX.ContainsKey(dbgIdx))
                {
                    float dx = _visualX[dbgIdx] - _targetX[dbgIdx];
                    float dy = _visualY[dbgIdx] - _targetY[dbgIdx];
                    Log.Info($"[Anim] sent={sent} skip={skipped} | icon0: visual=({_visualX[dbgIdx]:F1},{_visualY[dbgIdx]:F1}) target=({_targetX[dbgIdx]:F1},{_targetY[dbgIdx]:F1}) delta=({dx:F1},{dy:F1})");
                }
                else
                {
                    Log.Info($"[Anim] sent={sent} skip={skipped} targets={_targetX.Count} visual={_visualX.Count}");
                }
            }
        }
    }
    private int _sendDebugCounter;

    /// <summary>
    /// Reset visual positions to original (for smooth return animation).
    /// Sets targets to original positions instead of instantly teleporting.
    /// </summary>
    public void AnimateBackToOriginal()
    {
        foreach (var (idx, pt) in _originalPositions)
        {
            _targetX[idx] = pt.X;
            _targetY[idx] = pt.Y;
            // Don't reset visual/velocity — let spring animate them back smoothly
        }
    }

    /// <summary>
    /// Check if all icons have returned close to their original positions.
    /// </summary>
    public bool IsSettled(float threshold = 1.0f)
    {
        foreach (var (idx, pt) in _originalPositions)
        {
            if (!_visualX.TryGetValue(idx, out var vx)) return false;
            if (!_visualY.TryGetValue(idx, out var vy)) return false;

            float dx = vx - pt.X;
            float dy = vy - pt.Y;
            float velMag = MathF.Abs(_velX.GetValueOrDefault(idx, 0f)) + MathF.Abs(_velY.GetValueOrDefault(idx, 0f));

            if (dx * dx + dy * dy > threshold * threshold || velMag > threshold)
                return false;
        }
        return true;
    }

    // ── Auto Arrange Control ───────────────────────────────────────────

    /// <summary>
    /// Disable auto-arrange and snap-to-grid on the desktop ListView.
    /// This is REQUIRED for LVM_SETITEMPOSITION to work on Windows 10/11.
    /// Without this, Windows immediately resets icon positions after we set them.
    /// </summary>
    public void DisableAutoArrange()
    {
        if (_listview == IntPtr.Zero) return;

        int style = NativeMethods.GetWindowLong(_listview, NativeMethods.GWL_STYLE);
        int newStyle = style;

        // Remove LVS_AUTOARRANGE (0x0100) and LVS_SNAPTOGRID (0x80000)
        bool wasAutoArrange = (style & NativeMethods.LVS_AUTOARRANGE) != 0;
        bool wasSnapToGrid = (style & NativeMethods.LVS_SNAPTOGRID) != 0;

        newStyle &= ~(int)NativeMethods.LVS_AUTOARRANGE;
        newStyle &= ~(int)NativeMethods.LVS_SNAPTOGRID;

        if (newStyle != style)
        {
            NativeMethods.SetWindowLong(_listview, NativeMethods.GWL_STYLE, newStyle);
            Log.Info($"ListView style changed: auto-arrange={wasAutoArrange}, snap-to-grid={wasSnapToGrid} -> DISABLED");
        }
        else
        {
            Log.Info("Auto-arrange already disabled");
        }
    }

    /// <summary>
    /// Restore the original ListView style (re-enable auto-arrange if it was on).
    /// </summary>
    public void RestoreAutoArrange()
    {
        if (_listview == IntPtr.Zero) return;

        int currentStyle = NativeMethods.GetWindowLong(_listview, NativeMethods.GWL_STYLE);
        if (currentStyle != _originalListViewStyle)
        {
            NativeMethods.SetWindowLong(_listview, NativeMethods.GWL_STYLE, _originalListViewStyle);
            Log.Info("Restored original ListView style");
        }
    }

    // ── Grid Alignment via Registry ─────────────────────────────────────

    private int _originalFFlags;
    private bool _gridDisabled;
    private static readonly string DesktopRegPath = @"Software\Microsoft\Windows\Shell\Bags\1\Desktop";

    /// <summary>
    /// Disable "Align icons to grid" and "Auto arrange" via registry FFlags.
    /// FWF_AUTOARRANGE = 0x0002, FWF_SNAPTOGRID = 0x0008
    /// </summary>
    public void DisableGridAlignment()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(DesktopRegPath, true);
            if (key == null)
            {
                Log.Warn("Could not open desktop registry key");
                return;
            }

            int fflags = (int)key.GetValue("FFlags", 0);
            _originalFFlags = fflags;

            bool wasAutoArrange = (fflags & 0x02) != 0;
            bool wasSnapToGrid = (fflags & 0x08) != 0;

            if (wasAutoArrange || wasSnapToGrid)
            {
                int newFflags = fflags & ~0x02 & ~0x08;
                key.SetValue("FFlags", newFflags);
                _gridDisabled = true;
                Log.Info($"Grid alignment disabled via registry (was: AutoArrange={wasAutoArrange}, SnapToGrid={wasSnapToGrid})");
            }
            else
            {
                Log.Info("Grid alignment already disabled in registry");
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Failed to disable grid via registry: {ex.Message}");
        }
    }

    /// <summary>
    /// Restore original FFlags in registry.
    /// </summary>
    public void RestoreGridAlignment()
    {
        if (!_gridDisabled) return;
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(DesktopRegPath, true);
            if (key != null)
            {
                key.SetValue("FFlags", _originalFFlags);
                Log.Info("Restored original grid alignment settings");
            }
            _gridDisabled = false;
        }
        catch (Exception ex)
        {
            Log.Warn($"Failed to restore grid: {ex.Message}");
        }
    }

    // ── Save/Restore ────────────────────────────────────────────────────────

    public Dictionary<int, POINT> SaveOriginalPositions()
    {
        _originalPositions = GetAllPositions();

        // Initialize visual/target to original positions
        _visualX.Clear(); _visualY.Clear();
        _targetX.Clear(); _targetY.Clear();
        _velX.Clear(); _velY.Clear();
        _lastSentPositions.Clear();
        _staggerIndex = 0;

        foreach (var (idx, pt) in _originalPositions)
        {
            _visualX[idx] = pt.X;
            _visualY[idx] = pt.Y;
            _targetX[idx] = pt.X;
            _targetY[idx] = pt.Y;
            _velX[idx] = 0f;
            _velY[idx] = 0f;
        }

        // Persist to JSON
        try
        {
            Directory.CreateDirectory(AppDataPath);
            var dict = new Dictionary<string, string>();
            foreach (var (idx, pt) in _originalPositions)
                dict[idx.ToString()] = $"{pt.X},{pt.Y}";
            var json = JsonSerializer.Serialize(dict, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(PositionsFilePath, json);
            Log.Info($"Saved {_originalPositions.Count} icon positions to {PositionsFilePath}");
        }
        catch (Exception ex)
        {
            Log.Warn($"Failed to persist positions: {ex.Message}");
        }

        return new Dictionary<int, POINT>(_originalPositions);
    }

    /// <summary>
    /// Instantly restore icons to original positions (for panic).
    /// </summary>
    public void RestoreOriginalPositions()
    {
        if (_originalPositions.Count == 0) return;

        foreach (var (idx, pt) in _originalPositions)
        {
            SetIconPosition(idx, pt.X, pt.Y);
        }

        // Reset all interpolation state
        foreach (var (idx, pt) in _originalPositions)
        {
            _visualX[idx] = pt.X;
            _visualY[idx] = pt.Y;
            _targetX[idx] = pt.X;
            _targetY[idx] = pt.Y;
            _velX[idx] = 0f;
            _velY[idx] = 0f;
        }
        _lastSentPositions.Clear();
        _staggerIndex = 0;
        Log.Info("Restored original icon positions");
    }

    /// <summary>
    /// Smoothly animate icons back to original positions.
    /// </summary>
    public void SmoothRestoreOriginalPositions()
    {
        AnimateBackToOriginal();
        Log.Info("Animating icons back to original positions");
    }

    public static Dictionary<int, POINT>? LoadSavedPositions()
    {
        try
        {
            if (!File.Exists(PositionsFilePath)) return null;
            var json = File.ReadAllText(PositionsFilePath);
            var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            if (dict == null) return null;

            var positions = new Dictionary<int, POINT>();
            foreach (var (key, val) in dict)
            {
                var parts = val.Split(',');
                if (parts.Length == 2 && int.TryParse(key, out int idx)
                    && int.TryParse(parts[0], out int x) && int.TryParse(parts[1], out int y))
                {
                    positions[idx] = new POINT(x, y);
                }
            }
            return positions;
        }
        catch
        {
            return null;
        }
    }

    public static POINT GetCursorPos()
    {
        NativeMethods.GetCursorPos(out POINT pt);
        return pt;
    }

    // ── Private helpers ─────────────────────────────────────────────────────

    private IntPtr FindDesktopListView()
    {
        IntPtr progman = NativeMethods.FindWindow("Progman", "Program Manager");
        if (progman != IntPtr.Zero)
        {
            IntPtr shellView = NativeMethods.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (shellView != IntPtr.Zero)
            {
                IntPtr lv = NativeMethods.FindWindowEx(shellView, IntPtr.Zero, "SysListView32", null);
                if (lv != IntPtr.Zero)
                {
                    Log.Info("Found ListView via Progman direct");
                    return lv;
                }
            }
        }

        if (progman != IntPtr.Zero)
        {
            NativeMethods.SendMessageTimeout(progman, 0x052C, IntPtr.Zero, IntPtr.Zero,
                NativeMethods.SMTO_NORMAL, 1000, out _);

            IntPtr found = IntPtr.Zero;
            NativeMethods.EnumWindows((hWnd, _) =>
            {
                IntPtr shell = NativeMethods.FindWindowEx(hWnd, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (shell != IntPtr.Zero)
                {
                    IntPtr lv = NativeMethods.FindWindowEx(shell, IntPtr.Zero, "SysListView32", null);
                    if (lv != IntPtr.Zero)
                    {
                        found = lv;
                        return false;
                    }
                }
                return true;
            }, IntPtr.Zero);

            if (found != IntPtr.Zero)
            {
                Log.Info("Found ListView via WorkerW enumeration");
                return found;
            }
        }

        Log.Error("Could not find desktop ListView");
        return IntPtr.Zero;
    }
}

public static class Log
{
    public static void Info(string msg)
    {
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] INFO  {msg}");
        Console.ResetColor();
    }

    public static void Warn(string msg)
    {
        Console.ForegroundColor = ConsoleColor.Yellow;
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] WARN  {msg}");
        Console.ResetColor();
    }

    public static void Error(string msg)
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] ERROR {msg}");
        Console.ResetColor();
    }
}

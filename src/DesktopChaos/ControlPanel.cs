namespace DesktopChaos;

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

/// <summary>
/// LightJockey control panel. All controls directly on form — no UserControl containers.
/// </summary>
public sealed class ControlPanel : Form
{
    private static readonly Color CBase     = Color.FromArgb(0x1e, 0x1e, 0x2e);
    private static readonly Color CSurface0 = Color.FromArgb(0x31, 0x32, 0x44);
    private static readonly Color CSurface1 = Color.FromArgb(0x45, 0x47, 0x5a);
    private static readonly Color COverlay  = Color.FromArgb(0x6c, 0x70, 0x86);
    private static readonly Color CText     = Color.FromArgb(0xcd, 0xd6, 0xf4);
    private static readonly Color CSubtext  = Color.FromArgb(0xa6, 0xad, 0xc8);
    private static readonly Color CBlue     = Color.FromArgb(0x89, 0xb4, 0xfa);
    private static readonly Color CRed      = Color.FromArgb(0xf3, 0x8b, 0xa8);
    private static readonly Color CGreen    = Color.FromArgb(0xa6, 0xe3, 0xa1);
    private static readonly Color CMauve    = Color.FromArgb(0xcb, 0xa6, 0xf7);
    private static readonly Color CPeach    = Color.FromArgb(0xfa, 0xb3, 0x87);
    private static readonly Color CYellow   = Color.FromArgb(0xf9, 0xe2, 0xaf);
    private static readonly Color CTeal     = Color.FromArgb(0x94, 0xe2, 0xd5);
    private static readonly Color CSky      = Color.FromArgb(0x74, 0xc7, 0xec);
    private static readonly Color CPink     = Color.FromArgb(0xf5, 0xc2, 0xe7);

    public event Action? StartRequested;
    public event Action? StopRequested;
    public event Action? PanicRequested;
    public event Action? RestoreRequested;
    public event Action<string, bool>? EffectToggled;
    public event Action<string, float>? EffectIntensityChanged;
    public event Action<float>? SpeedChanged;
    public event Action<float>? MasterIntensityChanged;
    public event Action<float>? SpringStiffnessChanged;
    public event Action<float>? SpringDampingChanged;
    public event Action<float>? PoolFractionChanged;
    public event Action? RecordCueRequested;
    public event Action? GoCueRequested;
    public event Action? StopCueRequested;
    public event Action? PrevCueRequested;
    public event Action? NextCueRequested;
    public event Action<int>? DeleteCueRequested;
    public event Action<int>? GoToCueRequested;
    public event Action<int>? MoveCueUpRequested;
    public event Action<int>? MoveCueDownRequested;
    public event Action<bool>? AutoAdvanceChanged;
    public event Action<int>? SequenceSelected;
    public event Action<string>? TextWordsChanged;
    public event Action<int>? PathTrajectorySelected;

    // Track effect controls by name
    private readonly Dictionary<string, (CheckBox cb, TrackBar slider, Label val)> _effects = [];
    private Label _statusLabel = null!;
    private ListBox _cueListBox = null!;
    private ComboBox _sequenceCombo = null!;
    private CheckBox _autoAdvanceCheck = null!;
    private NumericUpDown _holdTimeInput = null!;
    private NumericUpDown _fadeTimeInput = null!;
    private ProgressBar _fadeProgress = null!;
    private Label _cueStatusLabel = null!;
    private NotifyIcon? _trayIcon;
    private TextBox _textWordsInput = null!;
    private ComboBox _trajectoryCombo = null!;

    private const int FW = 780;

    public ControlPanel()
    {
        Text = "Desktop Chaos";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        var screen = Screen.PrimaryScreen!;
        Size = new Size(FW, 700);
        Location = new Point(screen.WorkingArea.Right - FW - 10, screen.WorkingArea.Top + 20);
        TopMost = true;
        ShowInTaskbar = false;
        BackColor = CBase;
        Opacity = 0.0;
        BuildUI();
        SetupTray();
    }

    protected override void OnShown(EventArgs e) { base.OnShown(e); FadeIn(); }

    private void BuildUI()
    {
        int y = 0;

        // ═══ TITLE BAR ═══
        var titleBar = new DraggablePanel(this)
        {
            Location = new Point(0, y), Size = new Size(FW, 28),
            BackColor = CSurface0,
        };
        titleBar.Controls.Add(new Label
        {
            Text = "DESKTOP CHAOS", ForeColor = CMauve,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold),
            AutoSize = true, Location = new Point(8, 4), BackColor = CSurface0,
        });
        _statusLabel = new Label
        {
            ForeColor = CTeal, Font = new Font("Consolas", 8.5f),
            AutoSize = true, Location = new Point(180, 5), BackColor = CSurface0,
        };
        titleBar.Controls.Add(_statusLabel);

        var btnHide = new Button { Text = "_", Size = new Size(24, 22), Location = new Point(FW - 54, 2),
            FlatStyle = FlatStyle.Flat, BackColor = COverlay, ForeColor = CText, Font = new Font("Segoe UI", 8f) };
        btnHide.FlatAppearance.BorderSize = 0;
        btnHide.Click += (_, _) => FadeOut();
        titleBar.Controls.Add(btnHide);

        var btnClose = new Button { Text = "X", Size = new Size(24, 22), Location = new Point(FW - 28, 2),
            FlatStyle = FlatStyle.Flat, BackColor = CRed, ForeColor = CBase, Font = new Font("Segoe UI", 8f, FontStyle.Bold) };
        btnClose.FlatAppearance.BorderSize = 0;
        btnClose.Click += (_, _) => FadeOut();
        titleBar.Controls.Add(btnClose);

        Controls.Add(titleBar);
        y += 28;
        AddSep(ref y);

        // ═══ EFFECTS ═══
        AddSectionLabel(ref y, "EFFECTS");

        var faderConfigs = new (string Name, string Label, Color Color)[]
        {
            ("spin",    "Spin",    CBlue),
            ("flee",    "Flee",    CRed),
            ("dance",   "Dance",   CMauve),
            ("jitter",  "Jitter",  CYellow),
            ("wave",    "Wave",    CTeal),
            ("gravity", "Gravity", CPeach),
            ("magnet", "Magnet",  CGreen),
            ("text",    "Text",    CSky),
            ("path",    "Path",    CPink),
        };

        foreach (var (name, label, color) in faderConfigs)
        {
            AddEffectRow(ref y, name, label, color);
        }

        AddSep(ref y);

        // ═══ TEXT WORDS INPUT ═══
        Controls.Add(Lbl("Text words (comma):", 6, y, CSky));
        y += 16;
        _textWordsInput = new TextBox
        {
            Location = new Point(6, y), Size = new Size(400, 24),
            Text = "HELLO, CHAOS, DESKTOP",
            BackColor = CSurface0, ForeColor = CText,
            Font = new Font("Consolas", 9f), TabStop = true,
            BorderStyle = BorderStyle.FixedSingle,
        };
        _textWordsInput.TextChanged += (_, _) => TextWordsChanged?.Invoke(_textWordsInput.Text);
        Controls.Add(_textWordsInput);

        // ═══ TRAJECTORY SELECTOR ═══
        Controls.Add(Lbl("Path:", 420, y, CPink));
        _trajectoryCombo = new ComboBox
        {
            Location = new Point(460, y - 2), Size = new Size(140, 22),
            BackColor = CSurface0, ForeColor = CText,
            Font = new Font("Segoe UI", 8.5f),
            DropDownStyle = ComboBoxStyle.DropDownList, TabStop = true,
        };
        _trajectoryCombo.Items.AddRange(new object[] { "Circle", "Spiral", "Figure8", "Zigzag", "Sine", "Star", "Helix", "Heart" });
        _trajectoryCombo.SelectedIndex = 0;
        _trajectoryCombo.SelectedIndexChanged += (_, _) => PathTrajectorySelected?.Invoke(_trajectoryCombo.SelectedIndex);
        Controls.Add(_trajectoryCombo);
        y += 28;

        AddSep(ref y);

        // ═══ MASTER ═══
        AddSectionLabel(ref y, "MASTER");

        AddMasterRow(ref y, "Speed",  10, 300, 100, "1.0x",  CBlue,   v => { SpeedChanged?.Invoke(v); return $"{v:F1}x"; });
        AddMasterRow(ref y, "Chaos",  0,  100, 70,  "70%",   CMauve,  v => { MasterIntensityChanged?.Invoke(v); return $"{(int)(v*100)}%"; });
        AddMasterRow(ref y, "Spring", 1,  50,  25,  "0.25",  CGreen,  v => { SpringStiffnessChanged?.Invoke(v); return $"{v:F2}"; });
        AddMasterRow(ref y, "Bounce", 50, 99,  75,  "0.75",  CYellow, v => { SpringDampingChanged?.Invoke(v); return $"{v:F2}"; });
        AddMasterRow(ref y, "Pool%",  5,  100, 15,  "15%",   CTeal,   v => { PoolFractionChanged?.Invoke(v); return $"{(int)(v*100)}%"; });

        AddSep(ref y);

        // ═══ CUE LIST ═══
        AddSectionLabel(ref y, "CUE LIST");

        _cueListBox = new ListBox
        {
            Location = new Point(6, y), Size = new Size(540, 68),
            BackColor = CSurface0, ForeColor = CText,
            Font = new Font("Consolas", 9f),
            BorderStyle = BorderStyle.None,
            SelectionMode = SelectionMode.One, TabStop = true,
        };
        _cueListBox.DoubleClick += (_, _) =>
        { if (_cueListBox.SelectedIndex >= 0) GoToCueRequested?.Invoke(_cueListBox.SelectedIndex); };
        Controls.Add(_cueListBox);
        y += 72;

        // Cue buttons
        var btnRec = MakeSmallBtn("REC", CRed, CBase);
        btnRec.Location = new Point(6, y);
        btnRec.Click += (_, _) => RecordCueRequested?.Invoke();
        Controls.Add(btnRec);

        var btnDel = MakeSmallBtn("DEL", CSurface1, CText);
        btnDel.Location = new Point(58, y);
        btnDel.Click += (_, _) => { if (_cueListBox.SelectedIndex >= 0) DeleteCueRequested?.Invoke(_cueListBox.SelectedIndex); };
        Controls.Add(btnDel);

        var btnUp = MakeSmallBtn("\u25B2", CSurface1, CText);
        btnUp.Location = new Point(110, y); btnUp.Size = new Size(24, 22);
        btnUp.Click += (_, _) => { if (_cueListBox.SelectedIndex >= 0) MoveCueUpRequested?.Invoke(_cueListBox.SelectedIndex); };
        Controls.Add(btnUp);

        var btnDown = MakeSmallBtn("\u25BC", CSurface1, CText);
        btnDown.Location = new Point(138, y); btnDown.Size = new Size(24, 22);
        btnDown.Click += (_, _) => { if (_cueListBox.SelectedIndex >= 0) MoveCueDownRequested?.Invoke(_cueListBox.SelectedIndex); };
        Controls.Add(btnDown);

        _cueStatusLabel = new Label
        {
            ForeColor = CMauve, Font = new Font("Consolas", 9f),
            Location = new Point(172, y + 2), AutoSize = true, Text = "Stopped",
        };
        Controls.Add(_cueStatusLabel);

        _fadeProgress = new ProgressBar
        {
            Location = new Point(280, y + 2), Size = new Size(260, 16),
            Minimum = 0, Maximum = 100, Value = 0,
            Style = ProgressBarStyle.Continuous,
        };
        Controls.Add(_fadeProgress);
        y += 24;

        AddSep(ref y);

        // ═══ TRANSPORT ═══
        AddSectionLabel(ref y, "TRANSPORT");

        int tx = 6;

        var btnGo = new Button
        {
            Text = "\u25B6 GO", Size = new Size(80, 30), Location = new Point(tx, y),
            FlatStyle = FlatStyle.Flat, BackColor = CGreen, ForeColor = CBase,
            Font = new Font("Segoe UI", 11f, FontStyle.Bold), TabStop = true,
        };
        btnGo.FlatAppearance.BorderSize = 0;
        btnGo.Click += (_, _) => GoCueRequested?.Invoke();
        Controls.Add(btnGo);

        var btnStopCue = new Button
        {
            Text = "\u25A0", Size = new Size(30, 30), Location = new Point(tx + 86, y),
            FlatStyle = FlatStyle.Flat, BackColor = CRed, ForeColor = CBase,
            Font = new Font("Segoe UI", 12f, FontStyle.Bold), TabStop = true,
        };
        btnStopCue.FlatAppearance.BorderSize = 0;
        btnStopCue.Click += (_, _) => StopCueRequested?.Invoke();
        Controls.Add(btnStopCue);

        var btnPrev = MakeSmallBtn("\u25C0\u25C0", CSurface1, CText);
        btnPrev.Location = new Point(tx + 122, y); btnPrev.Size = new Size(28, 14);
        btnPrev.Click += (_, _) => PrevCueRequested?.Invoke();
        Controls.Add(btnPrev);

        var btnNext = MakeSmallBtn("\u25B6\u25B6", CSurface1, CText);
        btnNext.Location = new Point(tx + 122, y + 16); btnNext.Size = new Size(28, 14);
        btnNext.Click += (_, _) => NextCueRequested?.Invoke();
        Controls.Add(btnNext);

        Controls.Add(Lbl("Seq:", tx + 160, y + 6, CSubtext));
        _sequenceCombo = new ComboBox
        {
            Location = new Point(tx + 190, y + 4), Size = new Size(140, 22),
            BackColor = CSurface0, ForeColor = CText,
            Font = new Font("Segoe UI", 8.5f),
            DropDownStyle = ComboBoxStyle.DropDownList, TabStop = true,
        };
        _sequenceCombo.SelectedIndexChanged += (_, _) =>
        { if (_sequenceCombo.SelectedIndex >= 0) SequenceSelected?.Invoke(_sequenceCombo.SelectedIndex); };
        Controls.Add(_sequenceCombo);

        _autoAdvanceCheck = new CheckBox
        {
            Text = "Auto-adv", ForeColor = CText, Font = new Font("Segoe UI", 8f),
            Location = new Point(tx + 340, y + 6), Checked = true, TabStop = true,
            AutoSize = true,
        };
        _autoAdvanceCheck.CheckedChanged += (_, _) => AutoAdvanceChanged?.Invoke(_autoAdvanceCheck.Checked);
        Controls.Add(_autoAdvanceCheck);

        Controls.Add(Lbl("H:", tx + 430, y + 6, CSubtext));
        _holdTimeInput = new NumericUpDown
        {
            Location = new Point(tx + 450, y + 4), Size = new Size(40, 22),
            Minimum = 1, Maximum = 60, Value = 5,
            BackColor = CSurface0, ForeColor = CText, Font = new Font("Consolas", 9f), TabStop = true,
        };
        Controls.Add(_holdTimeInput);

        Controls.Add(Lbl("F:", tx + 500, y + 6, CSubtext));
        _fadeTimeInput = new NumericUpDown
        {
            Location = new Point(tx + 520, y + 4), Size = new Size(40, 22),
            Minimum = 0, Maximum = 30, Value = 2, DecimalPlaces = 1,
            BackColor = CSurface0, ForeColor = CText, Font = new Font("Consolas", 9f), TabStop = true,
        };
        Controls.Add(_fadeTimeInput);

        var btnCreateSeq = MakeSmallBtn("Save Seq", CMauve, CBase);
        btnCreateSeq.Location = new Point(tx + 570, y + 4); btnCreateSeq.Size = new Size(72, 22);
        Controls.Add(btnCreateSeq);

        y += 36;
        AddSep(ref y);

        // ═══ ACTION BUTTONS ═══
        int bx = 6;
        var btnStart = MakeActionBtn("\u25B6 START", CGreen, CBase);
        btnStart.Location = new Point(bx, y);
        btnStart.Click += (_, _) => StartRequested?.Invoke();
        Controls.Add(btnStart); bx += 120;

        var btnStop = MakeActionBtn("\u25A0 STOP", CPeach, CBase);
        btnStop.Location = new Point(bx, y);
        btnStop.Click += (_, _) => StopRequested?.Invoke();
        Controls.Add(btnStop); bx += 120;

        var btnPanic = MakeActionBtn("\u26A0 PANIC!", CRed, CBase);
        btnPanic.Location = new Point(bx, y);
        btnPanic.Click += (_, _) => PanicRequested?.Invoke();
        Controls.Add(btnPanic); bx += 130;

        var btnRestore = MakeActionBtn("\u21A9 Restore", CSurface1, CText);
        btnRestore.Location = new Point(bx, y);
        btnRestore.Click += (_, _) => RestoreRequested?.Invoke();
        Controls.Add(btnRestore);
        y += 34;

        // ═══ HINTS ═══
        Controls.Add(new Label
        {
            Location = new Point(6, y), Size = new Size(FW - 12, 14),
            Text = "Ctrl+Shift+H: Panel  |  P: Panic  |  Q: Quit  |  C: Console  |  Drag title bar to move",
            ForeColor = COverlay, Font = new Font("Segoe UI", 7f),
        });

        // Auto-resize if needed
        var neededHeight = y + 18;
        if (neededHeight > Size.Height) Size = new Size(FW, neededHeight);
    }

    // ═══════════════════════════════════════════════════════════════════════
    //  ROW BUILDERS — add controls DIRECTLY to form, no UserControl
    // ═══════════════════════════════════════════════════════════════════════

    private void AddEffectRow(ref int y, string name, string label, Color accent)
    {
        // Checkbox WITH label text — can't be hidden by TrackBar
        var cb = new CheckBox
        {
            Text = label, ForeColor = accent,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(6, y + 10),
            TabStop = true,
        };
        cb.CheckedChanged += (_, _) => EffectToggled?.Invoke(name, cb.Checked);
        Controls.Add(cb);

        // TrackBar — 42px min height for visible thumb
        var slider = new TrackBar
        {
            Location = new Point(120, y), Size = new Size(530, 42),
            Minimum = 0, Maximum = 100, Value = 50,
            TickStyle = TickStyle.None, BackColor = CBase, TabStop = true,
        };

        // Value label
        var valLbl = new Label
        {
            Text = "50%", ForeColor = CSubtext,
            Font = new Font("Consolas", 10f),
            AutoSize = true, Location = new Point(660, y + 10),
        };

        slider.ValueChanged += (_, _) =>
        {
            valLbl.Text = $"{slider.Value}%";
            EffectIntensityChanged?.Invoke(name, slider.Value / 100f);
        };

        Controls.Add(slider);
        Controls.Add(valLbl);

        _effects[name] = (cb, slider, valLbl);
        y += 38;
    }

    private void AddMasterRow(ref int y, string label, int min, int max, int val, string valText, Color accent, Func<float, string> onChange)
    {
        Controls.Add(new Label
        {
            Text = label, ForeColor = accent,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            AutoSize = true, Location = new Point(6, y + 10),
        });

        var slider = new TrackBar
        {
            Location = new Point(80, y), Size = new Size(570, 42),
            Minimum = min, Maximum = max, Value = val,
            TickStyle = TickStyle.None, BackColor = CBase, TabStop = true,
        };

        var valLbl = new Label
        {
            Text = valText, ForeColor = accent,
            Font = new Font("Consolas", 10f, FontStyle.Bold),
            AutoSize = true, Location = new Point(660, y + 10),
        };

        slider.ValueChanged += (_, _) =>
        {
            float v = slider.Value / 100f;
            valLbl.Text = onChange(v);
        };

        Controls.Add(slider);
        Controls.Add(valLbl);
        y += 38;
    }

    // ═══════════════════════════════════════════════════════════════════════
    //  LAYOUT HELPERS
    // ═══════════════════════════════════════════════════════════════════════

    private void AddSep(ref int y)
    {
        Controls.Add(new Panel { Location = new Point(6, y), Size = new Size(FW - 12, 1), BackColor = CSurface1 });
        y += 3;
    }

    private void AddSectionLabel(ref int y, string text)
    {
        Controls.Add(new Label
        {
            Text = text, ForeColor = CSubtext,
            Font = new Font("Segoe UI", 7.5f, FontStyle.Bold),
            Location = new Point(6, y), AutoSize = true,
        });
        y += 16;
    }

    // ═══════════════════════════════════════════════════════════════════════
    //  DRAGGABLE PANEL
    // ═══════════════════════════════════════════════════════════════════════

    private sealed class DraggablePanel : Panel
    {
        private readonly Form _owner;
        private bool _dragging;
        private int _startX, _startY;

        public DraggablePanel(Form owner) { _owner = owner; }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { _dragging = true; _startX = e.X; _startY = e.Y; Cursor = Cursors.SizeAll; }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_dragging) _owner.Location = new Point(_owner.Location.X + e.X - _startX, _owner.Location.Y + e.Y - _startY);
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        { _dragging = false; Cursor = Cursors.Default; base.OnMouseUp(e); }

        protected override void OnMouseLeave(EventArgs e)
        { if (_dragging) { _dragging = false; Cursor = Cursors.Default; } base.OnMouseLeave(e); }
    }

    // ═══════════════════════════════════════════════════════════════════════
    //  PUBLIC API
    // ═══════════════════════════════════════════════════════════════════════

    public void UpdateStatus(string text) => _statusLabel.Text = text;

    public void UpdateCueList(List<Cue> cues)
    {
        int sel = _cueListBox.SelectedIndex;
        _cueListBox.Items.Clear();
        foreach (var cue in cues)
        {
            var enabled = new List<string>();
            foreach (var e in cue.Effects)
                if (e.Enabled) enabled.Add($"{e.Name[..1].ToUpper()}{e.Intensity * 100:F0}%");
            _cueListBox.Items.Add($"{cue.Name}  {string.Join(" ", enabled)}");
        }
        if (sel >= 0 && sel < _cueListBox.Items.Count) _cueListBox.SelectedIndex = sel;
    }

    public void UpdateSequencerState(SequencerEngine seq)
    {
        _cueStatusLabel.Text = seq.State switch
        {
            SequencerEngine.PlayState.Stopped => "Stopped",
            SequencerEngine.PlayState.Holding => $"Hold Cue {seq.CurrentStepIndex + 1}",
            SequencerEngine.PlayState.Fading => $"Fade {seq.FadeProgress * 100:F0}%",
            _ => ""
        };
        _fadeProgress.Value = (int)(seq.FadeProgress * 100);
        if (seq.CurrentStepIndex >= 0 && seq.CurrentStepIndex < _cueListBox.Items.Count)
            _cueListBox.SelectedIndex = seq.CurrentStepIndex;
    }

    public void UpdateSequenceList(List<Sequence> sequences)
    {
        _sequenceCombo.Items.Clear();
        foreach (var seq in sequences) _sequenceCombo.Items.Add(seq.Name);
        if (_sequenceCombo.Items.Count > 0) _sequenceCombo.SelectedIndex = 0;
    }

    public void UpdateFaderFromCue(Cue cue)
    {
        foreach (var cueEffect in cue.Effects)
            if (_effects.TryGetValue(cueEffect.Name, out var ctrl))
            {
                ctrl.cb.Checked = cueEffect.Enabled;
                ctrl.slider.Value = (int)(cueEffect.Intensity * 100);
            }
    }

    public (float holdTime, float fadeTime) GetCueTiming() => ((float)_holdTimeInput.Value, (float)_fadeTimeInput.Value);

    public void ToggleVisibility() { if (Visible) FadeOut(); else FadeIn(); }

    public void FadeIn()
    {
        Show();
        var t = new Timer { Interval = 16 };
        t.Tick += (_, _) => { Opacity += 0.08; if (Opacity >= 0.95) { Opacity = 0.95; t.Stop(); t.Dispose(); } };
        t.Start();
    }

    public void FadeOut()
    {
        var t = new Timer { Interval = 16 };
        t.Tick += (_, _) => { Opacity -= 0.1; if (Opacity <= 0) { Opacity = 0; Hide(); t.Stop(); t.Dispose(); } };
        t.Start();
    }

    // ═══════════════════════════════════════════════════════════════════════
    //  TRAY
    // ═══════════════════════════════════════════════════════════════════════

    private void SetupTray()
    {
        var bmp = new Bitmap(64, 64);
        using (var g = Graphics.FromImage(bmp))
        { g.SmoothingMode = SmoothingMode.AntiAlias; g.FillEllipse(new SolidBrush(CMauve), 4, 4, 56, 56); }
        _trayIcon = new NotifyIcon { Icon = Icon.FromHandle(bmp.GetHicon()), Text = "Desktop Chaos", Visible = true };
        var menu = new ContextMenuStrip { BackColor = CBase, ForeColor = CText, Renderer = new DarkToolStripRenderer() };
        menu.Items.Add("Toggle Panel", null, (_, _) => ToggleVisibility());
        menu.Items.Add("-");
        menu.Items.Add("Start", null, (_, _) => StartRequested?.Invoke());
        menu.Items.Add("Stop", null, (_, _) => StopRequested?.Invoke());
        menu.Items.Add("-");
        menu.Items.Add("PANIC!", null, (_, _) => PanicRequested?.Invoke());
        menu.Items.Add("Restore", null, (_, _) => RestoreRequested?.Invoke());
        menu.Items.Add("-");
        menu.Items.Add("Quit", null, (_, _) => Application.Exit());
        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.DoubleClick += (_, _) => ToggleVisibility();
    }

    protected override void Dispose(bool disposing) { if (disposing) _trayIcon?.Dispose(); base.Dispose(disposing); }

    // ═══════════════════════════════════════════════════════════════════════
    //  HELPERS
    // ═══════════════════════════════════════════════════════════════════════

    private static Label Lbl(string text, int x, int y, Color c) => new()
    { Text = text, ForeColor = c, Font = new Font("Segoe UI", 8.5f), AutoSize = true, Location = new Point(x, y) };

    private static Button MakeActionBtn(string text, Color bg, Color fg) => new()
    { Text = text, Size = new Size(114, 28), FlatStyle = FlatStyle.Flat, BackColor = bg, ForeColor = fg,
      Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), TabStop = true };

    private static Button MakeSmallBtn(string text, Color bg, Color fg) => new()
    { Text = text, Size = new Size(50, 22), FlatStyle = FlatStyle.Flat, BackColor = bg, ForeColor = fg,
      Font = new Font("Segoe UI", 8f, FontStyle.Bold), TabStop = true };
}

// ═══════════════════════════════════════════════════════════════════════════
//  DARK THEME
// ═══════════════════════════════════════════════════════════════════════════

file sealed class DarkToolStripRenderer : ToolStripProfessionalRenderer
{
    private static readonly Color CText = Color.FromArgb(0xcd, 0xd6, 0xf4);
    public DarkToolStripRenderer() : base(new DarkColorTable()) { }
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    { e.TextColor = CText; base.OnRenderItemText(e); }
}

file sealed class DarkColorTable : ProfessionalColorTable
{
    private static readonly Color CBase = Color.FromArgb(0x1e, 0x1e, 0x2e);
    private static readonly Color CSurface0 = Color.FromArgb(0x31, 0x32, 0x44);
    private static readonly Color CSurface1 = Color.FromArgb(0x45, 0x47, 0x5a);
    public override Color MenuStripGradientBegin => CBase;
    public override Color MenuStripGradientEnd => CBase;
    public override Color ToolStripDropDownBackground => CSurface0;
    public override Color MenuItemSelected => CSurface1;
    public override Color MenuItemBorder => CSurface1;
    public override Color MenuBorder => CSurface1;
    public override Color ImageMarginGradientBegin => CSurface0;
    public override Color ImageMarginGradientMiddle => CSurface0;
    public override Color ImageMarginGradientEnd => CSurface0;
    public override Color SeparatorDark => CSurface1;
    public override Color SeparatorLight => CSurface1;
}

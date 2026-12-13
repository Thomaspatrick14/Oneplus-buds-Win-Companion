using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Button = System.Windows.Controls.Button;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;
using Point = System.Windows.Point;
using TextBox = System.Windows.Controls.TextBox;

namespace OnePlusBuds4;

internal static class DialogUi
{
    public static readonly Brush Bg       = new SolidColorBrush(Color.FromRgb(0x15, 0x17, 0x1C));
    public static readonly Brush CardBg   = new SolidColorBrush(Color.FromRgb(0x1E, 0x21, 0x28));
    public static readonly Brush SubtleBg = new SolidColorBrush(Color.FromRgb(0x2A, 0x2E, 0x38));
    public static readonly Brush Accent   = new SolidColorBrush(Color.FromRgb(0x4C, 0x77, 0xF0));
    public static readonly Brush TextHi   = new SolidColorBrush(Color.FromRgb(0xE6, 0xE8, 0xEE));
    public static readonly Brush TextLo   = new SolidColorBrush(Color.FromRgb(0x9A, 0xA0, 0xB0));
    public static readonly Brush Green    = new SolidColorBrush(Color.FromRgb(0x4C, 0xC9, 0x5A));
    public static readonly Brush Amber    = new SolidColorBrush(Color.FromRgb(0xF0, 0xA9, 0x4C));
    public static readonly Brush Red      = new SolidColorBrush(Color.FromRgb(0xEB, 0x57, 0x57));
    public static readonly Brush Cyan     = new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8));

    public static Button MakeBtn(string text, bool primary = false, double width = 120)
    {
        return new Button
        {
            Content = text,
            Foreground = TextHi,
            Background = primary ? Accent : SubtleBg,
            BorderThickness = new Thickness(0),
            Height = 32,
            MinWidth = width,
            Padding = new Thickness(12, 0, 12, 0),
            Margin = new Thickness(0, 0, 8, 0),
            FontSize = 12,
            Cursor = System.Windows.Input.Cursors.Hand
        };
    }

    public static void InitWindow(Window w, string titleKey, double width, double height)
    {
        w.Title = Loc.T(titleKey);
        w.Width = width;
        w.Height = height;
        w.ResizeMode = ResizeMode.NoResize;
        w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        w.Background = Bg;
        w.FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
        w.SourceInitialized += (_, _) => MainWindow.EnableDarkMode(w);
    }
}

/// <summary>Interactive Earbud Fit Test dialog (0x0405 + push 0x04).</summary>
public sealed class FitTestDialog : Window
{
    private readonly Action _onStart;
    private readonly Action _onStop;
    private readonly TextBlock _leftStatus;
    private readonly TextBlock _rightStatus;
    private readonly Border _leftBorder;
    private readonly Border _rightBorder;
    private readonly TextBlock _infoText;
    private readonly Button _actionBtn;
    private bool _running;

    public FitTestDialog(Action onStart, Action onStop)
    {
        _onStart = onStart;
        _onStop = onStop;
        DialogUi.InitWindow(this, "Earbud fit test", 430, 310);

        var root = new StackPanel { Margin = new Thickness(18) };
        root.Children.Add(new TextBlock
        {
            Text = Loc.T("Plays a brief test sound to check the acoustic seal of both ear tips. Wear both earbuds before starting."),
            Foreground = DialogUi.TextLo,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 14)
        });

        var grid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());

        (_leftBorder, _leftStatus) = MakeEarCard(Loc.T("Left"));
        (_rightBorder, _rightStatus) = MakeEarCard(Loc.T("Right"));
        Grid.SetColumn(_leftBorder, 0);
        Grid.SetColumn(_rightBorder, 2);
        grid.Children.Add(_leftBorder);
        grid.Children.Add(_rightBorder);
        root.Children.Add(grid);

        _infoText = new TextBlock
        {
            Text = "",
            Foreground = DialogUi.Amber,
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 20,
            Margin = new Thickness(0, 0, 0, 10)
        };
        root.Children.Add(_infoText);

        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        _actionBtn = DialogUi.MakeBtn(Loc.T("Start fit test"), primary: true, width: 130);
        _actionBtn.Click += (_, _) =>
        {
            if (_running) { _onStop(); SetRunning(false); }
            else { SetRunning(true); _onStart(); }
        };
        var closeBtn = DialogUi.MakeBtn(Loc.T("Close"), primary: false, width: 88);
        closeBtn.Margin = new Thickness(0);
        closeBtn.Click += (_, _) => Close();
        btnRow.Children.Add(_actionBtn);
        btnRow.Children.Add(closeBtn);
        root.Children.Add(btnRow);

        Content = root;
        Closed += (_, _) => { if (_running) _onStop(); };
    }

    private static (Border, TextBlock) MakeEarCard(string side)
    {
        var st = new TextBlock
        {
            Text = Loc.T("Not tested"),
            Foreground = DialogUi.TextLo,
            FontSize = 12,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0)
        };
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        sp.Children.Add(new TextBlock
        {
            Text = side,
            Foreground = DialogUi.TextHi,
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center
        });
        sp.Children.Add(st);
        var b = new Border
        {
            Background = DialogUi.CardBg,
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            BorderBrush = DialogUi.SubtleBg,
            Padding = new Thickness(12, 16, 12, 16),
            Child = sp
        };
        return (b, st);
    }

    public void SetRunning(bool running)
    {
        _running = running;
        _actionBtn.Content = Loc.T(running ? "Stop" : "Start fit test");
        if (running)
        {
            _leftStatus.Text = Loc.T("Measuring…");
            _leftStatus.Foreground = DialogUi.Accent;
            _rightStatus.Text = Loc.T("Measuring…");
            _rightStatus.Foreground = DialogUi.Accent;
            _infoText.Text = Loc.T("Testing ear tip seal… keep still (~8s)");
            _infoText.Foreground = DialogUi.Accent;
        }
    }

    public void UpdateResult(BudsConnection.FitTestResult res)
    {
        SetRunning(false);
        ApplyRating(_leftBorder, _leftStatus, res.Left);
        ApplyRating(_rightBorder, _rightStatus, res.Right);
        _infoText.Text = Loc.T("Fit test complete");
        _infoText.Foreground = DialogUi.Green;
    }

    public void SetError(string msg)
    {
        SetRunning(false);
        _infoText.Text = msg;
        _infoText.Foreground = DialogUi.Amber;
    }

    private static void ApplyRating(Border border, TextBlock tb, BudsConnection.FitRating? rating)
    {
        var (label, brush) = rating switch
        {
            BudsConnection.FitRating.Good    => (Loc.T("Good fit"), DialogUi.Green),
            BudsConnection.FitRating.Average => (Loc.T("Adjust earbud"), DialogUi.Amber),
            BudsConnection.FitRating.Poor    => (Loc.T("Poor fit — try another ear tip"), DialogUi.Red),
            _                                => (Loc.T("Test inconclusive"), DialogUi.TextLo)
        };
        tb.Text = label;
        tb.Foreground = brush;
        border.BorderBrush = brush;
    }
}

/// <summary>Interactive Golden Sound calibration + 6-axis biquad Hearing Radar dialog.</summary>
public sealed class GoldenSoundDialog : Window
{
    private readonly Action<string> _onStart;
    private readonly Action<int> _onSlider;
    private readonly Action _onNext;
    private readonly Action _onAbort;
    private readonly Action<BudsConnection.GoldenRecord> _onApply;
    private readonly Action<BudsConnection.GoldenRecord> _onDelete;

    private readonly Canvas _radarCanvas;
    private readonly TextBlock _radarNote;
    private readonly StackPanel _idlePanel;
    private readonly TextBox _nameBox;
    private readonly StackPanel _scanPanel;
    private readonly StackPanel _testPanel;
    private readonly TextBlock _stepHeader;
    private readonly TextBlock _dbText;
    private readonly Slider _toneSlider;
    private readonly TextBlock _loudWarn;
    private readonly Button _nextBtn;
    private readonly TextBlock _statusText;
    private readonly StackPanel _recordsPanel;
    private bool _suppressSlider;

    private static readonly string[] StepFreqs = { "250 Hz", "500 Hz", "1 kHz", "2 kHz", "4 kHz", "8 kHz" };
    private static readonly string[] RadarLabels = { "80 Hz", "10 kHz", "4.8 kHz", "2.4 kHz", "1.2 kHz", "250 Hz" };

    public GoldenSoundDialog(
        Action<string> onStart,
        Action<int> onSlider,
        Action onNext,
        Action onAbort,
        Action<BudsConnection.GoldenRecord> onApply,
        Action<BudsConnection.GoldenRecord> onDelete)
    {
        _onStart = onStart;
        _onSlider = onSlider;
        _onNext = onNext;
        _onAbort = onAbort;
        _onApply = onApply;
        _onDelete = onDelete;
        DialogUi.InitWindow(this, "Golden Sound calibration", 500, 620);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var root = new StackPanel { Margin = new Thickness(18) };
        scroll.Content = root;

        // Radar card
        var radarCard = new Border
        {
            Background = DialogUi.CardBg,
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12),
            Margin = new Thickness(0, 0, 0, 12)
        };
        var radarStack = new StackPanel();
        _radarCanvas = new Canvas { Width = 420, Height = 175, HorizontalAlignment = HorizontalAlignment.Center };
        radarStack.Children.Add(_radarCanvas);

        var legendRow = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        var dots = new StackPanel { Orientation = Orientation.Horizontal };
        dots.Children.Add(MakeLegend(DialogUi.Cyan, Loc.T("Left")));
        dots.Children.Add(MakeLegend(DialogUi.Green, Loc.T("Right")));
        _radarNote = new TextBlock
        {
            Text = "",
            Foreground = DialogUi.TextLo,
            FontSize = 10.5,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        legendRow.Children.Add(dots);
        legendRow.Children.Add(_radarNote);
        radarStack.Children.Add(legendRow);
        radarCard.Child = radarStack;
        root.Children.Add(radarCard);

        // Calibration area
        var stageCard = new Border
        {
            Background = DialogUi.CardBg,
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12),
            Margin = new Thickness(0, 0, 0, 12)
        };
        var stageStack = new StackPanel();

        _statusText = new TextBlock
        {
            Text = "",
            Foreground = DialogUi.Green,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6),
            Visibility = Visibility.Collapsed
        };
        stageStack.Children.Add(_statusText);

        // Idle
        _idlePanel = new StackPanel();
        _idlePanel.Children.Add(new TextBlock
        {
            Text = Loc.T("Wear both earbuds in a quiet room. You will adjust 6 test tones per ear until each tone is barely audible."),
            Foreground = DialogUi.TextLo,
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        });
        var startRow = new Grid();
        startRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        startRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _nameBox = new TextBox
        {
            Text = "",
            Height = 32,
            Foreground = DialogUi.TextHi,
            Background = DialogUi.SubtleBg,
            BorderThickness = new Thickness(0),
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(8, 0, 8, 0),
            Margin = new Thickness(0, 0, 8, 0)
        };
        var startBtn = DialogUi.MakeBtn(Loc.T("Start calibration"), primary: true, width: 145);
        startBtn.Margin = new Thickness(0);
        startBtn.Click += (_, _) => _onStart(_nameBox.Text);
        Grid.SetColumn(_nameBox, 0);
        Grid.SetColumn(startBtn, 1);
        startRow.Children.Add(_nameBox);
        startRow.Children.Add(startBtn);
        _idlePanel.Children.Add(startRow);
        stageStack.Children.Add(_idlePanel);

        // Scanning
        _scanPanel = new StackPanel { Visibility = Visibility.Collapsed };
        _scanPanel.Children.Add(new TextBlock
        {
            Text = Loc.T("Step 1: Ear canal acoustic scan (~8s)…"),
            Foreground = DialogUi.Accent,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 4)
        });
        _scanPanel.Children.Add(new TextBlock
        {
            Text = Loc.T("Stay still and keep both earbuds seated in your ears."),
            Foreground = DialogUi.TextLo,
            FontSize = 11.5,
            Margin = new Thickness(0, 0, 0, 8)
        });
        var cancelScan = DialogUi.MakeBtn(Loc.T("Cancel"), width: 96);
        cancelScan.HorizontalAlignment = HorizontalAlignment.Left;
        cancelScan.Click += (_, _) => _onAbort();
        _scanPanel.Children.Add(cancelScan);
        stageStack.Children.Add(_scanPanel);

        // Testing (12 steps)
        _testPanel = new StackPanel { Visibility = Visibility.Collapsed };
        var headerRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        _stepHeader = new TextBlock { Foreground = DialogUi.TextHi, FontSize = 12.5, FontWeight = FontWeights.SemiBold };
        _dbText = new TextBlock { Foreground = DialogUi.Accent, FontSize = 12.5, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Right };
        headerRow.Children.Add(_stepHeader);
        headerRow.Children.Add(_dbText);
        _testPanel.Children.Add(headerRow);

        _testPanel.Children.Add(new TextBlock
        {
            Text = Loc.T("Drag the slider until you can just barely hear the pulsing tone in this ear:"),
            Foreground = DialogUi.TextLo,
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6)
        });

        _toneSlider = new Slider
        {
            Minimum = 0,
            Maximum = BudsConnection.GoldenSliderStops.Length - 1,
            Value = BudsConnection.GoldenStartIndex,
            IsSnapToTickEnabled = true,
            TickFrequency = 1,
            Margin = new Thickness(0, 4, 0, 6)
        };
        _toneSlider.ValueChanged += (_, ev) =>
        {
            if (_suppressSlider) return;
            int idx = Math.Clamp((int)Math.Round(ev.NewValue), 0, BudsConnection.GoldenSliderStops.Length - 1);
            UpdateDbReadout(idx);
            _onSlider(idx);
        };
        _testPanel.Children.Add(_toneSlider);

        _loudWarn = new TextBlock
        {
            Text = "⚠ " + Loc.T("High test volume — lower the slider if uncomfortable"),
            Foreground = DialogUi.Amber,
            FontSize = 11,
            Margin = new Thickness(0, 0, 0, 8),
            Visibility = Visibility.Collapsed
        };
        _testPanel.Children.Add(_loudWarn);

        var testBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancelTest = DialogUi.MakeBtn(Loc.T("Cancel"), width: 90);
        cancelTest.Click += (_, _) => _onAbort();
        _nextBtn = DialogUi.MakeBtn(Loc.T("I can barely hear it →"), primary: true, width: 170);
        _nextBtn.Margin = new Thickness(0);
        _nextBtn.Click += (_, _) => _onNext();
        testBtns.Children.Add(cancelTest);
        testBtns.Children.Add(_nextBtn);
        _testPanel.Children.Add(testBtns);
        stageStack.Children.Add(_testPanel);

        stageCard.Child = stageStack;
        root.Children.Add(stageCard);

        // Saved profiles
        root.Children.Add(new TextBlock
        {
            Text = Loc.T("Saved hearing profiles"),
            Foreground = DialogUi.TextLo,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(2, 0, 0, 6)
        });
        _recordsPanel = new StackPanel();
        root.Children.Add(_recordsPanel);

        var closeRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var closeBtn = DialogUi.MakeBtn(Loc.T("Close"), width: 90);
        closeBtn.Margin = new Thickness(0);
        closeBtn.Click += (_, _) => Close();
        closeRow.Children.Add(closeBtn);
        root.Children.Add(closeRow);

        Content = scroll;
        Closed += (_, _) => _onAbort();
    }

    private static StackPanel MakeLegend(Brush color, string text)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 0) };
        sp.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = color, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) });
        sp.Children.Add(new TextBlock { Text = text, Foreground = DialogUi.TextHi, FontSize = 11 });
        return sp;
    }

    private void UpdateDbReadout(int idx)
    {
        sbyte db = BudsConnection.GoldenSliderStops[Math.Clamp(idx, 0, BudsConnection.GoldenSliderStops.Length - 1)];
        _dbText.Text = $"{(db > 0 ? "+" : "")}{db} dB";
        _dbText.Foreground = idx >= BudsConnection.GoldenLoudIndex ? DialogUi.Amber : DialogUi.Accent;
        if (idx >= BudsConnection.GoldenLoudIndex) _loudWarn.Visibility = Visibility.Visible;
    }

    public void SetStage(string stage, int step = 0, int sliderIdx = BudsConnection.GoldenStartIndex, string? message = null)
    {
        _idlePanel.Visibility = (stage is "idle" or "done" or "error") ? Visibility.Visible : Visibility.Collapsed;
        _scanPanel.Visibility = stage == "scanning" ? Visibility.Visible : Visibility.Collapsed;
        _testPanel.Visibility = stage == "testing" ? Visibility.Visible : Visibility.Collapsed;

        if (!string.IsNullOrEmpty(message))
        {
            _statusText.Text = message;
            _statusText.Foreground = stage == "error" ? DialogUi.Amber : DialogUi.Green;
            _statusText.Visibility = Visibility.Visible;
        }
        else
        {
            _statusText.Visibility = Visibility.Collapsed;
        }

        if (stage == "testing")
        {
            string side = step < 6 ? Loc.T("Left") : Loc.T("Right");
            _stepHeader.Text = $"{Loc.T("Step")} {step + 1} / 12 · {side} · {StepFreqs[step % 6]}";
            _suppressSlider = true;
            _toneSlider.Value = sliderIdx;
            _suppressSlider = false;
            _loudWarn.Visibility = sliderIdx >= BudsConnection.GoldenLoudIndex ? Visibility.Visible : Visibility.Collapsed;
            UpdateDbReadout(sliderIdx);
            _nextBtn.Content = Loc.T(step == 11 ? "Finish & apply" : "I can barely hear it →");
        }
    }

    public void UpdateRadar(double[]? left, double[]? right, bool exactBiquad)
    {
        _radarCanvas.Children.Clear();
        _radarNote.Text = left == null ? "" : Loc.T(exactBiquad ? "Exact DSP biquad curve" : "Estimated curve");
        double cx = _radarCanvas.Width / 2.0, cy = _radarCanvas.Height / 2.0;
        double maxR = Math.Min(cx, cy) * 0.72;

        Point Pt(int axis, double frac)
        {
            double a = -Math.PI / 2.0 + axis * (2.0 * Math.PI / 6.0);
            return new Point(cx + Math.Cos(a) * frac * maxR, cy + Math.Sin(a) * frac * maxR);
        }

        var gridBrush = new SolidColorBrush(Color.FromArgb(45, 255, 255, 255));
        foreach (double ring in new[] { 0.25, 0.5, 0.75, 1.0 })
        {
            var poly = new Polygon { Stroke = gridBrush, StrokeThickness = 1 };
            for (int i = 0; i < 6; i++) poly.Points.Add(Pt(i, ring));
            _radarCanvas.Children.Add(poly);
        }

        for (int i = 0; i < 6; i++)
        {
            var p = Pt(i, 1.0);
            _radarCanvas.Children.Add(new Line { X1 = cx, Y1 = cy, X2 = p.X, Y2 = p.Y, Stroke = gridBrush, StrokeThickness = 1 });
            var lp = Pt(i, 1.26);
            var tb = new TextBlock { Text = RadarLabels[i], Foreground = DialogUi.TextLo, FontSize = 10 };
            Canvas.SetLeft(tb, lp.X - 18);
            Canvas.SetTop(tb, lp.Y - 7);
            _radarCanvas.Children.Add(tb);
        }

        void DrawData(double[]? vals, Color c)
        {
            if (vals == null || vals.Length != 6) return;
            var poly = new Polygon
            {
                Fill = new SolidColorBrush(Color.FromArgb(55, c.R, c.G, c.B)),
                Stroke = new SolidColorBrush(c),
                StrokeThickness = 1.8
            };
            for (int i = 0; i < 6; i++) poly.Points.Add(Pt(i, Math.Clamp(vals[i] / 10.0, 0.15, 1.0)));
            _radarCanvas.Children.Add(poly);
        }

        DrawData(left, Color.FromRgb(0x38, 0xBD, 0xF8));
        DrawData(right, Color.FromRgb(0x4C, 0xC9, 0x5A));
    }

    public void UpdateRecords(List<BudsConnection.GoldenRecord> records, uint activeUid)
    {
        _recordsPanel.Children.Clear();
        if (records.Count == 0)
        {
            _recordsPanel.Children.Add(new TextBlock
            {
                Text = Loc.T("No calibrated profile stored yet"),
                Foreground = DialogUi.TextLo,
                FontSize = 11.5,
                Margin = new Thickness(2)
            });
            return;
        }
        foreach (var rec in records)
        {
            var captured = rec;
            var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel();
            string tag = rec.Uid == activeUid ? $"  ✓ {Loc.T("active")}" : "";
            info.Children.Add(new TextBlock { Text = rec.Name + tag, Foreground = DialogUi.TextHi, FontSize = 12.5, FontWeight = FontWeights.SemiBold });
            info.Children.Add(new TextBlock
            {
                Text = Loc.T(rec.Scan.Length > 0 ? "Ear scan + hearing test" : "Hearing test"),
                Foreground = DialogUi.TextLo,
                FontSize = 10.5
            });
            Grid.SetColumn(info, 0);

            var applyBtn = DialogUi.MakeBtn(Loc.T("Apply"), width: 78);
            applyBtn.Height = 28;
            applyBtn.Click += (_, _) => _onApply(captured);
            Grid.SetColumn(applyBtn, 1);

            var delBtn = DialogUi.MakeBtn("✕", width: 32);
            delBtn.Height = 28;
            delBtn.Margin = new Thickness(0);
            delBtn.Click += (_, _) => _onDelete(captured);
            Grid.SetColumn(delBtn, 2);

            row.Children.Add(info);
            row.Children.Add(applyBtn);
            row.Children.Add(delBtn);
            _recordsPanel.Children.Add(new Border
            {
                Background = DialogUi.CardBg,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 4),
                Child = row
            });
        }
    }
}

/// <summary>Interactive Personalized ANC Calibration dialog (0x011A / 0x0412 / push 0x0B).</summary>
public sealed class PersonalAncDialog : Window
{
    private readonly Action _onRun;
    private readonly Action _onApplyStored;
    private readonly Action _onCancel;
    private readonly TextBlock _storedText;
    private readonly TextBlock _statusText;
    private readonly Button _runBtn;
    private readonly Button _applyBtn;
    private bool _running;

    public PersonalAncDialog(bool stored, Action onRun, Action onApplyStored, Action onCancel)
    {
        _onRun = onRun;
        _onApplyStored = onApplyStored;
        _onCancel = onCancel;
        DialogUi.InitWindow(this, "Personalized ANC", 430, 260);

        var root = new StackPanel { Margin = new Thickness(18) };
        root.Children.Add(new TextBlock
        {
            Text = Loc.T("Measures your ear canal acoustics to tailor Active Noise Cancellation depth. Wear both earbuds in a quiet place."),
            Foreground = DialogUi.TextLo,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        });

        _storedText = new TextBlock { Foreground = DialogUi.TextHi, FontSize = 12, Margin = new Thickness(0, 0, 0, 10) };
        root.Children.Add(new Border
        {
            Background = DialogUi.CardBg,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10),
            Margin = new Thickness(0, 0, 0, 10),
            Child = _storedText
        });

        _statusText = new TextBlock
        {
            Text = "",
            Foreground = DialogUi.Accent,
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 20,
            Margin = new Thickness(0, 0, 0, 12)
        };
        root.Children.Add(_statusText);

        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        _runBtn = DialogUi.MakeBtn(Loc.T("Run calibration"), primary: true, width: 130);
        _runBtn.Click += (_, _) =>
        {
            if (_running) { _onCancel(); SetRunning(false, Loc.T("Calibration cancelled")); }
            else { SetRunning(true, Loc.T("Calibrating Personalized ANC… keep still for ~10s")); _onRun(); }
        };
        _applyBtn = DialogUi.MakeBtn(Loc.T("Apply stored"), width: 118);
        _applyBtn.Click += (_, _) => _onApplyStored();
        var closeBtn = DialogUi.MakeBtn(Loc.T("Close"), width: 82);
        closeBtn.Margin = new Thickness(0);
        closeBtn.Click += (_, _) => Close();
        btns.Children.Add(_runBtn);
        btns.Children.Add(_applyBtn);
        btns.Children.Add(closeBtn);
        root.Children.Add(btns);

        Content = root;
        UpdateStored(stored);
        Closed += (_, _) => { if (_running) _onCancel(); };
    }

    public void UpdateStored(bool stored)
    {
        _storedText.Text = (stored ? "● " : "○ ") + Loc.T(stored ? "Calibrated profile stored on earbuds" : "No calibrated profile stored yet");
        _storedText.Foreground = stored ? DialogUi.Green : DialogUi.TextLo;
        _applyBtn.Visibility = stored ? Visibility.Visible : Visibility.Collapsed;
    }

    public void SetRunning(bool running, string status)
    {
        _running = running;
        _runBtn.Content = Loc.T(running ? "Cancel" : "Run calibration");
        _statusText.Text = status;
        _statusText.Foreground = running ? DialogUi.Accent : DialogUi.TextHi;
    }
}

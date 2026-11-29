using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace BetaLauncher;

public partial class FpsOverlayWindow : Window
{
    private readonly Process _game;
    private readonly Process _presentMon;
    private readonly DispatcherTimer _timer;
    private readonly object _framesLock = new();
    private readonly Queue<DateTime> _frames = new();
    private int _timeColumn = -1;
    private bool _headerSeen;

    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x20;
    private const int WsExToolWindow = 0x80;
    private const int WsExNoActivate = 0x08000000;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpShowWindow = 0x0040;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    private static readonly IntPtr HwndTopmost = new(-1);

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

    public FpsOverlayWindow(Process game, Process presentMon)
    {
        InitializeComponent();
        _game = game;
        _presentMon = presentMon;
        Loaded += OnLoaded;
        Closed += (_, _) => StopCapture();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += UpdateOverlay;
        _timer.Start();
        _ = ReadCaptureOutputAsync();
        _ = ReadCaptureErrorAsync();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        int style = GetWindowLong(hwnd, GwlExStyle);
        SetWindowLong(hwnd, GwlExStyle, style | WsExTransparent | WsExToolWindow | WsExNoActivate);
        UpdateOverlay(this, EventArgs.Empty);
    }

    private async Task ReadCaptureOutputAsync()
    {
        try
        {
            while (!_presentMon.StandardOutput.EndOfStream)
            {
                string? line = await _presentMon.StandardOutput.ReadLineAsync();
                if (line == null) break;
                if (!_headerSeen)
                {
                    string[] header = ParseCsv(line);
                    _timeColumn = Array.FindIndex(header, x => x.Equals("MsBetweenPresents", StringComparison.OrdinalIgnoreCase));
                    if (_timeColumn < 0)
                        _timeColumn = Array.FindIndex(header, x => x.Equals("MsBetweenDisplayChange", StringComparison.OrdinalIgnoreCase));
                    if (_timeColumn >= 0) _headerSeen = true;
                    continue;
                }

                string[] fields = ParseCsv(line);
                if (_timeColumn >= fields.Length ||
                    !double.TryParse(fields[_timeColumn], NumberStyles.Float, CultureInfo.InvariantCulture, out double delta) ||
                    delta <= 0 || delta > 10000) continue;

                DateTime now = DateTime.UtcNow;
                lock (_framesLock)
                {
                    _frames.Enqueue(now);
                    while (_frames.Count > 0 && (now - _frames.Peek()).TotalSeconds > 1) _frames.Dequeue();
                }
            }
        }
        catch { }
    }

    private async Task ReadCaptureErrorAsync()
    {
        try { while (await _presentMon.StandardError.ReadLineAsync() != null) { } }
        catch { }
    }

    private void UpdateOverlay(object? sender, EventArgs e)
    {
        if (_game.HasExited || _presentMon.HasExited)
        {
            Close();
            return;
        }

        int fps;
        lock (_framesLock)
        {
            DateTime cutoff = DateTime.UtcNow.AddSeconds(-1);
            while (_frames.Count > 0 && _frames.Peek() < cutoff) _frames.Dequeue();
            fps = _frames.Count;
        }
        FpsText.Text = fps == 0 ? "--" : fps.ToString(CultureInfo.InvariantCulture);

        try
        {
            _game.Refresh();
            IntPtr gameHwnd = _game.MainWindowHandle;
            if (gameHwnd == IntPtr.Zero || !GetClientRect(gameHwnd, out RECT client)) return;
            POINT topLeft = new() { X = client.Left, Y = client.Top };
            POINT bottomRight = new() { X = client.Right, Y = client.Bottom };
            if (!ClientToScreen(gameHwnd, ref topLeft) || !ClientToScreen(gameHwnd, ref bottomRight)) return;

            IntPtr overlayHwnd = new WindowInteropHelper(this).Handle;
            SetWindowPos(overlayHwnd, HwndTopmost, topLeft.X + 16, topLeft.Y + 16,
                0, 0, SwpNoActivate | SwpNoSize | SwpShowWindow);
        }
        catch { }
    }

    private void StopCapture()
    {
        _timer.Stop();
        try { if (!_presentMon.HasExited) _presentMon.Kill(true); } catch { }
    }

    private static string[] ParseCsv(string row)
    {
        List<string> fields = new();
        StringBuilder field = new();
        bool quoted = false;
        for (int i = 0; i < row.Length; i++)
        {
            char c = row[i];
            if (c == '"')
            {
                if (quoted && i + 1 < row.Length && row[i + 1] == '"') { field.Append('"'); i++; }
                else quoted = !quoted;
            }
            else if (c == ',' && !quoted) { fields.Add(field.ToString()); field.Clear(); }
            else field.Append(c);
        }
        fields.Add(field.ToString());
        return fields.ToArray();
    }
}

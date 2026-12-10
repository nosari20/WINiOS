using System.Text.Json;
using IosDevSetup.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace IosDevSetup.Controls;

/// <summary>
/// CPU and memory of the running app, once a second, from the device's sysmon service
/// (pymobiledevice3 developer dvt sysmon process monitor process). Last two minutes as sparklines.
/// </summary>
public sealed partial class MonitorView : UserControl
{
    private const string Pymobiledevice3 = "/opt/pymobiledevice3/bin/pymobiledevice3";
    private const int MaxSamples = 120;

    private readonly record struct Sample(DateTime At, double Cpu, double MemoryMb, long Threads, double DiskReadMb, double DiskWriteMb);

    private readonly List<Sample> _samples = [];
    private readonly DispatcherQueue _queue;
    private CancellationTokenSource? _cts;
    private string? _product;
    private double _peakMb;
    private string? _problem;

    public bool IsRunning => _cts != null;

    public MonitorView()
    {
        InitializeComponent();
        _queue = DispatcherQueue.GetForCurrentThread();
        AppState.Current.StatusChanged += (_, _) => Update();
        Update();
    }

    private static string? AppName => AppState.Current.Status?.ProductName;

    private void Update()
    {
        StartText.Text = IsRunning ? "Stop" : "Start";
        StartIcon.Glyph = IsRunning ? "" : "";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(StartButton, IsRunning ? "Stop monitoring" : "Start monitoring");
        StartButton.IsEnabled = IsRunning || (AppState.Current.Status?.DeviceReady == true && AppName != null
                                              && AppState.Current.Status?.LauncherInstalled == true);
        StateText.Text = IsRunning
            ? (_samples.Count == 0 ? $"Waiting for {_product}..." : $"{_product}, every second")
            : _problem ?? (_samples.Count > 0 ? "Stopped" : "");
        Charts.Visibility = _samples.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Visibility = _samples.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void StartStop_Click(object sender, RoutedEventArgs e)
    {
        if (IsRunning) Stop();
        else if (AppName is { } app) Follow(app);
    }

    /// <summary>Starts sampling the app (after Run opened it); restarts for another app.</summary>
    public void Follow(string product)
    {
        if (string.IsNullOrEmpty(product) || AppState.Current.Status?.LauncherInstalled != true) return;
        if (IsRunning && product == _product) return;
        Stop();
        _ = RunAsync(product);
    }

    public void Stop() => _cts?.Cancel();

    private async Task RunAsync(string product)
    {
        for (var i = 0; i < 50 && IsRunning; i++) await Task.Delay(100);
        var cts = new CancellationTokenSource();
        _cts = cts;
        _product = product;
        _problem = null;
        _samples.Clear();
        _peakMb = 0;
        Update();
        string? last = null;
        // --keep-monitoring: the app may be relaunched (Run again); the process is found again by name.
        var command = "export USBMUXD_SOCKET_ADDRESS=/var/run/usbmuxd NO_COLOR=1 TERM=dumb PYTHONUNBUFFERED=1; " +
                      $"exec {Pymobiledevice3} developer dvt sysmon process monitor process --userspace " +
                      $"-f name={Wsl.Quote(product)} --choose last --keep-monitoring -i 1000";
        try
        {
            await Wsl.RunAsync(AppState.Current.Settings.Distro, command, line =>
            {
                if (line.StartsWith('{') && Parse(line) is { } sample) _queue.TryEnqueue(() => Add(sample));
                else if (!string.IsNullOrWhiteSpace(line)) last = line.Trim();
            }, user: "root", cancellationToken: cts.Token);
        }
        finally
        {
            if (!cts.IsCancellationRequested && last != null)
                _problem = "Monitoring stopped: " + (last.Length > 160 ? last[..160] + "..." : last);
            cts.Dispose();
            _cts = null;
            Update();
        }
    }

    private static Sample? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            double Num(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
            return new Sample(DateTime.Now, Num("cpuUsage"), Num("physFootprint") / 1048576.0,
                (long)Num("threadCount"), Num("diskBytesRead") / 1048576.0, Num("diskBytesWritten") / 1048576.0);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private void Add(Sample sample)
    {
        _samples.Add(sample);
        if (_samples.Count > MaxSamples) _samples.RemoveAt(0);
        _peakMb = Math.Max(_peakMb, sample.MemoryMb);
        CpuValue.Text = $"{sample.Cpu:0}%";
        MemValue.Text = Megabytes(sample.MemoryMb);
        ThreadsValue.Text = sample.Threads > 0 ? sample.Threads.ToString() : "-";
        DiskValue.Text = $"{Megabytes(sample.DiskReadMb)} / {Megabytes(sample.DiskWriteMb)}";
        PeakValue.Text = Megabytes(_peakMb);
        Draw();
        Update();
    }

    private static string Megabytes(double mb) => mb >= 1024 ? $"{mb / 1024:0.00} GB" : $"{mb:0.0} MB";

    // ------------------------------------------------------------------ sparklines
    private void Chart_SizeChanged(object sender, SizeChangedEventArgs e) => Draw();

    private (double Max, string Scale) CpuRange()
    {
        var max = Math.Max(100, _samples.Count == 0 ? 0 : _samples.Max(s => s.Cpu));
        max = Math.Ceiling(max / 100) * 100;
        return (max, $"0-{max:0}%, last {Span()}");
    }

    private (double Max, string Scale) MemRange()
    {
        var top = _samples.Count == 0 ? 1 : _samples.Max(s => s.MemoryMb);
        // A round top: 1, 2 or 5 times a power of ten above the highest value.
        var step = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(top, 1))));
        var max = new[] { 1, 2, 5, 10 }.Select(m => m * step).First(v => v >= top);
        return (max, $"0-{Megabytes(max)}, last {Span()}");
    }

    private string Span()
    {
        if (_samples.Count < 2) return "seconds";
        var s = (_samples[^1].At - _samples[0].At).TotalSeconds;
        return s >= 90 ? $"{s / 60:0} min" : $"{s:0} s";
    }

    private void Draw()
    {
        var (cpuMax, cpuScale) = CpuRange();
        var (memMax, memScale) = MemRange();
        CpuScale.Text = cpuScale;
        MemScale.Text = memScale;
        Plot(CpuChart, CpuLine, CpuBase, s => s.Cpu, cpuMax);
        Plot(MemChart, MemLine, MemBase, s => s.MemoryMb, memMax);
    }

    private void Plot(FrameworkElement chart, Polyline line, Line baseline, Func<Sample, double> value, double max)
    {
        var width = chart.ActualWidth;
        var height = chart.ActualHeight;
        if (width <= 0 || height <= 0) return;
        baseline.X1 = 0;
        baseline.X2 = width;
        baseline.Y1 = baseline.Y2 = height - 0.5;
        var points = new Microsoft.UI.Xaml.Media.PointCollection();
        // Newest on the right; a full window spans the width.
        var step = width / (MaxSamples - 1);
        var start = width - step * (_samples.Count - 1);
        for (var i = 0; i < _samples.Count; i++)
        {
            var y = height - 1 - Math.Clamp(value(_samples[i]) / max, 0, 1) * (height - 3);
            points.Add(new Point(start + i * step, y));
        }
        line.Points = points;
    }

    private void Chart_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_samples.Count == 0 || sender is not FrameworkElement chart) return;
        var x = e.GetCurrentPoint(chart).Position.X;
        var width = chart.ActualWidth;
        var step = width / (MaxSamples - 1);
        var start = width - step * (_samples.Count - 1);
        var index = (int)Math.Round((x - start) / step);
        if (index < 0 || index >= _samples.Count) { HideCursor(); return; }
        var sample = _samples[index];
        var cx = start + index * step;
        foreach (var (cursor, c) in new[] { (CpuCursor, CpuChart), (MemCursor, MemChart) })
        {
            cursor.X1 = cursor.X2 = cx;
            cursor.Y1 = 0;
            cursor.Y2 = c.ActualHeight;
            cursor.Visibility = Visibility.Visible;
        }
        var ago = (int)(DateTime.Now - sample.At).TotalSeconds;
        CpuHover.Text = $"{sample.Cpu:0}%, {ago} s ago";
        MemHover.Text = $"{Megabytes(sample.MemoryMb)}, {ago} s ago";
    }

    private void Chart_PointerExited(object sender, PointerRoutedEventArgs e) => HideCursor();

    private void HideCursor()
    {
        CpuCursor.Visibility = MemCursor.Visibility = Visibility.Collapsed;
        CpuHover.Text = MemHover.Text = "";
    }
}

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using IosDevSetup.Services.Screen;

namespace IosDevSetup.Services;

/// <summary>
/// The command line's touch (tap, swipe, type, press) on the device's screen, through the shared screen server:
/// each command holds it (its 15 s linger keeps it warm between quick commands), waits until it is Ready, reads the
/// rotation from GET /codec once, then posts /touch, /key or /button with the run's password. A finger or key it
/// put down is lifted on every way out (error, the command line gone). Returns the exit code; the lines, the result
/// last, go to report. The caller has checked the request (<see cref="TouchFormat.RequestError"/>) and refreshed
/// the device status.
/// </summary>
public static class ScreenInput
{
    private static readonly TimeSpan ReadyLimit = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan PollEvery = TimeSpan.FromMilliseconds(100);
    /// <summary>After each key request: without the pause, characters were lost (spike).</summary>
    private static readonly TimeSpan KeyPause = TimeSpan.FromMilliseconds(30);
    /// <summary>How long a tap's finger stays down.</summary>
    private static readonly TimeSpan TapHold = TimeSpan.FromMilliseconds(50);
    /// <summary>The last release, sent even when the command was cancelled.</summary>
    private static readonly TimeSpan LetGoLimit = TimeSpan.FromSeconds(3);

    // Loopback only, so never through a proxy.
    private static readonly HttpClient Http = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(5) };

    public static Task<int> TapAsync(int x, int y, Action<string> report, CancellationToken ct) =>
        RunAsync([(x, y)], report, ct, async (screen, ct) =>
        {
            var at = screen.Native(x, y);
            await screen.TouchAsync("contact", at, ct).ConfigureAwait(false);
            await Task.Delay(TapHold, ct).ConfigureAwait(false);
            await screen.TouchAsync("release", at, ct).ConfigureAwait(false);
            return TouchFormat.Tapped(x, y);
        });

    public static Task<int> SwipeAsync(int x1, int y1, int x2, int y2, int ms, Action<string> report, CancellationToken ct) =>
        RunAsync([(x1, y1), (x2, y2)], report, ct, async (screen, ct) =>
        {
            var points = ScreenGeometry.SwipePoints((x1, y1), (x2, y2), ms);
            // Paced on a clock: a delay waits for the timer's tick and each request takes a round trip.
            var clock = Stopwatch.StartNew();
            for (var i = 0; i < points.Count; i++)
            {
                if (ScreenGeometry.WaitBeforePoint(i, clock.Elapsed) is { } wait && wait > TimeSpan.Zero)
                    await Task.Delay(wait, ct).ConfigureAwait(false);
                await screen.TouchAsync("contact", screen.Native(points[i].X, points[i].Y), ct).ConfigureAwait(false);
            }
            await screen.TouchAsync("release", screen.Native(x2, y2), ct).ConfigureAwait(false);
            return TouchFormat.Swiped(x1, y1, x2, y2);
        });

    public static Task<int> TypeAsync(string text, Action<string> report, CancellationToken ct)
    {
        var chords = HidText.Chords(text, out var error);
        if (chords == null) { report(error!); return Task.FromResult(2); }
        return RunAsync([], report, ct, async (screen, ct) =>
        {
            foreach (var chord in chords) await screen.KeyAsync(chord, ct).ConfigureAwait(false);
            return TouchFormat.Typed(chords.Count);
        });
    }

    public static Task<int> PressAsync(string name, Action<string> report, CancellationToken ct)
    {
        if (TouchFormat.PressError(name) is { } unknown) { report(unknown); return Task.FromResult(2); }
        var key = HidText.Named(name);
        return RunAsync([], report, ct, async (screen, ct) =>
        {
            if (key != null) await screen.KeyAsync(key, ct).ConfigureAwait(false);
            else await screen.PostAsync("/button", TouchFormat.ButtonBody(name), ct).ConfigureAwait(false);
            return TouchFormat.Pressed(name);
        });
    }

    /// <summary>The checks and the server, then <paramref name="act"/>; <paramref name="positions"/> are the
    /// screenshot pixels it touches (none for keys and buttons: they need no screenshot).</summary>
    private static async Task<int> RunAsync((int X, int Y)[] positions, Action<string> report, CancellationToken ct,
        Func<Screen, CancellationToken, Task<string>> act)
    {
        var state = AppState.Current;
        if (!state.Settings.AllowCliTouch) { report(TouchFormat.SettingOff); return 5; }
        var status = state.Status;
        if (DeviceHint.ToolsProblem(status) is { } notReady) { report(notReady); return 5; }
        if (!ScreenSupport.IosSupports(status!.DeviceOs)) { report(TouchFormat.OldIos); return 5; }

        (int W, int H) shot = default;
        if (positions.Length > 0)
        {
            if (ScreenshotMemory.Last(status.DeviceUdid) is not { } last) { report(TouchFormat.NoScreenshot); return 2; }
            shot = last;
            foreach (var (x, y) in positions)
                if (ScreenGeometry.PixelError(x, y, shot.W, shot.H) is { } outside) { report(outside); return 2; }
        }

        using var hold = ScreenServer.Shared.Acquire();
        Screen? screen = null;
        try
        {
            var server = await WaitReadyAsync(ct).ConfigureAwait(false);
            if (server.Kind != ScreenServerKind.Ready)
            {
                report(server.Message ?? "The screen server wasn't ready within 30 s.");
                return 5;
            }
            screen = new Screen(server.Port, ScreenSupport.AuthHeader(server.Password), shot);
            var panel = await screen.CodecAsync(ct).ConfigureAwait(false);
            if (panel == null) { report("The screen server didn't say the screen's size and rotation."); return 5; }
            if (positions.Length > 0 && !ScreenGeometry.SameUpright(shot, panel.Value)) { report(TouchFormat.Turned); return 2; }
            screen.Rotation = panel.Value.Rotation;
            report(await act(screen, ct).ConfigureAwait(false));
            return 0;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return 1;   // the command line went away: nobody reads this
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ScreenAnswerException)
        {
            report("The screen server didn't take it: " + ex.Message);
            return 5;
        }
        finally
        {
            if (screen != null) await screen.LetGoAsync().ConfigureAwait(false);
        }
    }

    /// <summary>The server's state once Ready or Failed, else after <see cref="ReadyLimit"/>.</summary>
    private static async Task<ScreenServerState> WaitReadyAsync(CancellationToken ct)
    {
        var until = DateTime.UtcNow + ReadyLimit;
        for (;;)
        {
            var state = ScreenServer.Shared.State;
            if (state.Kind is ScreenServerKind.Ready or ScreenServerKind.Failed || DateTime.UtcNow >= until) return state;
            await Task.Delay(PollEvery, ct).ConfigureAwait(false);
        }
    }

    /// <summary>The server answered with an error status.</summary>
    private sealed class ScreenAnswerException(string message) : Exception(message);

    /// <summary>One command's view of the server: where it is, the rotation, and what it holds down.</summary>
    private sealed class Screen(int port, string auth, (int W, int H) shot)
    {
        private readonly Uri _base = new($"http://127.0.0.1:{port}");
        private (int X, int Y)? _finger;   // a contact not released yet
        private bool _keyDown;              // usages sent, the empty set not yet

        public int Rotation { get; set; }

        /// <summary>A screenshot pixel on the native panel, with the current rotation.</summary>
        public (int X, int Y) Native(double x, double y)
        {
            var (fx, fy) = ScreenGeometry.Fraction(x, y, shot.W, shot.H);
            return ScreenGeometry.ToNative(fx, fy, Rotation);
        }

        /// <summary>GET /codec's display: the panel's size and rotation; null when it has none.</summary>
        public async Task<(int W, int H, int Rotation)?> CodecAsync(CancellationToken ct)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(_base, "/codec"));
            request.Headers.TryAddWithoutValidation("Authorization", auth);
            using var response = await Http.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw await RefusedAsync("/codec", response, ct).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            try
            {
                using var json = JsonDocument.Parse(text);
                if (!json.RootElement.TryGetProperty("display", out var display) || display.ValueKind != JsonValueKind.Object
                    || !display.TryGetProperty("width", out var w) || !display.TryGetProperty("height", out var h))
                    return null;
                var rotation = display.TryGetProperty("rotation", out var r) && r.ValueKind == JsonValueKind.Number
                    ? (int)Math.Round(r.GetDouble()) : 0;
                return (w.GetInt32(), h.GetInt32(), rotation);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
            {
                return null;
            }
        }

        public async Task TouchAsync(string type, (int X, int Y) at, CancellationToken ct)
        {
            if (type == "contact") _finger = at;
            await PostAsync("/touch", TouchFormat.TouchBody(type, at.X, at.Y), ct).ConfigureAwait(false);
            if (type == "release") _finger = null;
        }

        /// <summary>Holds the chord, then lets go (<see cref="HidText.Steps"/>: Shift alone first), with a pause after
        /// each request.</summary>
        public async Task KeyAsync(int[] usages, CancellationToken ct)
        {
            foreach (var held in HidText.Steps(usages))
            {
                if (held.Length > 0) _keyDown = true;
                await PostAsync("/key", TouchFormat.KeyBody(held), ct).ConfigureAwait(false);
                if (held.Length == 0) _keyDown = false;
                await Task.Delay(KeyPause, ct).ConfigureAwait(false);
            }
        }

        /// <summary>Posts a JSON body (made by <see cref="TouchFormat"/>).</summary>
        public async Task PostAsync(string path, string json, CancellationToken ct)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_base, path))
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
            request.Headers.TryAddWithoutValidation("Authorization", auth);
            using var response = await Http.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw await RefusedAsync(path, response, ct).ConfigureAwait(false);
        }

        /// <summary>The error for a refused request, with what the server said.</summary>
        private static async Task<ScreenAnswerException> RefusedAsync(string path, HttpResponseMessage response, CancellationToken ct)
        {
            string? body = null;
            try { body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false); }
            catch (HttpRequestException) { }
            return new ScreenAnswerException(TouchFormat.Answered(path, (int)response.StatusCode, body));
        }

        /// <summary>Lifts a finger or key still down (the command failed or was cancelled half way), whatever happens.</summary>
        public async Task LetGoAsync()
        {
            using var limit = new CancellationTokenSource(LetGoLimit);
            try
            {
                if (_keyDown) await PostAsync("/key", TouchFormat.KeyBody([]), limit.Token).ConfigureAwait(false);
                if (_finger is { } at) await PostAsync("/touch", TouchFormat.TouchBody("release", at.X, at.Y), limit.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or ScreenAnswerException) { }
            _keyDown = false;
            _finger = null;
        }
    }
}

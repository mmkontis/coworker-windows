using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FlaUI.Core.Capturing;
using FlaUI.Core.AutomationElements;
using FlaUI.UIA3;
using NAudio.CoreAudioApi;

namespace Coworker.E2E;

/// <summary>
/// End-to-end dictation on the real Coworker.exe, as a user does it:
///   1. the app signs in with an email code against a local test server;
///   2. Notepad gets some text typed into it, with real key presses;
///   3. the test holds Ctrl+Shift, plays a recorded voice into the virtual microphone, and lets go;
///   4. the app records, streams the audio to the server, gets the transcript back and pastes it into Notepad;
///   5. the test reads Notepad's text through UI Automation and checks it, and checks the audio the server got.
/// Usage: CoworkerE2E --app <Coworker.exe> [--out <folder>] [--models <models.baseline.json>]
/// </summary>
internal static class Program
{
    /// <param name="Translate">Held with the Translate shortcut: the start message must ask for English.</param>
    private sealed record Case(string Name, string Before, string Clip, string Transcript, string Expected, bool Translate = false, bool SwitchWindow = false);

    // Each transcript is what the clip says, as the server would write it. The expected text is what the
    // user must see in Notepad after the app pasted it (sentence rules: Paste\DictationTextRules.cs).
    private static readonly Case[] Cases =
    {
        new("Empty field", "", "office-at-noon.wav", "Office at noon.", "Office at noon."),
        new("Middle of a sentence", "Meet me at the ", "office-at-noon.wav", "Office at noon.", "Meet me at the office at noon."),
        new("Consecutive dictation", "Meet me at the", "office-at-noon.wav", "Office at noon.", "Meet me at the office at noon."),
        new("After a sentence end", "Done.", "next-step.wav", "Next step.", "Done. Next step."),
        new("Switch windows before release", "", "office-at-noon.wav", "Office at noon.", "Office at noon.", SwitchWindow: true),
        // The fake server answers with the transcript; the real one sends the audio to its translation model.
        new("Translate shortcut", "", "office-at-noon.wav", "Office at noon.", "Office at noon.", Translate: true),
    };

    private sealed record Result(string Name, bool Passed, string Expected, string Got, string Transport, double AudioSeconds,
        double ClipSeconds, double Loudness, string Notes);

    public static async Task<int> Main(string[] args)
    {
        var app = Arg(args, "--app") ?? throw new ArgumentException("--app <path to Coworker.exe> is required");
        var outDir = Path.GetFullPath(Arg(args, "--out") ?? "e2e-output");
        var modelsPath = Arg(args, "--models");
        Directory.CreateDirectory(outDir);
        var clips = Path.Combine(AppContext.BaseDirectory, "clips");

        Console.WriteLine($"Coworker end-to-end test\n  app: {app}\n  output: {outDir}");
        DescribeAudio();

        var models = modelsPath != null && File.Exists(modelsPath) ? File.ReadAllText(modelsPath) : "{\"transcription\":[]}";
        using var server = new FakeServer(18080, models);
        server.Start();
        Console.WriteLine($"Fake server on {server.BaseUrl}");

        var dataDir = Path.Combine(outDir, "appdata");
        WriteFirstRunSettings(dataDir);

        using var recorder = ScreenRecorder.Start(Path.Combine(outDir, "screen.mp4"));
        var results = new List<Result>();
        Process? coworker = null;
        var exitCode = 1;
        try
        {
            coworker = LaunchCoworker(app, server.BaseUrl, dataDir);
            using var automation = new UIA3Automation();
            var appWindow = SignIn(automation, coworker, outDir);
            var ready = await Task.WhenAny(server.Connected, Task.Delay(TimeSpan.FromSeconds(60)));
            if (ready != server.Connected)
                throw new InvalidOperationException("Coworker did not connect to the server within 60 s (not signed in, or it did not start)");
            Console.WriteLine("Coworker is running, signed in and connected");
            await Task.Delay(TimeSpan.FromSeconds(3));   // let the dictionary and model list load

            Screenshot(Path.Combine(outDir, "coworker-desktop.png"));
            var initial = CaptureHome(appWindow, outDir, "home");
            var hwnd = new IntPtr(appWindow.Properties.NativeWindowHandle.Value);
            var original = appWindow.BoundingRectangle;
            // Match the Mac reference at the visible border, excluding the Windows resize frame.
            if (initial.Width >= 1120 && initial.Height >= 720)
            {
                if (!SetWindowPos(hwnd, IntPtr.Zero, 0, 0, original.Width + 1120 - initial.Width,
                        original.Height + 720 - initial.Height, 0x0006))
                    throw new InvalidOperationException("Could not resize the Home window");
                await Task.Delay(900);
                CaptureHome(appWindow, outDir, "reference");
                SetWindowPos(hwnd, IntPtr.Zero, 0, 0, original.Width, original.Height, 0x0006);
                await Task.Delay(750);
                CaptureHome(appWindow, outDir, "restored");
            }
            await WalkPages(appWindow, outDir, server, clips);
            using var notepad = NotepadTarget.Launch();
            using var origin = NotepadTarget.Launch(notepad);
            foreach (var testCase in Cases)
            {
                try
                {
                    results.Add(RunCase(testCase, notepad, origin, server, clips, outDir));
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"   FAIL {testCase.Name}: {ex.Message}");
                    Screenshot(Path.Combine(outDir, "failure.png"));
                    results.Add(new Result(testCase.Name, false, testCase.Expected, ex.Message, "", 0, 0, 0, "the case stopped with an error"));
                }
            }
            exitCode = results.All(r => r.Passed) ? 0 : 1;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"FAILED: {ex.Message}");
            Screenshot(Path.Combine(outDir, "failure.png"));
            results.Add(new Result("Setup", false, "", ex.Message, "", 0, 0, 0, ""));
        }
        finally
        {
            if (coworker is { HasExited: false })
            {
                try { coworker.Kill(entireProcessTree: true); } catch (Exception) { }
            }
            CopyIfExists(Path.Combine(dataDir, "logs", "debug.log"), Path.Combine(outDir, "coworker-debug.log"));
            File.WriteAllLines(Path.Combine(outDir, "server.log"), server.Log);
            File.WriteAllText(Path.Combine(outDir, "results.json"), JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
            WriteSummary(results);
        }
        return exitCode;
    }

    private static Result RunCase(Case testCase, NotepadTarget notepad, NotepadTarget origin, FakeServer server, string clips, string outDir)
    {
        Console.WriteLine($"\n== {testCase.Name}: \"{testCase.Before}\" + voice \"{testCase.Clip}\"");
        var slug = string.Concat(testCase.Name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-'));
        server.NextTranscript = testCase.Transcript;
        notepad.Reset(testCase.Before);
        const string sentinel = "Keep this draft";
        if (testCase.SwitchWindow) origin.Reset(sentinel);
        var takesBefore = server.Takes.Count;
        Thread.Sleep(400);

        TimeSpan clipLength;
        if (testCase.Translate) Keyboard.HoldTranslateShortcut();
        else Keyboard.HoldDictationShortcut();
        try
        {
            Thread.Sleep(600);                                // the app starts recording once the hold is seen
            if (testCase.Name == "Empty field") Screenshot(Path.Combine(outDir, "coworker-recording.png"));
            clipLength = Speaker.Play(Path.Combine(clips, testCase.Clip));
            if (testCase.SwitchWindow) notepad.Focus();
            Thread.Sleep(700);                                // the last word reaches the app before the release
        }
        finally
        {
            if (testCase.Translate) Keyboard.ReleaseTranslateShortcut();   // never leave Alt+Win held down
            else Keyboard.ReleaseDictationShortcut();              // never leave Ctrl+Shift held down
        }

        var got = notepad.WaitForChange(testCase.Before, TimeSpan.FromSeconds(30));
        Screenshot(Path.Combine(outDir, $"{slug}.png"));

        var take = server.Takes.Skip(takesBefore).LastOrDefault();
        var notes = new List<string>();
        double seconds = 0, loudness = 0;
        if (take == null)
        {
            notes.Add("the app sent no recording");
        }
        else
        {
            var audio = take.Audio.ToArray();
            if (take.Transport == "websocket")
            {
                seconds = audio.Length / 32_000.0;   // 16 kHz, 16-bit mono
                loudness = Speaker.Rms(audio);
                Speaker.SavePcm16k(audio, Path.Combine(outDir, $"{slug}-recorded.wav"));
                if (seconds < clipLength.TotalSeconds * 0.8) notes.Add($"recording too short ({seconds:0.00} s for a {clipLength.TotalSeconds:0.00} s clip)");
                if (loudness < 0.005) notes.Add($"recording is silent (loudness {loudness:0.0000})");
            }
            else
            {
                File.WriteAllBytes(Path.Combine(outDir, $"{slug}-upload.bin"), audio);
                notes.Add($"sent over the HTTP fallback ({audio.Length} bytes), not the live socket");
            }
            if (take.Start is { } start)
            {
                if (start["autofix"]?.GetValue<bool>() != false || start["proofread"]?.GetValue<string>() != "auto")
                    notes.Add("unexpected proofread configuration");
                if (start["text_rules"]?.GetValue<bool>() != true) notes.Add("start message without text_rules");
                if (string.IsNullOrWhiteSpace(start["active_app"]?.GetValue<string>())) notes.Add("start message without active_app");
                if (start.ContainsKey("prompt")) notes.Add("start message still sends a prompt");
                // The focused field (role, label, multiline; never its text) goes with the start, or with the stop
                // when UI Automation answered late (Transcription/TakeField.cs).
                if ((start["field"] ?? take.Stop?["field"]) is not JsonObject field || field["role"] == null)
                    notes.Add("no field (role, label) in the start or stop message");
                var translateTo = start["translate"]?["to"]?.GetValue<string>();
                if (testCase.Translate && translateTo != "en") notes.Add("translate: the start message does not ask for English");
                if (!testCase.Translate && translateTo != null) notes.Add($"translate: a dictation take asks for {translateTo}");
            }
        }

        // The text in Notepad and a real, long enough, non-silent recording decide the result; notes about the
        // start message are reported but don't fail the case.
        var originOk = !testCase.SwitchWindow || origin.Text == sentinel;
        if (!originOk) notes.Add("original editor changed");
        var passed = originOk && got == testCase.Expected && take != null
            && !notes.Any(n => n.StartsWith("recording", StringComparison.Ordinal) || n.StartsWith("the app sent", StringComparison.Ordinal)
                || n.StartsWith("translate", StringComparison.Ordinal));
        if (got != testCase.Expected) notes.Insert(0, "pasted text differs");
        var result = new Result(testCase.Name, passed, testCase.Expected, got, take?.Transport ?? "none", Math.Round(seconds, 2),
            Math.Round(clipLength.TotalSeconds, 2), Math.Round(loudness, 4), string.Join("; ", notes));
        Console.WriteLine($"   expected: \"{testCase.Expected}\"\n   got:      \"{got}\"\n   {(passed ? "PASS" : "FAIL")} {result.Notes}");
        return result;
    }

    private static Process LaunchCoworker(string app, string baseUrl, string dataDir)
    {
        var start = new ProcessStartInfo(app)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(app)!,
        };
        start.Environment["COWORKER_API_BASE"] = baseUrl;
        start.Environment["COWORKER_WEB_BASE"] = baseUrl;
        start.Environment["COWORKER_DATA_DIR"] = dataDir;
        start.Environment["COWORKER_E2E"] = "1";
        var process = Process.Start(start) ?? throw new InvalidOperationException("Coworker.exe did not start");
        Console.WriteLine($"Started Coworker (pid {process.Id})");
        return process;
    }

    /// Fresh current-version settings. Older unversioned profiles have already completed onboarding.
    private static void WriteFirstRunSettings(string dataDir)
    {
        Directory.CreateDirectory(dataDir);
        var settings = new JsonObject
        {
            ["schemaVersion"] = 2,
            ["isConnected"] = false,
            ["deviceId"] = FakeServer.DeviceId,
            ["hasCompletedOnboarding"] = false,
            ["dictationShortcut"] = "Ctrl+Shift",
            ["translateShortcutEnabled"] = true,
            ["translateShortcut"] = "Alt+Win",
            ["translateTo"] = "en",
            ["spaceAfterSentenceEnd"] = true,
            ["proofreadMode"] = "auto",
        };
        File.WriteAllText(Path.Combine(dataDir, "settings.json"), settings.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.WriteAllText(Path.Combine(dataDir, "debug.flag"), "end-to-end test");   // turns on debug.log
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out Bounds bounds, int length);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Bounds { public int Left, Top, Right, Bottom; }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

    private static System.Drawing.Rectangle SaveScreen(Window window, string output, string size)
    {
        var rect = window.BoundingRectangle;
        if (DwmGetWindowAttribute(new IntPtr(window.Properties.NativeWindowHandle.Value), 9, out var b, 16) == 0 &&
            b.Right > b.Left && b.Bottom > b.Top)
            rect = System.Drawing.Rectangle.FromLTRB(b.Left, b.Top, b.Right, b.Bottom);
        Capture.Rectangle(rect).ToFile(Path.Combine(output, $"coworker-{size}.png"));
        return rect;
    }

    private static async Task WalkPages(Window window, string output, FakeServer server, string clips)
    {
        async Task<AutomationElement> Find(string id, bool byName = false)
        {
            for (int i=0; i<40; i++)
            {
                var control = window.FindFirstDescendant(cf => byName ? cf.ByName(id) : cf.ByAutomationId(id));
                if (control != null && !control.IsOffscreen && control.IsEnabled) return control;
                await Task.Delay(150);
            }
            SaveScreen(window, output, "failure");
            throw new InvalidOperationException($"Missing UI control {id}");
        }
        async Task Open(string id, string name, bool byName = false)
        {
            (await Find(id, byName)).Click();
            // Edge can start more slowly than a native page on a cold machine.
            if (name == "workflows") await server.WorkflowPaint.WaitAsync(TimeSpan.FromSeconds(25));
            if (name == "analytics")
            {
                // Leave the chart unobstructed when a new page appears under the mouse.
                var title = (await Find("analytics-title")).BoundingRectangle;
                FlaUI.Core.Input.Mouse.MoveTo(new System.Drawing.Point(title.Left + 8, title.Top + 8));
            }
            await Task.Delay(900);
            SaveScreen(window, output, name);
            Console.WriteLine($"Checked screen {name}");
        }
        if ((await Find("week-tip")).Name != "TIP FROM YOUR WEEK") throw new InvalidOperationException("Weekly tip label changed");
        await Open("home-analytics","analytics");
        await Find("analytics-words");
        await Open("range-7","analytics-7");
        if (string.Concat((await Find("analytics-words")).Name.Where(char.IsDigit)) != "5854")
            throw new InvalidOperationException("Seven day total differs from the seven fixture days");
        if (string.Concat((await Find("analytics-all")).Name.Where(char.IsDigit)) != "174580")
            throw new InvalidOperationException("Lifetime word total changed with the selected period");
        await Open("chart-day-1","analytics-marked");
        if (!(await Find("daily-readout")).Name.Replace(",", "").Contains("1050"))
            throw new InvalidOperationException("The selected day does not match the second bar");
        await Open("range-90","analytics-90");
        await Find("chart-day-89");
        await Open("range-30","analytics-30");
        await Find("chart-day-29");
        await Open("analytics-speed","typing");
        await Open("analytics-speed","typing-closed");
        await Open("usage-0","filtered");
        if (!(await Find("history-summary")).Name.StartsWith("1 transcription "))
            throw new InvalidOperationException("Selecting an app should narrow history");
        await Open("history-filter-0","history");
        if (!(await Find("history-summary")).Name.StartsWith("4 transcriptions "))
            throw new InvalidOperationException("All apps should restore the complete list");
        await Open("history-search","history-search");
        await Open("nav-Home","home-preselected");
        await Open("home-day-0","analytics-from-home");
        if (!(await Find("daily-readout")).Name.Contains("490 words"))
            throw new InvalidOperationException("Analytics did not open on the day chosen on Home");
        await Open("nav-History","history");
        if (window.FindFirstDescendant(cf => cf.ByAutomationId("nav-Transcribe")) != null)
            throw new InvalidOperationException("Record is still a separate destination");
        await Open("nav-Meetings","meetings");
        await Open("weekly","meeting-detail");
        if (!(await Find("meeting-transcript")).Name.Contains("send the plan")) throw new InvalidOperationException("Missing meeting transcript");
        await Open("meetings-back","meetings-return");
        (await Find("meetings-search")).Click();
        (await Find("meeting-query")).Click();
        Keyboard.Type("weekly");
        await Task.Delay(500);
        await Find("weekly");
        if (window.FindFirstDescendant(cf => cf.ByAutomationId("planning")) != null)
            throw new InvalidOperationException("Meeting search did not filter the list");
        SaveScreen(window, output, "meeting-search");
        (await Find("meetings-search")).Click();
        await Find("planning");
        await Open("new-meeting","new-meeting");
        await Open("quick-dictation","quick-dictation");
        await Find("transcribe-record");
        (await Find("cancel-meeting")).Click();
        (await Find("new-meeting")).Click();
        (await Find("meeting-system")).Click();
        (await Find("meeting-record")).Click();
        await Find("meeting-stop");
        if (!(await Find("meeting-status")).Name.Contains("Recording microphone"))
            throw new InvalidOperationException("Microphone-only selection was ignored");
        (await Find("nav-History")).Click();
        await Find("history-summary");
        (await Find("meeting-stop")).Click();
        (await Find("meeting-discard")).Click();
        (await Find("nav-Meetings")).Click();
        (await Find("new-meeting")).Click();
        await Open("meeting-record","meeting-recording");
        await Find("meeting-stop");
        if (!(await Find("meeting-status")).Name.Contains("system audio"))
            throw new InvalidOperationException("Missing stereo capture indicator");
        await Task.Delay(600);
        Speaker.PlayOnDefault();
        await Task.Delay(350);
        Speaker.Play(Path.Combine(clips, "office-at-noon.wav"));
        await Task.Delay(550);
        await Open("meeting-stop","meeting-review");
        if (server.RecordingRequests != 0 || server.Takes.Count != 0)
            throw new InvalidOperationException("Stopping or discarding unexpectedly uploaded audio");
        await Find("meeting-save");
        (await Find("account-menu")).Click();
        (await Find("Log Out", true)).Click();
        await Task.Delay(450);
        await Find("meeting-save");
        Console.WriteLine("Sign-out blocked for unsaved meeting");
        (await Find("meeting-save")).Click();
        await Task.Delay(750);
        var retry = await Find("meeting-save");
        if (server.RecordingRequests != 1 || server.SavedMeeting != null) throw new InvalidOperationException("Expected a failed PUT");
        retry.Click();
        for (int i = 0; i < 50 && server.SavedMeeting == null; i++) await Task.Delay(150);
        if (server.SavedMeeting == null || !server.MeetingAudioReceived || server.RecordingRequests != 2 || server.Takes.Count != 0)
            throw new InvalidOperationException("Retry must save one meeting with real audio and no dictation");
        await Open(server.SavedMeeting, "meeting-saved");
        if ((await Find("meeting-transcript")).Name != "Office at noon.") throw new InvalidOperationException("Saved meeting did not reopen");
        Console.WriteLine("Passed meeting capture, navigation, discard, retry and saved transcript");
        await Open("nav-Playbooks","playbooks");
        await Open("new-playbook","playbook-editor");
        await Open("cancel-playbook","playbooks-closed");
        await Open("nav-Dictionary","dictionary");
        await Open("dictionary-search","dictionary-search");
        await Open("nav-VoiceCommands","shortcuts");
        await Open("shortcut-editor","shortcut-editor");
        await Open("shortcut-editor","shortcut-closed");
        await Open("nav-Settings","settings");
        if ((await Find("settings-title")).Name != "Shortcuts")
            throw new InvalidOperationException("Settings did not open on Shortcuts");
        foreach (var (section, heading) in new[] { ("language","Language & translation"), ("paste","Paste & Auto-Enter"),
            ("permissions","Permissions"), ("general","General"), ("audio","Audio quality"), ("about","About & diagnostics") })
        {
            await Open("settings-" + section, "settings-" + section);
            if ((await Find("settings-title")).Name != heading)
                throw new InvalidOperationException($"Expected Settings section {heading}");
            var view = window.FindFirstDescendant(cf => cf.ByAutomationId("settings-scroll"))?.Patterns.Scroll;
            if (view != null && view.IsSupported && view.Pattern.VerticallyScrollable.Value)
            {
                view.Pattern.SetScrollPercent(-1, 100);
                await Task.Delay(600);
                SaveScreen(window, output, $"settings-{section}-end");
            }
        }
        await Open("settings-back","settings-closed");
        await Open("nav-Chat","chat");
        await Open("account-menu","profile");
        await Open("Workflows","workflows",true);
        await Open("nav-Home","home-return");
        await Find("home-copy-0");
    }

    private static System.Drawing.Rectangle CaptureHome(Window window, string output, string size)
    {
        var rect = SaveScreen(window, output, size);
        Console.WriteLine($"Visible Coworker frame {rect.Width} x {rect.Height}");
        foreach (var id in new[] { "home-refresh", "home-shortcuts", "home-history", "home-copy-0", "home-tips", "nav-Settings", "nav-Chat", "home-greeting", "home-count" })
        {
            var control = window.FindFirstDescendant(cf => cf.ByAutomationId(id));
            if (control == null || control.IsOffscreen || !rect.Contains(control.BoundingRectangle))
                throw new InvalidOperationException($"Home layout clipped or missing {id}");
            if (id == "home-count" && !control.Name.Contains("24 dictations"))
                throw new InvalidOperationException("Daily count is missing");
            if (id == "home-greeting" && rect.Width >= 1120 && rect.Width <= 1400)
            {
                int left = control.BoundingRectangle.Left - rect.Left - 260;
                Console.WriteLine($"Home left inset after sidebar: {left}px");
                if (left < 22 || left > 55) throw new InvalidOperationException("Unexpected left gap on Home");
            }
        }
        return rect;
    }

    // A localhost-only simulated challenge, regenerated on each test process.
    internal static readonly string SampleCode = Random.Shared.Next(100000, 1000000).ToString();

    private static Window SignIn(UIA3Automation automation, Process app, string output)
    {
        Window? window = null;
        AutomationElement WaitFor(string id, bool byName = false)
        {
            var deadline = DateTime.UtcNow.AddSeconds(35);
            while (!app.HasExited && DateTime.UtcNow < deadline)
            {
                var candidates = automation.GetDesktop().FindAllChildren(cf => cf.ByProcessId(app.Id));
                foreach (var candidate in candidates)
                {
                    var fields = candidate.FindAllDescendants(cf => byName ? cf.ByName(id) : cf.ByAutomationId(id));
                    if (fields.FirstOrDefault(e => !e.IsOffscreen && e.IsEnabled && !e.BoundingRectangle.IsEmpty) is { } field)
                    {
                        window = candidate.AsWindow();
                        return field;
                    }
                }
                Thread.Sleep(200);
            }
            throw new InvalidOperationException($"Login control unavailable: {id}");
        }
        foreach (var step in new[] { "welcome", "microphone", "paste" })
        {
            var next = WaitFor(step == "welcome" ? "Get Started" : "Continue", true);
            window!.SetForeground();
            Thread.Sleep(500);
            SaveScreen(window!, output, step);
            next.Click();
            Thread.Sleep(750);
        }
        SaveScreen(window!, output, "ready");
        var email = WaitFor("login-email");
        Thread.Sleep(500);
        SaveScreen(window!, output, "signin");
        window!.SetForeground();
        email.Click();
        Keyboard.Type(FakeServer.Email);
        WaitFor("login-action").Click();
        var code = WaitFor("login-code");
        Thread.Sleep(350);
        SaveScreen(window!, output, "signin-code");
        code.Click();
        Keyboard.Type(SampleCode);
        WaitFor("login-action").Click();
        WaitFor("account-menu");
        Console.WriteLine("Signed in through Continue with email against the local test service.");
        return window!;
    }

    internal static string FakeJwt()
    {
        static string B64(string json) => Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var exp = DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds();
        return $"{B64("{\"alg\":\"none\",\"typ\":\"JWT\"}")}.{B64($"{{\"sub\":\"{FakeServer.UserId}\",\"email\":\"{FakeServer.Email}\",\"device_id\":\"{FakeServer.DeviceId}\",\"exp\":{exp}}}")}.e2e";
    }

    private static void DescribeAudio()
    {
        Console.WriteLine($"  playback devices: {string.Join(" | ", Speaker.PlaybackDevices())}");
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var mics = enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active).Select(d => d.FriendlyName).ToList();
            var current = enumerator.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Console)
                ? enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console).FriendlyName
                : "none";
            Console.WriteLine($"  microphones: {string.Join(" | ", mics)} (default: {current})");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  microphones: could not list ({ex.Message})");
        }
    }

    private static void Screenshot(string path)
    {
        try { Capture.Screen().ToFile(path); }
        catch (Exception ex) { Console.WriteLine($"  screenshot failed: {ex.Message}"); }
    }

    private static void CopyIfExists(string from, string to)
    {
        if (File.Exists(from)) File.Copy(from, to, overwrite: true);
    }

    private static void WriteSummary(IReadOnlyList<Result> results)
    {
        var md = new StringBuilder("### Coworker for Windows, end to end\n\n| Case | Result | Expected in Notepad | Got | Recording | Notes |\n|---|---|---|---|---|---|\n");
        foreach (var r in results)
        {
            var recording = r.Transport == "websocket" ? $"{r.AudioSeconds} s of {r.ClipSeconds} s, loudness {r.Loudness}" : r.Transport;
            md.Append($"| {r.Name} | {(r.Passed ? "✅" : "❌")} | `{r.Expected}` | `{r.Got}` | {recording} | {r.Notes} |\n");
        }
        Console.WriteLine("\n" + md);
        var summary = Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY");
        if (!string.IsNullOrEmpty(summary)) File.AppendAllText(summary, md.ToString());
    }

    private static string? Arg(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}

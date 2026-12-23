using Whisper.net;
using Whisper.net.LibraryLoader;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Text.RegularExpressions;
class Live : Form
{
    delegate int Audio(IntPtr ptr, int n);
    [DllImport("audio.dll")] static extern int listenToPid(int pid, Audio cb);
    Label caption = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Text = "Loading conversation model...", Font = new Font("Segoe UI", 17, FontStyle.Bold), AutoEllipsis = true };
    Label history = new() { Dock = DockStyle.Top, Height = 57, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.LightSteelBlue, Font = new Font("Segoe UI", 13), AutoEllipsis = true };
    List<float> samples = new(), recent = new();
    ContextEngine context = new();
    volatile string state = "loading";
    volatile bool enabled = true;
    volatile int contextGen;
    int learn = -1;
    float[] clip;
    Button a = new() { Text = "Learn A", ForeColor = Color.FromArgb(102, 224, 255) }, b = new() { Text = "Learn B", ForeColor = Color.FromArgb(255, 202, 102) };
    void Learn(int k)
    {
        lock (samples)
        {
            if (paused) return;
            clip = recent.ToArray(); learn = k;
            (k == 0 ? a : b).Text = "Checking";
        }
    }
    void Review(int generation, int num, string text, long ms)
    {
        if (ended || generation != contextGen || !enabled) return;
        BeginInvoke(() =>
        {
            if (generation != contextGen || !enabled || text.Length == 0) return;
            var label = Equals(caption.Tag, num) ? caption : Equals(history.Tag, num) ? history : null;
            if (label == null) return;
            string prefix = label.Text.StartsWith("A   ") ? "A   " : label.Text.StartsWith("B   ") ? "B   " : "";
            label.Text = prefix + text + "  ✓";
        });
    }

    volatile bool paused, ended;
    int epoch, silence, reset;
    long received;
    [STAThread] static void Main() { ApplicationConfiguration.Initialize(); Application.Run(new Live()); }
    Live()
    {
        Text = "Kick • Mandarin to English"; BackColor = Color.FromArgb(16, 20, 27); ForeColor = Color.White; Opacity = .95; TopMost = true;
        var r = Screen.PrimaryScreen.WorkingArea;
        Bounds = new Rectangle(r.Left + r.Width / 7, r.Bottom - 280, r.Width * 5 / 7, 206);
        MinimumSize = new Size(480, 190);
        var pause = new Button { Text = "Pause", Dock = DockStyle.Right, Width = 74, FlatStyle = FlatStyle.Flat };
        pause.Click += (_, _) => { lock (samples) { paused = !paused; caption.Tag = null; epoch++; contextGen++; learn = -1; recent.Clear(); samples.Clear(); silence = 0; pause.Text = paused ? "Resume" : "Pause"; history.Text = ""; caption.Text = paused ? "Paused" : "Listening..."; } };
        var panel = new TableLayoutPanel { Dock = DockStyle.Right, Width = 110, RowCount = 5, ColumnCount = 1 };
        for (int j = 0; j < 5; j++) panel.RowStyles.Add(new RowStyle(SizeType.Percent, 20));
        var clear = new Button { Text = "Reset voices", Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat };
        clear.Click += (_, _) => { lock (samples) { epoch++; reset++; contextGen++; a.Text = "Learn A"; b.Text = "Learn B"; learn = -1; recent.Clear(); samples.Clear(); silence = 0; caption.Tag = null; history.Text = ""; caption.ForeColor = Color.White; caption.Text = paused ? "Paused" : "Learning voices..."; } };
        a.Click += (_, _) => Learn(0); b.Click += (_, _) => Learn(1);
        var toggle = new Button { Text = "Context on" };
        toggle.Click += (_, _) => { enabled = !enabled; contextGen++; toggle.Text = enabled ? "Context on" : "Context off"; };
        foreach (var btn in new[] { a, b, clear, toggle, pause }) { btn.Dock = DockStyle.Fill; btn.FlatStyle = FlatStyle.Flat; btn.Margin = new Padding(1); panel.Controls.Add(btn); }
        context.Result = Review; context.State = x => state = x;
        var tips = new ToolTip(); tips.SetToolTip(a, "Use the last 3 seconds of clear speech for A"); tips.SetToolTip(b, "Use the last 3 seconds of clear speech for B");
        Controls.Add(caption); Controls.Add(history); Controls.Add(panel);
        FormClosing += (_, _) => { ended = true; context.Dispose(); };
        Shown += (_, _) => Task.Run(Run);
    }
    void ShowLine(string line, string status, int id, bool next = false, int speaker = -1, int num = -1)
    {
        if (!ended) BeginInvoke(() =>
        {
            if (id == epoch)
            {
                Text = "Mandarin → English   •   Firefox   •   " + status + " • Context " + (enabled ? state : "off");
                if (next && caption.Tag != null) { history.Tag = caption.Tag; history.Text = caption.Text; history.ForeColor = caption.ForeColor; }
                caption.ForeColor = speaker == 0 ? Color.FromArgb(102, 224, 255) : speaker == 1 ? Color.FromArgb(255, 202, 102) : Color.White;
                if (speaker >= 0) line = (speaker == 0 ? "A   " : "B   ") + line;
                if (line != null) { caption.Text = line; caption.Tag = num; }
            }
        });
    }
    int Input(IntPtr ptr, int n)
    {
        if (ended) return 0;
        if (paused) return 1;
        short[] b = new short[n]; if (ptr != IntPtr.Zero) Marshal.Copy(ptr, b, 0, n);
        lock (samples)
        {
            if (paused) return 1;
            double power = 0;
            foreach (short x in b) { float y = x / 32768f; power += y * y; samples.Add(y); recent.Add(y); }
            if (recent.Count > 48000) recent.RemoveRange(0, recent.Count - 48000);
            if (power > n * .000004) { silence = 0; } else silence += n;
            if (silence >= samples.Count && samples.Count > 4800) { samples.RemoveRange(0, samples.Count - 4800); silence = 4800; }
            if (samples.Count > 160000) samples.RemoveRange(0, samples.Count - 160000);
            received += n;
        }
        return 1;
    }
    async Task Run()
    {
        try
        {
            var targets = Process.GetProcessesByName("firefox").Where(x => x.MainWindowTitle.Contains("on KICK", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (targets.Length != 1) throw new Exception("Bring the Kick stream to the front in one Firefox instance, then reopen this overlay.");
            var target = targets[0];
            using var voices = new Voices();
            using var f = WhisperFactory.FromPath(Path.Combine(AppContext.BaseDirectory, "large.bin"));
            WhisperProcessorBuilder Settings() => f.CreateBuilder().WithLanguage("zh").WithTranslate().WithThreads(6).WithNoContext().WithSingleSegment().WithTemperature(0).WithTemperatureInc(0).WithMaxTokensPerSegment(60).WithAudioContextSize(512);
            using var fast = Settings().Build();
            using var careful = Settings().WithBeamSearchSamplingStrategy(o => o.WithBeamSize(3)).Build();
            string backend = RuntimeOptions.LoadedLibrary.ToString();
            ShowLine("Preparing Large-v3...", backend, epoch);
            foreach (var warm in new[] { fast, careful }) { await foreach (var segment in warm.ProcessAsync(new float[25600])) { } }
            _ = Task.Run(context.Start);
            int num = 0, previousVoice = -1; string previousLine = null; float[] previousData = null;
            var capture = Task.Factory.StartNew(() => listenToPid(target.Id, Input), TaskCreationOptions.LongRunning);
            ShowLine(null, backend + " • waiting for Kick", epoch);
            BeginInvoke(() => caption.Text = "Listening to Firefox...");
            bool light = false; long prev = 0; bool next = false; int current = -1, gen = 0, lastEpoch = 0;
            while (!ended)
            {
                await Task.Delay(50);
                if (capture.IsCompleted) { Marshal.ThrowExceptionForHR(await capture); return; }
                if (target.HasExited) throw new Exception("Firefox closed. Reopen this overlay with Kick playing.");
                float[] data; int id, tail, cg; bool final;
                int k; float[] example;
                lock (samples) { k = learn; example = clip; learn = -1; clip = null; }
                if (k >= 0)
                {
                    bool ok = example.Length >= 44000 && example.Max(x => Math.Abs(x)) > .005 && voices.Learn(example, k);
                    if (ok) { current = -1; next = true; previousLine = null; contextGen++; }
                    BeginInvoke(() => { var key = k == 0 ? "A" : "B"; (k == 0 ? a : b).Text = ok ? key + " locked" : "Retry " + key; });
                }
                lock (samples)
                {
                    if (paused) continue;
                    id = epoch; cg = contextGen;
                    if (lastEpoch != id) { current = -1; next = false; previousLine = null; lastEpoch = id; }
                    if (gen != reset) { voices.Clear(); gen = reset; }
                    tail = silence;
                    int speech = samples.Count - silence;
                    final = (speech >= 8200 && silence >= 6400) || samples.Count >= 120000;
                    if (!final && (samples.Count < 17600 || speech < 7000 || received - prev < 12000 || silence > 6400)) continue;
                    prev = received; data = samples.ToArray();
                    if (final) { samples.Clear(); silence = 0; }
                }
                var timer = Stopwatch.StartNew();
                int end = Math.Max(0, data.Length - tail);
                var voice = voices.Match(data[Math.Max(0, end - 23200)..end], current);
                if (current >= 0 && voice >= 0 && current != voice && end > 26000)
                {
                    int cut = end - 16640; double lowest = double.MaxValue;
                    for (int i = Math.Max(0, end - 24640); i < end - 10880; i += 320)
                    {
                        double power = 0; for (int j = i; j < i + 960; j++) power += data[j] * data[j];
                        double score = (power + 0.0001) * (1 + Math.Abs(i - end + 16640) / 4200.0);
                        if (score < lowest) { cut = i; lowest = score; }
                    }
                    if (!final) lock (samples) { if (epoch == id && samples.Count >= cut) samples.RemoveRange(0, cut); }
                    if (enabled && previousLine != null && !next) context.Add(cg, num, previousVoice, previousLine, previousData);
                    previousLine = null;
                    data = data[cut..]; next = true;
                }
                if (voice >= 0) current = voice;
                long voiceMs = timer.ElapsedMilliseconds;
                float peak = data.Max(x => Math.Abs(x)); if (peak < .004) { if (final) current = -1; continue; }
                float scale = Math.Min(35, .88f / peak);
                for (int i = 0; i < data.Length; i++) data[i] *= scale;
                if (data.Length < 25600) Array.Resize(ref data, 25600);
                bool refine = final || (data.Length >= 48000 && !light);
                var p = refine ? careful : fast;
                var sw = Stopwatch.StartNew(); string line = "";
                await foreach (var s in p.ProcessAsync(data)) line += s.Text;
                light = sw.ElapsedMilliseconds > 665;
                line = Regex.Replace(line.Trim(), @"(.{5,}?)((?:\s*\1){2,})", "$1", RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100));
                if (line.Length > 0 && !Regex.IsMatch(line, @"^([\[(].*[\])]|[.?!\s]+)$"))
                {
                    if (next || num == 0) num++;
                    ShowLine(line, "Large-v3 " + (refine ? "detail" : "live") + " • " + backend + " • " + sw.ElapsedMilliseconds + " ms + voice " + voiceMs + " ms • " + (voice < 0 ? "?" : voice == 0 ? "A" : "B"), id, next, voice, num);
                    previousLine = line; previousVoice = voice; previousData = data;
                    if (final && enabled && epoch == id && contextGen == cg) context.Add(cg, num, voice, line, data);
                    next = false;
                }
                if (final) { next = true; current = -1; previousLine = null; }
            }
        }
        catch (Exception ex) { ShowLine(ex.GetBaseException().Message, "Error", epoch); }
    }
}

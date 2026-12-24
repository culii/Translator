using Whisper.net;
using Whisper.net.LibraryLoader;

using System.Diagnostics;
using System.Text.RegularExpressions;
class Live : Form
{
    readonly Button select = new() { Text = "Select application", ForeColor = Color.LightSkyBlue };
    readonly Button stop = new() { Text = "Stop", Enabled = false };
    readonly Button pause = new() { Text = "Pause", Enabled = false };
    CancellationTokenSource capture;
    volatile bool connected;
    string sourceName = "";
    string audioStatus = "";
    void StopSource(string message = "Select an application to translate its audio.")
    {
        lock(samples)
        {
            capture?.Cancel();
            capture = null;
            connected = false;
            paused = false;
            epoch++; contextGen++; reset++;
            samples.Clear(); silence = 0;
        }
        sourceName = audioStatus = "";
        pause.Text = "Pause";
        stop.Enabled = pause.Enabled = false;
        Indicators(0, -1);
        caption.Tag = history.Tag = null;
        history.Text = "";
        caption.ForeColor = Color.White;
        caption.Text = message;
        Text = "Translator • Select application";
    }

    void StartSource(AppSource app)
    {
        StopSource("Connecting to " + app.Name + "…");
        sourceName = app.Name + " (" + app.Pid + ")";
        Text = "Translator • " + sourceName;
        var session = new CancellationTokenSource();
        var token = session.Token;
        lock(samples) { capture = session; connected = true; }
        stop.Enabled = pause.Enabled = true;
        _ = Task.Run(() => {
            string message = app.Name + " closed. Select another application.";
            try {
                app.Listen(token, block => Input(block, session), status => {
                    if (ended || token.IsCancellationRequested) return;
                    BeginInvoke(() => {
                        if (capture != session) return;
                        audioStatus = status;
                        Text = "Translator • " + sourceName + " • " + status;
                        if (!paused && caption.Tag == null) caption.Text = status + " • " + app.Name;
                    });
                });
            }
            catch (Exception ex) { message = "Could not capture " + app.Name + ". " + ex.GetBaseException().Message; }
            if (!ended && IsHandleCreated) {
                try { BeginInvoke(() => {
                    if (capture == session) StopSource(message);
                    session.Dispose();
                }); } catch (InvalidOperationException) { session.Dispose(); }
            } else session.Dispose();
        });
    }
    Label caption = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Text = "Loading conversation model...", Font = new Font("Segoe UI", 17, FontStyle.Bold), AutoEllipsis = true };
    Label history = new() { Dock = DockStyle.Top, Height = 57, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.LightSteelBlue, Font = new Font("Segoe UI", 13), AutoEllipsis = true };
    List<float> samples = new();
    ContextEngine context = new();
    volatile string state = "loading";
    volatile bool enabled = true;
    volatile int contextGen;
    static readonly Color[] Colours = {
        Color.FromArgb(102,224,255), Color.FromArgb(255,202,102),
        Color.FromArgb(121,240,182), Color.FromArgb(203,169,255)
    };
    readonly Label[] dots = Enumerable.Range(0, VoiceBank.Limit).Select(i => new Label {
        AutoSize=false, TextAlign=ContentAlignment.MiddleCenter, Width=30, Height=24,
        Font=new Font("Segoe UI",10,FontStyle.Bold), Text=VoiceBank.Name(i), Margin=new Padding(1)
    }).ToArray();
    int known;
    void Indicators(int count, int active)
    {
        known = count;
        for (int i = 0; i < dots.Length; i++)
        {
            dots[i].ForeColor = i == active ? BackColor : i < count ? Colours[i] : Color.Gray;
            dots[i].BackColor = i == active ? Colours[i] : BackColor;
        }
    }
    record Subtitle(int Line, int Revision, int Speaker, string Words);
    static void PaintLine(Label label, Subtitle sub)
    {
        label.Tag = sub;
        label.ForeColor = sub.Speaker < 0 ? Color.White : Colours[sub.Speaker];
        label.Text = sub.Speaker < 0 ? sub.Words : VoiceBank.Name(sub.Speaker) + "   " + sub.Words;
    }
    void Verified(Voices.Result result)
    {
        if (ended || !IsHandleCreated) return;
        try {
            BeginInvoke(() => {
                var job = result.Input;
                if (ended || job.Epoch != epoch) return;
                foreach (var label in new[]{caption,history})
                {
                    if (label.Tag is not Subtitle sub) continue;
                    bool exact = sub.Line == job.Line && sub.Revision == job.Revision;
                    bool newlyKnown = sub.Line == result.Earlier && sub.Speaker < 0 && sub.Line != job.Line;
                    if (exact || newlyKnown) PaintLine(label, sub with { Speaker = result.Speaker });
                }
                Indicators(result.Count, (caption.Tag as Subtitle)?.Speaker ?? -1);
            });
        } catch (InvalidOperationException) { }
    }
    void Review(int generation, int num, string text, long ms)
    {
        if (ended || generation != contextGen || !enabled || text.Length == 0) return;
        BeginInvoke(() =>
        {
            if (generation != contextGen || !enabled) return;
            foreach (var label in new[]{caption,history})
                if (label.Tag is Subtitle sub && sub.Line == num)
                    PaintLine(label, sub with { Words = text + "  ✓" });
        });
    }
    volatile bool paused, ended;
    int epoch, silence, reset;
    long received;
    [STAThread] static void Main() { ApplicationConfiguration.Initialize(); if (Models.EnsureReady()) Application.Run(new Live()); }
    Live()
    {
        Text = "Translator • Mandarin to English"; BackColor = Color.FromArgb(16, 20, 27); ForeColor = Color.White; Opacity = .95; TopMost = true;
        var r = Screen.PrimaryScreen.WorkingArea;
        Bounds = new Rectangle(r.Left + r.Width / 7, r.Bottom - 295, r.Width * 5 / 7, 253);
        MinimumSize = new Size(540, 240);
        pause.Click += (_, _) => { lock (samples) { paused = !paused; caption.Tag = history.Tag = null; Indicators(known, -1); epoch++; contextGen++; samples.Clear(); silence = 0; pause.Text = paused ? "Resume" : "Pause"; history.Text = ""; caption.Text = paused ? "Paused" : "Listening..."; } };
        var panel = new TableLayoutPanel { Dock = DockStyle.Right, Width = 142, RowCount = 6, ColumnCount = 1 };
        for (int j = 0; j < 6; j++) panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / 6));
        var clear = new Button { Text = "Reset voices", Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat };
        clear.Click += (_, _) => { if (!connected) return; lock (samples) { epoch++; reset++; contextGen++; Indicators(0, -1); samples.Clear(); silence = 0; caption.Tag = history.Tag = null; history.Text = ""; caption.ForeColor = Color.White; caption.Text = paused ? "Paused" : "Learning voices..."; } };
        var bar = new FlowLayoutPanel { Dock=DockStyle.Fill, WrapContents=false, Padding=new Padding(2,1,0,0) };
        bar.Controls.AddRange(dots);
        panel.Controls.Add(bar);
        var toggle = new Button { Text = "Context on" };
        toggle.Click += (_, _) => { enabled = !enabled; contextGen++; toggle.Text = enabled ? "Context on" : "Context off"; };
        select.Click += (_, _) => {
            using var picker = new AppPicker();
            if (picker.ShowDialog(this) == DialogResult.OK && picker.Selected is AppSource app)
                StartSource(app);
        };
        stop.Click += (_, _) => StopSource();
        foreach (var btn in new[] { select, stop, pause, clear, toggle }) { btn.Dock = DockStyle.Fill; btn.FlatStyle = FlatStyle.Flat; btn.Margin = new Padding(1); panel.Controls.Add(btn); }
        context.Result = Review; context.State = x => state = x;
        var tips = new ToolTip();
        foreach (var dot in dots) tips.SetToolTip(dot, "Grey = learning, colour = known, filled = current caption");
        Controls.Add(caption); Controls.Add(history); Controls.Add(panel);
        FormClosing += (_, _) => { ended = true; capture?.Cancel(); context.Dispose(); };
        StopSource();
        Shown += (_, _) => Task.Run(Run);
    }
    void ShowLine(string line, string status, int id, bool next = false, int speaker = -1, int num = -1, int revision = 0)
    {
        if (!ended) BeginInvoke(() =>
        {
            if (id == epoch)
            {
                Text = "Translator • " + sourceName + " • " + audioStatus + " • " + status + " • Context " + (enabled ? state : "off");
                if (next && caption.Tag is Subtitle last) PaintLine(history, last);
                PaintLine(caption, new Subtitle(num, revision, speaker, line));
                Indicators(Math.Max(known, speaker + 1), speaker);
            }
        });
    }
    void Input(short[] b, CancellationTokenSource session)
    {
        int n = b.Length;
        lock (samples)
        {
            if (capture != session || paused || ended || !connected) return;
            double power = 0;
            foreach (short x in b) { float y = x / 32768f; power += y * y; samples.Add(y);  }

            if (power > n * .000004) { silence = 0; } else silence += n;
            if (silence >= samples.Count && samples.Count > 4800) { samples.RemoveRange(0, samples.Count - 4800); silence = 4800; }
            if (samples.Count > 160000) samples.RemoveRange(0, samples.Count - 160000);
            received += n;
        }

    }
    async Task Run()
    {
        try
        {
            using var voices = new Voices(Verified);
            using var f = WhisperFactory.FromPath(Models.PathFor("large.bin"));
            WhisperProcessorBuilder Settings() => f.CreateBuilder().WithLanguage("zh").WithTranslate().WithThreads(6).WithNoContext().WithSingleSegment().WithTemperature(0).WithTemperatureInc(0).WithMaxTokensPerSegment(60).WithAudioContextSize(512);
            using var fast = Settings().Build();
            using var careful = Settings().WithBeamSearchSamplingStrategy(o => o.WithBeamSize(3)).Build();
            string backend = RuntimeOptions.LoadedLibrary.ToString();

            foreach (var warm in new[] { fast, careful }) { await foreach (var segment in warm.ProcessAsync(new float[25600])) { } }
            _ = Task.Run(context.Start);
            int num = 0, revision = 0, previousVoice = -1; string previousLine = null; float[] previousData = null;
            bool light = false; long prev = 0; bool next = false; int current = -1, gen = 0, lastEpoch = 0;
            while (!ended)
            {
                await Task.Delay(50);
                float[] data; int id, tail, cg; bool final;
                long clock;
                lock (samples)
                {
                    if (lastEpoch != epoch || gen != reset) voices.BeginEpoch(epoch, gen != reset);
                    gen = reset;
                    id = epoch; cg = contextGen;
                    if (lastEpoch != id) { previousData = null; current = -1; next = false; previousLine = null; lastEpoch = id; }
                    if (paused || !connected) continue;
                    tail = silence; clock = received - tail;
                    int speech = samples.Count - silence;
                    final = (speech >= 8200 && silence >= 6400) || samples.Count >= 120000;
                    if (!final && (samples.Count < 17600 || speech < 7000 || received - prev < 12000 || silence > 6400)) continue;
                    prev = received; data = samples.ToArray();
                    if (final) { samples.Clear(); silence = 0; }
                }
                var timer = Stopwatch.StartNew();
                int end = Math.Max(0, data.Length - tail);
                var (voice, vector) = voices.Match(data[Math.Max(0, end - 23200)..end], current);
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
                    if (id == epoch && enabled && previousLine != null && !next) context.Add(cg, num, previousVoice, previousLine, previousData);
                    previousLine = null;
                    data = data[cut..]; end -= cut; next = true;
                }
                if (voice >= 0) current = voice;
                long voiceMs = timer.ElapsedMilliseconds;
                float[] checkAudio = data[Math.Max(0, end - 40000)..end];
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
                if (line.Length > 0 && !Regex.IsMatch(line, @"^([\[(](?:music|silence|applause|laughter|inaudible|noise)[\])]|[.?!\s]+)$", RegexOptions.IgnoreCase))
                {
                    if (next || num == 0) num++;
                    revision++;
                    ShowLine(line, "Large-v3 " + (refine ? "detail" : "live") + " • " + backend + " • " + sw.ElapsedMilliseconds + " ms + voice " + voiceMs + " ms", id, next, voice, num, revision);
                    if (epoch == id && vector != null)
                        voices.Submit(new(id, num, revision, voice, clock, vector, checkAudio));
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

using System.Threading.Channels;
using Whisper.net;
using Whisper.net.LibraryLoader;

using System.Diagnostics;
using System.Text.RegularExpressions;
partial class Live : Form
{
    CancellationTokenSource capture;
    volatile bool connected;
    string sourceName = "";
    string audioStatus = "";
    void StopSource(string message = "Choose a source to start translating.")
    {
        lock(samples)
        {
            capture?.Cancel();
            capture = null;
            connected = false;
            paused = false;
            epoch++; contextGen++; ambient = "";
            samples.Clear(); silence = 0;
        }
        sourceName = audioStatus = "";
        voices.BeginEpoch(epoch, true); known = 0;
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
        _ = Task.Run(async () => {
            string message = app.Name + " closed. Select another application.";
            try {
                using var front = new SpeechFront();
                using var scene = new Scene();
                var blocks = Channel.CreateBounded<(int id,short[] pcm)>(new BoundedChannelOptions(32) {
                    SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.DropOldest });
                var process = Task.Run(async () => {
                    int generation = -1;
                    try {
                        await foreach (var block in blocks.Reader.ReadAllAsync())
                        {
                            if (block.id != epoch || paused || token.IsCancellationRequested) continue;
                            if (generation != block.id) { front.Reset(); generation = block.id; }
                            scene.Feed(block.id, Array.ConvertAll(block.pcm, x => x / 32768f));
                            var reading = scene.Latest;
                            front.Feed(block.pcm, (frame,speech,strong) => Input(frame,speech,strong,block.id,reading));
                        }
                    } catch { session.Cancel(); throw; }
                });
                try {
                    app.Listen(token, block => {
                    if (!paused && !token.IsCancellationRequested) blocks.Writer.TryWrite((epoch,block));
                }, status => {
                    if (ended || token.IsCancellationRequested) return;
                    BeginInvoke(() => {
                        if (capture != session) return;
                        audioStatus = status;
                        Text = "Translator • " + sourceName + " • " + status;
                        if (!paused && caption.Tag == null) caption.Text = status + " • " + app.Name;
                    });
                });
                }
                finally { blocks.Writer.TryComplete(); await process; }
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
    sealed class Line { public string Text = ""; public Subtitle Tag; public Color ForeColor = Color.White; }
    readonly Line caption = new(), history = new();
    List<float> samples = new();
    ContextEngine context = new();
    volatile string timing = "Warming up";
    volatile int revisionMs;
    volatile string state = "loading";
    volatile bool english = Preference("English",0)!=0;
    volatile bool enabled = true;
    bool ContextOn => enabled && !english;
    void Language(bool transcribe)
    {
        if (english == transcribe) return;
        lock(samples)
        {
            english = transcribe; epoch++; contextGen++;
            voices.BeginEpoch(epoch,false);
            samples.Clear(); silence = voiced = revisionMs = 0; ambient = "";
            caption.Tag = history.Tag = null; history.Text = ""; caption.ForeColor = Color.White;
            caption.Text = !connected ? "Choose a source to start translating." : paused ? "Paused" : "Listening…";
        }
        Save("English",english?1:0);
    }
    volatile int contextGen;
    static readonly Color[] Colours = {
        Color.FromArgb(102,224,255), Color.FromArgb(255,202,102),
        Color.FromArgb(121,240,182), Color.FromArgb(203,169,255)
    };
    int known;
    record Subtitle(int Line, int Revision, int Speaker, string Words);
    static void PaintLine(Line label, Subtitle sub)
    {
        label.Tag = sub;
        label.ForeColor = sub.Speaker == -2 ? Color.LightSteelBlue : sub.Speaker < 0 ? Color.White : Colours[sub.Speaker];
        label.Text = sub.Speaker == -2 ? "Background   " + sub.Words : sub.Speaker < 0 ? sub.Words : VoiceBank.Name(sub.Speaker) + "   " + sub.Words;
    }
    void Review(int generation, int num, string text, long ms)
    {
        revisionMs = (int)ms;
        text = Subtitles.Dialogue(text);
        if (ended || generation != contextGen || !ContextOn || text.Length == 0) return;
        BeginInvoke(() =>
        {
            if (generation != contextGen || !ContextOn) return;
            foreach (var label in new[]{caption,history})
                if (label.Tag is Subtitle sub && sub.Line == num)
                    PaintLine(label, sub with { Words = text + "  ✓" });
        });
    }
    volatile bool paused, ended;
    volatile int epoch;
    int silence;
    long received;
    [STAThread] static void Main() { ApplicationConfiguration.Initialize(); if (Models.EnsureReady()) Application.Run(new Live()); }
    Live()
    {
        InitOverlay();
        context.Result = Review; context.State = x => state = x;
        FormClosing += (_, _) => { ended = true; capture?.Cancel(); context.Dispose(); voices.Dispose(); };
        StopSource();
        Shown += (_, _) => { _ = Task.Run(Run); _ = CheckUpdates(false); _ = RestoreSource(); };
    }
    void ShowLine(string line, string status, int id, bool next = false, int speaker = -1, int num = -1, int revision = 0)
    {
        if (!ended) BeginInvoke(() =>
        {
            if (id == epoch)
            {
                Text = "Translator • " + sourceName + " • " + audioStatus + " • " + status + " • Context " + (ContextOn ? state : "off");
                if (speaker == -2 && (!background || !backgroundAllowed)) return;
                if (next && caption.Tag is Subtitle last && last.Speaker != -2) PaintLine(history, last);
                if (speaker == -2) backgroundAt=Environment.TickCount64;
                PaintLine(caption, new Subtitle(num, revision, speaker, line));
                known = Math.Max(known, speaker + 1);
            }
        });
    }
    readonly Voices voices = new();
    volatile bool backgroundAllowed = true;
    volatile bool background;
    volatile string ambient = "";
    long lastSpeech, backgroundAt;
    long lastMain, lastCheck, lastVoiced, lastWeak;
    int voiced;
    readonly List<float> voiceWindow = new();
    int inputEpoch = -1;
    void Input(float[] frame, bool speech, bool strong, int id, Scene.Reading reading)
    {
        lock (samples)
        {
            if (id != epoch || paused || ended || !connected) return;
            if (inputEpoch != id)
            {
                lastMain = received; lastCheck = received; lastVoiced = lastWeak = received-40000; inputEpoch = id;
                background = false; voiced = 0; voiceWindow.Clear();
            }
            received += frame.Length;
            string detected = reading?.Id == id && reading.Votes >= 2 ? reading.Label : "";
            // A familiar voice wins over the scene classifier, even over music.
            bool familiar = voices.Read(id,received,received - 32000)?.Speaker >= 0;
            bool main = speech && (familiar || (strong && detected == ""));
            if (main) lastMain = received;
            bool gap = !main && received - lastMain > 17600 && backgroundAllowed;
            bool distant = speech && gap;
            ambient = gap ? detected : "";
            if (main) Interlocked.Exchange(ref lastSpeech,Environment.TickCount64);
            if ((main && background) || (distant && !background))
            {
                samples.Clear(); silence = voiced = 0; background = distant;
            }
            bool use = main || distant;
            samples.AddRange(frame);
            if (use) { silence = 0; voiced += frame.Length; }
            else silence += frame.Length;
            if (speech) lastVoiced = received;
            if (speech && (!strong || detected != "")) lastWeak = received;
            voiceWindow.AddRange(frame);
            int keep = received - lastVoiced > 6400 ? 4608 : 40000;
            if (voiceWindow.Count > keep) voiceWindow.RemoveRange(0, voiceWindow.Count - keep);
            if (speech && voiceWindow.Count >= 11200 && received - lastCheck >= 6400)
            {
                voices.Submit(new(id, received, voiceWindow.ToArray(), received - lastWeak >= 9600));
                lastCheck = received;
            }
            if (silence > 6400 && voiced < 3072)
            {
                samples.RemoveRange(0, samples.Count - 5120); silence = 5120; voiced = 0;
            }
            if (samples.Count > 144000) samples.RemoveRange(0, samples.Count - 144000);
        }
    }

    async Task Run()
    {
        try
        {

            using var f = WhisperFactory.FromPath(Models.PathFor("large.bin"));
            WhisperProcessorBuilder Settings(bool en=false) => (en ? f.CreateBuilder().WithLanguage("en") : f.CreateBuilder().WithLanguage("zh").WithTranslate()).WithThreads(6).WithNoContext().WithSingleSegment().WithTemperature(0).WithTemperatureInc(0).WithMaxTokensPerSegment(60).WithAudioContextSize(512);
            using var fast = Settings().Build();
            using var direct = Settings(true).Build();
            using var careful = Settings().WithBeamSearchSamplingStrategy(o => o.WithBeamSize(3)).Build();
            string backend = RuntimeOptions.LoadedLibrary.ToString();

            foreach (var warm in new[] { fast, careful }) { await foreach (var segment in warm.ProcessAsync(new float[25600])) { } }
            bool contextStarted = false;
            int num = 0, revision = 0, previousVoice = -1;
            bool light = false; long prev = 0; bool next = false; int current = -1, lastEpoch = 0;
            while (!ended)
            {
                if (!contextStarted && ContextOn) { contextStarted=true; _ = Task.Run(context.Start); }
                await Task.Delay(50);
                float[] data; int id, tail, cg; bool final, distant, en;
                long clock;
                lock (samples)
                {
                    id = epoch; cg = contextGen;
                    if (lastEpoch != id) { current = -1; next = false;  lastEpoch = id; }
                    if (paused || !connected) continue;
                    distant = background; en = english;
                    tail = silence; clock = received - tail;
                    int speech = voiced;
                    if (speech < 3072) continue;
                    final = silence >= 6400 || samples.Count >= 120000;
                    if (!final && (samples.Count < 14848 || speech < 5632 || received - prev < 10240 || silence > 6400)) continue;
                    prev = received; data = samples.ToArray();
                    if (final) { samples.Clear(); silence = voiced = 0; }
                }

                int end = Math.Max(0, data.Length - tail);
                long start = clock - end;
                var match = distant ? null : voices.Read(id,clock,start);
                int voice = distant ? -2 : match?.Speaker ?? -1;
                if (distant != (previousVoice == -2)) { current = -1; next = num > 0;  }
                if (current >= 0 && voice >= 0 && current != voice && end > 26000)
                {
                    int cut = end - 16640; double lowest = double.MaxValue;
                    for (int i = Math.Max(0, end - 24640); i < end - 10880; i += 320)
                    {
                        double power = 0; for (int j = i; j < i + 960; j++) power += data[j] * data[j];
                        double score = (power + 0.0001) * (1 + Math.Abs(i - end + 16640) / 4200.0);
                        if (score < lowest) { cut = i; lowest = score; }
                    }
                    if (!final) lock (samples) { if (epoch == id && !background && samples.Count >= cut) { samples.RemoveRange(0, cut); voiced = Math.Min(voiced, samples.Count); } }
                    start += cut;
                    data = data[cut..]; end -= cut; next = true;
                }
                if (voice >= 0) current = voice;
                float peak = data.Max(x => Math.Abs(x)); if (peak < .004) { if (final) current = -1; continue; }
                float scale = Math.Min(35, .88f / peak);
                for (int i = 0; i < data.Length; i++) data[i] *= scale;
                if (data.Length < 25600) Array.Resize(ref data, 25600);
                bool refine = !en && final && !distant && !light && end >= 24000;
                var p = en ? direct : refine ? careful : fast;
                var sw = Stopwatch.StartNew(); string line = "";
                await foreach (var s in p.ProcessAsync(data)) line += s.Text;
                timing = $"{backend}   ·   {(refine ? "Detail" : "Live")} {sw.ElapsedMilliseconds} ms";
                light = sw.ElapsedMilliseconds > 490;
                if (epoch != id || distant != background) continue;
                if (!distant) {
                    voice = voices.Read(id,clock,start)?.Speaker ?? voice;
                    if (voice >= 0) current = voice;
                }
                line = Subtitles.Dialogue(line);
                line = Regex.Replace(line.Trim(), @"(.{5,}?)((?:\s*\1){2,})", "$1", RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100));
                if (line.Length > 0)
                {
                    if (next || num == 0) num++;
                    revision++;
                    ShowLine(line, "Large-v3 " + (en ? "English" : refine ? "detail" : "live") + " • " + backend + " • " + sw.ElapsedMilliseconds + " ms", id, next, voice, num, revision);
                    previousVoice = voice;
                    if (final && !light && !distant && ContextOn && epoch == id && contextGen == cg) context.Add(cg, num, voice, line, data);
                    next = false;
                }
                if (final) { next = true; current = -1; }
            }
        }
        catch (Exception ex) { ShowLine(ex.GetBaseException().Message, "Error", epoch); }
    }
}

static class Subtitles
{
    // Strip stage directions from either pass while preserving dialogue about music.
    public static string Dialogue(string text)
    {
        var cleaned = Regex.Replace(text, @"[\[(（【]\s*(?:(?:soft|loud|upbeat|background|dramatic|instrumental|playing|sad)\s+)*(?:music|song|silence|applause|laughter|inaudible|noise|singing|音乐|音樂|背景音乐|掌声|笑声)(?:\s+(?:playing|plays|continues|fades|in the background))*[ .…!]*[\])）】]|[♫♪♬🎵🎶]+", "", RegexOptions.IgnoreCase).Trim();
        return Regex.IsMatch(cleaned, @"^(?:(?:background |soft |upbeat )?music(?: playing| plays)?|[.?!\s…-]+)[.!…]*$", RegexOptions.IgnoreCase) ? "" : cleaned;
    }
}

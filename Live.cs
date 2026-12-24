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
    void StopSource(string message = "Select a source for Mandarin or English speech.")
    {
        lock(samples)
        {
            capture?.Cancel();
            capture = null;
            connected = false;
            paused = false;
            epoch++; contextGen++; ambient = "";
            samples.Clear(); voiceWindow.Clear(); Array.Clear(original); silence = voiced = 0;
        }
        sourceName = audioStatus = "";
        voices.BeginEpoch(epoch, true); known = 0;
        caption.Tag = history.Tag = null;
        history.Text = "";
        caption.ForeColor = Color.White;
        caption.Text = message;
        Text = "Translator • Select source";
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
                            front.Feed(block.pcm, (frame,speech,strong,raw) => Input(frame,speech,strong,block.id,reading,raw));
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
    volatile bool enabled = true;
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
        label.Text = sub.Speaker == -3 ? "♪   " + sub.Words : sub.Speaker == -2 ? "Background   " + sub.Words : sub.Speaker < 0 ? sub.Words : VoiceBank.Name(sub.Speaker) + "   " + sub.Words;
    }
    void Review(int generation, int num, string text, long ms)
    {
        revisionMs = (int)ms;
        text = Subtitles.Dialogue(text);
        if (ended || generation != contextGen || !enabled || text.Length == 0) return;
        BeginInvoke(() =>
        {
            if (generation != contextGen || !enabled) return;
            foreach (var label in new[]{caption,history})
                if (label.Tag is Subtitle sub && sub.Line == num)
                    PaintLine(label, sub with { Words = text + "  ✓" });
            RefreshView();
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
        FormClosing += (_, _) => {
            lock (samples) {
                ended = true;
                if (audioReady.CurrentCount == 0) audioReady.Release();
            }
            capture?.Cancel(); context.Dispose(); voices.Dispose();
        };
        StopSource();
        Shown += (_, _) => { _ = Task.Run(Run); _ = CheckUpdates(false); _ = RestoreSource(); };
    }
    void ShowLine(string line, string status, int id, bool next = false, int speaker = -1, int num = -1, int revision = 0)
    {
        if (!ended) BeginInvoke(() =>
        {
            if (id == epoch)
            {
                Text = "Translator • " + sourceName + " • " + audioStatus + " • " + status + " • Context " + (enabled ? state : "off");
                if (speaker <= -2 && (!background || !backgroundAllowed || (speaker == -3) != singing)) return;
                if (next && caption.Tag is Subtitle last && last.Speaker >= -1) PaintLine(history, last);
                if (speaker <= -2) backgroundAt=Environment.TickCount64;
                PaintLine(caption, new Subtitle(num, revision, speaker, line));
                known = Math.Max(known, speaker + 1);
                RefreshView();
            }
        });
    }
    readonly Voices voices = new();
    volatile bool backgroundAllowed = true;
    volatile bool background, singing;
    volatile string ambient = "";
    long lastSpeech, backgroundAt;
    long sessionStart, lastMain, lastCheck, lastVoiced, lastWeak;
    int voiced;
    readonly List<float> voiceWindow = new();
    // One wakeup is enough. When inference is busy the next pass reads the newest audio.
    readonly SemaphoreSlim audioReady = new(0, 1);
    // One bounded ring for a second listening pass. No originals are saved.
    readonly float[] original = new float[144000];
    int inputEpoch = -1;
    // Decode at a short pause, but keep the audio until the pause is confirmed.
    const int PreviewPause = 3584, ConfirmPause = 8192;
    long previewEnd = -1, confirmedEnd = -1;
    void Input(float[] frame, bool speech, bool strong, int id, Scene.Reading reading, float[] raw)
    {
        lock (samples)
        {
            if (id != epoch || paused || ended || !connected) return;
            if (inputEpoch != id)
            {
                sessionStart = lastMain = received; lastCheck = received; lastVoiced = lastWeak = received-40000; inputEpoch = id;
                background = singing = false; voiced = 0; previewEnd = confirmedEnd = -1; voiceWindow.Clear();
            }
            int offset = (int)(received % original.Length);
            int first = Math.Min(raw.Length,original.Length-offset);
            Array.Copy(raw,0,original,offset,first);
            Array.Copy(raw,first,original,0,raw.Length-first);
            received += frame.Length;
            string detected = reading?.Id == id && reading.Votes >= 2 ? reading.Label : "";
            // A familiar voice wins over the scene classifier, even over music.
            bool familiar = voices.Read(id,received,received - 32000)?.Speaker >= 0;
            bool main = speech && (familiar || (strong && detected == ""));
            if (main) lastMain = received;
            bool gap = !main && received - lastMain > 17600 && backgroundAllowed;
            bool song = gap && (detected == "Singing" ||
                (detected == "Music" && (speech || reading.Vocals)));
            bool distant = (speech && gap) || song;
            ambient = gap ? detected : "";
            if (main) Interlocked.Exchange(ref lastSpeech,Environment.TickCount64);
            if ((main && background) || (distant && (!background || song != singing)))
            {
                samples.Clear(); silence = voiced = 0; background = distant; singing = song;
                previewEnd = -1;
                if (song)
                {
                    // Recover the start of a vocal phrase while the classifier was voting.
                    long begin = Math.Max(Math.Max(lastMain, sessionStart),received - 25600);
                    int prior = (int)(received - raw.Length - begin);
                    if (prior > 0) { samples.AddRange(OriginalWindow(begin,prior)); voiced = prior; }
                }
            }
            bool use = main || distant;
            samples.AddRange(singing ? raw : frame);
            if (use) { silence = 0; voiced += frame.Length; previewEnd = -1; }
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
            bool confirmed = silence >= ConfirmPause && previewEnd == received - silence;
            if (confirmed)
            {
                confirmedEnd = previewEnd;
                previewEnd = -1;
                voiced = 0;
            }
            if (silence > 6400 && voiced < 3072)
            {
                samples.RemoveRange(0, samples.Count - 5120); silence = 5120; voiced = 0;
            }
            if (samples.Count > 144000) samples.RemoveRange(0, samples.Count - 144000);
            if ((voiced >= 3072 || confirmed) && audioReady.CurrentCount == 0) audioReady.Release();
        }
    }

    float[] OriginalWindow(long start, int length)
    {
        lock (samples)
        {
            if (start < received-original.Length || start + length > received) return null;
            var window = new float[length];
            int offset = (int)(start % original.Length);
            int first = Math.Min(length,original.Length-offset);
            Array.Copy(original,offset,window,0,first);
            Array.Copy(original,0,window,first,length-first);
            return window;
        }
    }
    async Task Run()
    {
        try
        {

            using var f = WhisperFactory.FromPath(Models.PathFor("large.bin"));
            WhisperProcessorBuilder Settings(string language=null, int tokens=60)
            {
                var builder = f.CreateBuilder().WithThreads(6).WithNoContext().WithSingleSegment()
                    .WithTemperature(0).WithTemperatureInc(0).WithMaxTokensPerSegment(tokens).WithAudioContextSize(512);
                return language == null ? builder.WithLanguageDetection().WithTranslate()
                    : language == "en" ? builder.WithLanguage("en") : builder.WithLanguage("zh").WithTranslate();
            }
            using var opening = Settings(tokens:10).Build();
            using var mandarin = Settings("zh").Build();
            using var english = Settings("en").Build();
            using var fast = Settings().Build();
            using var careful = Settings().WithBeamSearchSamplingStrategy(o => o.WithBeamSize(3)).Build();
            string backend = RuntimeOptions.LoadedLibrary.ToString();

            await foreach (var segment in opening.ProcessAsync(new float[25600])) { }
            bool contextStarted = false;
            int num = 0, revision = 0, previousVoice = -1;
            bool light = false; long prev = 0; bool next = false; int current = -1, lastEpoch = 0;
            string lastLanguage = "";
            int confirmations = 0;
            long detectedAt = 0;
            long pending = -1;
            while (!ended)
            {
                if (!contextStarted && enabled) { contextStarted=true; _ = Task.Run(context.Start); }
                await audioReady.WaitAsync();
                if (ended) break;
                float[] data; int id, tail, cg; bool final, distant, preview, lyrics;
                long clock;
                lock (samples)
                {
                    id = epoch; cg = contextGen;
                    if (lastEpoch != id) { current = -1; next = false; lastEpoch = id; confirmations = 0; prev = 0; }
                    if (paused || !connected) continue;
                    if (pending >= 0 && confirmedEnd == pending)
                    {
                        next = true; current = -1; confirmations = 0; pending = -1;
                    }
                    distant = background; lyrics = singing;
                    tail = silence; clock = received - tail;
                    int speech = voiced;
                    if (speech < 3072) continue;
                    if (previewEnd == clock) continue;
                    int limit = lyrics ? 80000 : 120000;
                    final = silence >= PreviewPause || samples.Count >= limit;
                    preview = final && silence < ConfirmPause && samples.Count < limit;
                    if (!final && (samples.Count < (lyrics ? 24000 : 12288) || speech < 5632 || received - prev < (distant ? 10240 : 6656) || silence != 0)) continue;
                    prev = received; data = samples.ToArray();
                    if (preview) pending = previewEnd = clock;
                    else if (final) { samples.Clear(); silence = voiced = 0; }
                }

                int end = Math.Max(0, data.Length - tail);
                long start = clock - end;
                var match = distant ? null : voices.Read(id,clock,start);
                int voice = lyrics ? -3 : distant ? -2 : match?.Speaker ?? -1;
                if (distant != (previousVoice <= -2) || lyrics != (previousVoice == -3)) { current = -1; next = num > 0;  }
                if (current >= 0 && voice >= 0 && current != voice) confirmations = 0;
                if (current >= 0 && voice >= 0 && current != voice && end > 26000)
                {
                    int cut = end - 16640; double lowest = double.MaxValue;
                    for (int i = Math.Max(0, end - 24640); i < end - 10880; i += 320)
                    {
                        double power = 0; for (int j = i; j < i + 960; j++) power += data[j] * data[j];
                        double score = (power + 0.0001) * (1 + Math.Abs(i - end + 16640) / 4200.0);
                        if (score < lowest) { cut = i; lowest = score; }
                    }
                    if (!final || preview) lock (samples) { if (epoch == id && !background && samples.Count >= cut) { samples.RemoveRange(0, cut); voiced = Math.Min(voiced, samples.Count); } }
                    start += cut;
                    data = data[cut..]; end -= cut; next = true;
                }
                if (voice >= 0) current = voice;
                float peak = data.Max(x => Math.Abs(x)); if (peak < .004) { if (final) current = -1; continue; }
                float scale = Math.Min(35, .88f / peak);
                for (int i = 0; i < data.Length; i++) data[i] *= scale;
                if (data.Length < 25600) Array.Resize(ref data, 25600);
                bool refine = final && !distant && !light && end >= 24000;
                // Always detect on new turns and finals. Reuse two agreeing detections
                // for one intermediate pass at most, never across a speaker change.
                if (next || distant) confirmations = 0;
                bool reuse = !final && confirmations >= 2 && clock - detectedAt <= 11200;
                var p = refine ? careful : reuse ? (lastLanguage == "en" ? english : mandarin)
                    : !final && end <= 15872 ? opening : fast;
                var sw = Stopwatch.StartNew(); string line = "";
                string language = "";
                await foreach (var s in p.ProcessAsync(data))
                {
                    if (!Subtitles.Supported(s.Language) || (lyrics && s.NoSpeechProbability > .75f)) continue;
                    language = s.Language;
                    line += s.Text;
                }
                bool en = language == "en";
                timing = $"{(lyrics ? "Vocals  " : "")}{backend}   {language.ToUpperInvariant()}   ·   {(refine ? "Detail" : "Live")} {sw.ElapsedMilliseconds} ms";
                light = sw.ElapsedMilliseconds > 490;
                if (epoch != id || distant != background || lyrics != singing) continue;
                if (preview)
                {
                    lock (samples) final = confirmedEnd == clock;
                }
                if (!reuse)
                {
                    confirmations = language == "" || final ? 0 : language == lastLanguage ? confirmations + 1 : 1;
                    lastLanguage = language;
                    detectedAt = clock;
                }
                if (!distant) {
                    int verified = voices.Read(id,clock,start)?.Speaker ?? voice;
                    if (verified >= 0 && verified != current) confirmations = 0;
                    voice = verified;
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
                    if (language == "zh" && final && (!distant || lyrics) && enabled && epoch == id && contextGen == cg)
                        context.Add(cg, num, voice, line, data, lyrics || light ? null : OriginalWindow(start,end+tail), !light);
                    next = false;
                }
                if (final) { next = true; current = -1; pending = -1; }
            }
        }
        catch (Exception ex) { ShowLine(ex.GetBaseException().Message, "Error", epoch); }
    }
}

static class Subtitles
{
    public static bool Supported(string language) => language is "en" or "zh";
    // Strip stage directions from either pass while preserving dialogue about music.
    public static string Dialogue(string text)
    {
        var cleaned = Regex.Replace(text, @"[\[(（【]\s*(?:(?:soft|loud|upbeat|background|dramatic|instrumental|playing|sad)\s+)*(?:music|song|silence|applause|laughter|inaudible|noise|singing|音乐|音樂|背景音乐|掌声|笑声)(?:\s+(?:playing|plays|continues|fades|in the background))*[ .…!]*[\])）】]|[♫♪♬🎵🎶]+", "", RegexOptions.IgnoreCase).Trim();
        return Regex.IsMatch(cleaned, @"^(?:(?:background |soft |upbeat )?music(?: playing| plays)?|[.?!\s…-]+)[.!…]*$", RegexOptions.IgnoreCase) ? "" : cleaned;
    }
}

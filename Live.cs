using System.Threading.Channels;
using Whisper.net;
using Whisper.net.LibraryLoader;

using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
partial class Live : Form
{
    enum InputMode { Auto = 0, Mandarin = 1, English = 2 }
    static InputMode SavedMode() => Preference("InputLanguage",0) switch {
        1 => InputMode.Mandarin, 2 => InputMode.English, _ => InputMode.Auto
    };
    volatile InputMode mode = SavedMode();
    bool ContextActive => enabled && mode != InputMode.English;
    string ContextStatus => mode == InputMode.English ? "unused" : enabled ? state : "off";

    // Start a new recognition epoch without replacing the capture session. The
    // audio consumer resets its front end and skips queued blocks from older epochs.
    void ResetRecognition(bool clearVoices)
    {
        epoch++; contextGen++;
        samples.Clear(); voiceWindow.Clear(); Array.Clear(original);
        silence = voiced = 0; ambient = notice = timing = "";
        background = singing = false;
        previewEnd = confirmedEnd = -1;
        revisionMs = 0;
        voices.BeginEpoch(epoch,clearVoices);
        if (clearVoices) known = 0;
        caption.Tag = history.Tag = null;
        history.Text = ""; caption.ForeColor = Color.White;
    }
    void SetMode(InputMode selected)
    {
        lock (samples)
        {
            if (mode == selected) return;
            mode = selected;
            if (connected) {
                ResetRecognition(false);
                caption.Text = paused ? "Paused" : "Listening…";
                Text = $"Translator • {sourceName} • {mode}";
            }
            if (audioReady.CurrentCount == 0) audioReady.Release();
        }
        Save("InputLanguage",(int)selected);
        RefreshView();
    }
    void ToggleContext()
    {
        lock (samples)
        {
            enabled = !enabled;
            contextGen++; revisionMs = 0;
            if (audioReady.CurrentCount == 0) audioReady.Release();
        }
        Save("MandarinContext",enabled ? 1 : 0);
    }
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
            ResetRecognition(true);
        }
        sourceName = audioStatus = "";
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
                    void Send(float[] frame,bool speech,bool strong,float[] raw,bool rawSpeech) =>
                        Input(frame,speech,strong,generation,scene.Latest,raw,rawSpeech);
                    Action<float[],bool,bool,float[],bool> send = Send;
                    try {
                        await foreach (var block in blocks.Reader.ReadAllAsync())
                        {
                            if (block.id != epoch || paused || token.IsCancellationRequested) continue;
                            if (generation != block.id) { front.Reset(); generation = block.id; }
                            var pcm = Array.ConvertAll(block.pcm, x => x / 32768f);
                            scene.Feed(block.id,pcm);
                            front.Feed(pcm,backgroundAllowed,send);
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
    volatile string timing = "", backend = "Warming up";
    volatile int revisionMs;
    volatile string state = "loading";
    volatile bool enabled = Preference("MandarinContext",1) != 0;
    volatile int contextGen;
    static readonly Color[] Colours = {
        Color.FromArgb(102,224,255), Color.FromArgb(255,202,102),
        Color.FromArgb(121,240,182), Color.FromArgb(203,169,255)
    };
    int known;
    record Subtitle(int Line, int Revision, int Speaker, string Words);
    static void PaintLine(Line label, Subtitle sub)
    {
        if (!Subtitles.Displayable(sub.Words)) return;
        label.Tag = sub;
        label.ForeColor = sub.Speaker == -2 ? Color.LightSteelBlue : sub.Speaker < 0 ? Color.White : Colours[sub.Speaker];
        label.Text = sub.Speaker == -3 ? "♪   " + sub.Words : sub.Speaker == -2 ? "Background   " + sub.Words : sub.Speaker < 0 ? sub.Words : VoiceBank.Name(sub.Speaker) + "   " + sub.Words;
    }
    void Review(int generation, int num, string text, long ms)
    {
        if (ended || generation != contextGen || !ContextActive) return;
        text = Subtitles.Dialogue(text);
        BeginInvoke(() =>
        {
            if (ended || generation != contextGen || !ContextActive) return;
            revisionMs = (int)ms;
            if (!Subtitles.Displayable(text)) return;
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
        context.IsCurrent = generation => !ended && ContextActive && generation == contextGen;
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
    void ShowLine(string line, string status, int id, bool next = false, int speaker = -1, int num = -1, int revision = 0,
        long recoveryEnd = long.MaxValue)
    {
        if (!ended && Subtitles.Displayable(line)) BeginInvoke(() =>
        {
            if (!ended && id == epoch && Interlocked.Read(ref lastUtterance) <= recoveryEnd)
            {
                Text = "Translator • " + sourceName + " • " + audioStatus + " • " + status + " • Context " + ContextStatus;
                if (speaker <= -2 && (!background || !backgroundAllowed || (speaker == -3) != singing)) return;
                if (next && caption.Tag is Subtitle last && last.Speaker >= -1) PaintLine(history, last);
                if (speaker <= -2) backgroundAt=Environment.TickCount64;
                if (speaker == -1 && !next && caption.Tag is Subtitle same &&
                    same.Line == num && same.Speaker >= 0) speaker = same.Speaker;
                PaintLine(caption, new Subtitle(num, revision, speaker, line));
                known = Math.Max(known, speaker + 1);
                RefreshView();
            }
        });
    }
    // Caption text is available before enrollment. Keep the last draft on screen while the
    // voice worker finishes, and only change the matching caption after validation.
    long lastSynthetic = -1, noticeEnd;
    string notice = "";
    void FinishTurn(int id,long start,long end,int line,bool human,bool device,string message)
    {
        int who = voices.Finish(id,start,end,human,device);
        if (ended || epoch != id || (who < 0 && message.Length == 0)) return;
        BeginInvoke(() => {
            if (ended || epoch != id) return;
            if (who >= 0)
            {
                known = Math.Max(known,who+1);
                foreach (var label in new[]{caption,history})
                    if (label.Tag is Subtitle sub && sub.Line == line && sub.Speaker == -1)
                        PaintLine(label,sub with { Speaker=who });
            }
            if (Subtitles.Displayable(message) && backgroundAllowed && Interlocked.Read(ref lastMain) <= end)
            {
                notice = message;
                noticeEnd = end;
                backgroundAt = Environment.TickCount64;
            }
            RefreshView();
        });
    }
    // A failed new turn has no caption of its own. Keep its predecessor only as history.
    void RetirePrevious(int id, int previous)
    {
        if (ended) return;
        BeginInvoke(() => {
            if (ended || epoch != id || caption.Tag is not Subtitle last || last.Line != previous) return;
            if (last.Speaker >= -1) PaintLine(history,last);
            caption.Tag = null;
            caption.Text = "";
            RefreshView();
        });
    }
    void Withdraw(int id,int number)
    {
        if (ended) return;
        BeginInvoke(() => {
            if (epoch != id || caption.Tag?.Line != number) return;
            if (history.Tag is Subtitle previous) PaintLine(caption,previous);
            else { caption.Text = ""; caption.Tag = null; }
            history.Tag=null; history.Text="";
            RefreshView();
        });
    }
    readonly Voices voices = new();
    volatile bool backgroundAllowed = true;
    volatile bool background, singing;
    volatile string ambient = "";
    long lastSpeech, backgroundAt, lastUtterance;
    long sessionStart, lastMain, lastCheck, lastVoiced, lastWeak;
    int voiced;
    readonly VoiceWindow voiceWindow = new();
    readonly GapTracker gaps = new();
    long nextDecode;
    // One wakeup is enough. When inference is busy the next pass reads the newest audio.
    readonly SemaphoreSlim audioReady = new(0, 1);
    // One bounded ring for a second listening pass. No originals are saved.
    readonly float[] original = new float[144000];
    int inputEpoch = -1;
    // Decode at a short pause, but keep the audio until the pause is confirmed.
    const int PreviewPause = 3584, ConfirmPause = 8192;
    long previewEnd = -1, confirmedEnd = -1;
    int DecodeLimit => singing ? 80000 : 120000;
    bool ReadyToDecode() => voiced >= 3072 && previewEnd < 0 &&
        (silence >= PreviewPause || samples.Count >= DecodeLimit ||
         silence == 0 && voiced >= 5632 && samples.Count >= (singing ? 24000 : 12288) && received >= nextDecode);

    void Input(float[] frame, bool speech, bool strong, int id, Scene.Reading reading, float[] raw, bool rawSpeech)
    {
        lock (samples)
        {
            if (id != epoch || paused || ended || !connected) return;
            if (inputEpoch != id)
            {
                sessionStart = lastMain = received; lastCheck = received; lastVoiced = lastWeak = received-40000; inputEpoch = id;
                lastSynthetic = -1; gaps.Clear(); nextDecode = 0;
                background = singing = false; voiced = 0; previewEnd = confirmedEnd = -1; voiceWindow.Clear();
            }
            int offset = (int)(received % original.Length);
            int first = Math.Min(raw.Length,original.Length-offset);
            Array.Copy(raw,0,original,offset,first);
            Array.Copy(raw,first,original,0,raw.Length-first);
            received += frame.Length;
            if (reading?.Id != id) reading = null;
            string detected = reading?.Votes >= 2 ? reading.Label : "";
            // A familiar voice wins over the scene classifier, even over music.
            bool familiar = speech && (!strong || detected != "") &&
                voices.Speaker(id,received,Math.Max(sessionStart,received-32000)) >= 0;
            bool main = GapTracker.IsDialogue(speech,strong,familiar,detected,reading?.Dialogue ?? 0);
            if (reading?.Id == id && reading.Synthetic) Interlocked.Exchange(ref lastSynthetic,received);
            if (main)
            {
                Interlocked.Exchange(ref lastMain,received);
                Interlocked.Exchange(ref lastSpeech,Environment.TickCount64);
            }
            bool allowed = backgroundAllowed;
            bool weak = !main && allowed && (speech || rawSpeech);
            bool gap = allowed && received-lastMain >= GapTracker.Delay;
            bool song = gap && (detected == "Singing" ||
                (detected == "Music" && (reading.Vocals || speech)));
            // Keep a pending foreground final intact even if recognition falls behind.
            bool waiting = !background && voiced >= 3072;
            bool candidate = gaps.Track(received,lastMain,frame.Length,allowed,weak,waiting);
            bool distant = gap && !waiting && (song || weak || (!background && candidate));
            ambient = gap ? detected : "";
            if ((main && background) || (distant && (!background || song != singing)))
            {
                bool returning = main && background;
                nextDecode = 0;
                samples.Clear(); silence = voiced = 0; background = distant; singing = song;
                previewEnd = -1;
                if (returning)
                {
                    // Restore the onset from clean audio, before the VAD opened.
                    samples.AddRange(voiceWindow.Tail(familiar && !strong ? 19200 : 4608));
                }
                else
                {
                    long onset = song ? received-25600 : gaps.Start-4608;
                    long begin = Math.Max(Math.Max(lastMain,sessionStart),Math.Max(received-32000,onset));
                    int prior = (int)(received-raw.Length-begin);
                    if (prior > 0) {
                        samples.AddRange(OriginalWindow(begin,prior));
                        voiced = song ? prior : Math.Min(prior,gaps.Samples-(weak ? frame.Length : 0));
                        if (!weak && !song) silence = (int)(received-raw.Length-gaps.End);
                    }
                }
                gaps.Clear();
            }
            bool use = main || (distant && (weak || song));
            samples.AddRange(background ? raw : frame);
            if (use) {
                Interlocked.Exchange(ref lastUtterance,received);
                silence = 0; voiced += frame.Length; previewEnd = -1;
            }
            else silence += frame.Length;
            if (speech) lastVoiced = received;
            if (speech && !main) lastWeak = received;
            voiceWindow.Push(frame,received - lastVoiced > 6400 ? 4608 : 40000);
            if (speech && voiceWindow.Count >= 11200 && received - lastCheck >= 6400)
            {
                voices.Submit(new(id, received, voiceWindow.Tail(), received - lastWeak >= 9600));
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
            if ((ReadyToDecode() || confirmed) && audioReady.CurrentCount == 0) audioReady.Release();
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

    // Use the already loaded Mandarin translator, serially with the main decode.
    // One attempt per confirmed turn, independent of the optional context server.
    static async Task<string> Recover(WhisperProcessor mandarin, float[] data, bool distant, bool lyrics)
    {
        const int budgetMs = 900;
        using var timeout = new CancellationTokenSource(budgetMs);
        var watch = Stopwatch.StartNew();
        try
        {
            string translated = "";
            await foreach (var s in mandarin.ProcessAsync(data, timeout.Token))
            {
                if (distant && s.NoSpeechProbability > (lyrics ? .75f : .60f)) continue;
                translated += s.Text;
            }
            if (timeout.IsCancellationRequested || watch.ElapsedMilliseconds >= budgetMs) return "";
            var result = Subtitles.Clean(translated);
            return Subtitles.Displayable(result) ? result : "";
        }
        catch (Exception) { return ""; } // A failed retry must not stop recognition.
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
            // Lightweight processor settings share one factory and one serial worker.
            WhisperProcessor Detail(string language = null) =>
                Settings(language).WithBeamSearchSamplingStrategy(o => o.WithBeamSize(3)).Build();
            using var opening = Settings(tokens:10).Build();
            using var mandarin = Settings("zh").Build();
            using var english = Settings("en").Build();
            using var fast = Settings().Build();
            using var careful = Detail();
            using var zhOpening = Settings("zh",10).Build();
            using var enOpening = Settings("en",10).Build();
            using var zhDetail = Detail("zh");
            using var enDetail = Detail("en");
            backend = RuntimeOptions.LoadedLibrary.ToString();

            var warmup = mode switch { InputMode.English => enOpening, InputMode.Mandarin => zhOpening, _ => opening };
            await foreach (var segment in warmup.ProcessAsync(new float[25600])) { }
            bool contextStarted = false;
            int num = 0, revision = 0, previousVoice = -1;
            bool light = false, next = false; int current = -1, lastEpoch = 0;
            string lastLanguage = "";
            int confirmations = 0;
            long detectedAt = 0;
            long pending = -1;
            Func<Task> delayedFinish = null;
            bool turnHadPrompt = false, turnHadHuman = false;
            var lastMode = mode;
            while (!ended)
            {
                // Keep an already started context worker warm and idle across switches.
                if (!contextStarted && ContextActive) { contextStarted=true; _ = Task.Run(context.Start); }
                await audioReady.WaitAsync();
                if (ended) break;
                // Confirmation can arrive on either side of the preview result. Never
                // wait on inference with the capture lock held, or finish a resumed turn.
                bool confirmed;
                lock (samples) confirmed = lastEpoch == epoch && pending >= 0 && confirmedEnd == pending;
                if (confirmed)
                {
                    if (delayedFinish != null) await delayedFinish();
                    delayedFinish = null; turnHadPrompt = turnHadHuman = false;
                    next = true; current = -1; confirmations = 0; pending = -1;
                }
                float[] data; int id, tail, cg; bool final, distant, preview, lyrics;
                InputMode selected;
                long clock;
                lock (samples)
                {
                    id = epoch; cg = contextGen; selected = mode;
                    if (lastEpoch != id) {
                        if (lastMode != selected) light = false;
                        lastMode = selected;
                        lastLanguage = ""; detectedAt = 0;
                        current = previousVoice = -1; next = num > 0; lastEpoch = id; confirmations = 0;
                        pending = -1; delayedFinish = null; turnHadHuman = turnHadPrompt = false;
                    }
                    if (paused || !connected) continue;
                    distant = background; lyrics = singing;
                    tail = silence; clock = received - tail;
                    if (!ReadyToDecode()) continue;
                    if (pending >= 0 && pending != clock) { delayedFinish = null; pending = -1; }
                    int limit = DecodeLimit;
                    final = silence >= PreviewPause || samples.Count >= limit;
                    preview = final && silence < ConfirmPause && samples.Count < limit;
                    nextDecode = received + (distant ? 10240 : 6656);
                    data = samples.ToArray();
                    if (preview) pending = previewEnd = clock;
                    else if (final) { samples.Clear(); silence = voiced = 0; }
                }

                int end = Math.Max(0, data.Length - tail);
                long start = clock - end;
                int voice = lyrics ? -3 : distant ? -2 : voices.Speaker(id,clock,start);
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
                    voices.Finish(id,start,start+cut,false);
                    turnHadHuman = turnHadPrompt = false;
                    start += cut;
                    data = data[cut..]; end -= cut; next = true;
                }
                if (voice >= 0) current = voice;
                float peak = 0;
                foreach (float sample in data) peak = Math.Max(peak,Math.Abs(sample));
                if (peak < .001) { if (final) current = -1; continue; }
                float scale = Math.Min(35, .88f / peak);
                for (int i = 0; i < data.Length; i++) data[i] *= scale;
                if (data.Length < 25600) Array.Resize(ref data, 25600);
                bool refine = final && !distant && !light && end >= 24000;
                // Always detect on new turns and finals. Reuse two agreeing detections
                // for one intermediate pass at most, never across a speaker change.
                if (next || distant) confirmations = 0;
                bool reuse = selected == InputMode.Auto && !final && confirmations >= 2 && clock - detectedAt <= 11200;
                bool early = !final && end <= 15872;
                var p = selected switch {
                    InputMode.Mandarin => refine ? zhDetail : early ? zhOpening : mandarin,
                    InputMode.English => refine ? enDetail : early ? enOpening : english,
                    _ => refine ? careful : reuse ? (lastLanguage == "en" ? english : mandarin)
                        : early ? opening : fast
                };
                var sw = Stopwatch.StartNew(); string line = "";
                string language = "";
                await foreach (var s in p.ProcessAsync(data))
                {
                    if (!Subtitles.Supported(s.Language) || (distant && s.NoSpeechProbability > (lyrics ? .75f : .60f))) continue;
                    language = s.Language;
                    line += s.Text;
                }
                long processingMs = sw.ElapsedMilliseconds;
                string route = selected switch {
                    InputMode.Mandarin => "Forced ZH · Translate",
                    InputMode.English => "Forced EN · Transcribe",
                    _ => $"Auto{(reuse ? " cached" : "")} " + (language switch {
                        "en" => "EN · Transcribe", "zh" => "ZH · Translate", _ => "—"
                    })
                };
                string status = $"{route} · {(lyrics ? "Vocals " : refine ? "Detail " : "")}{processingMs} ms";
                lock (samples) {
                    if (epoch != id) continue;
                    timing = status;
                    light = processingMs > 490;
                }
                if (distant && (!backgroundAllowed || !background || lyrics != singing ||
                    Interlocked.Read(ref lastMain) > clock)) continue;
                if (preview)
                {
                    lock (samples) final = confirmedEnd == clock;
                }
                if (selected == InputMode.Auto && !reuse)
                {
                    confirmations = language == "" || final ? 0 : language == lastLanguage ? confirmations + 1 : 1;
                    lastLanguage = language;
                    detectedAt = clock;
                }
                if (!distant) {
                    int verified = voices.Speaker(id,clock,start);
                    if (verified >= 0 && verified != current) confirmations = 0;
                    voice = verified;
                    if (voice >= 0 && current < 0) current = voice;
                }
                line = Subtitles.Clean(line);
                bool synthetic = !lyrics && (voices.Device(id,start,clock) ||
                    (voice < 0 && Interlocked.Read(ref lastSynthetic) > start + 4800));
                var decision = lyrics ? new DevicePrompts.Decision(line,"",false)
                    : DevicePrompts.Check(line,synthetic,voice >= 0,final || preview);
                bool prompt = decision.Notice.Length > 0;
                if (prompt) { confirmations = 0; turnHadPrompt = true; }
                line = decision.Dialogue;
                bool device = prompt && line.Length == 0 && !lyrics;
                bool invalid = Subtitles.HasHan(device ? decision.Notice : line);
                int number = next ? 0 : num;
                if (device && !invalid && number > 0)
                {
                    Withdraw(id,number);
                    number = 0;
                    next = true;
                }
                void Display(string words, bool recovered)
                {
                    if (number == 0) number = ++num;
                    ShowLine(words, $"Large-v3 • {backend} • {status}",
                        id, next, voice, number, ++revision, recovered ? clock : long.MaxValue);
                    previousVoice = voice;
                    next = false;
                }
                if (Subtitles.Displayable(line)) Display(line,false);

                async Task Complete()
                {
                    if (ended || epoch != id) return;
                    bool allowNotice = device && DevicePrompts.AllowNotice(language,
                        !turnHadHuman && Interlocked.Read(ref lastMain) <= clock,backgroundAllowed);
                    string message = allowNotice && !invalid ? decision.Notice : "";
                    if (invalid)
                    {
                        if (number == 0 && !distant && !device) RetirePrevious(id,num);
                        bool Current() => !ended && epoch == id && Interlocked.Read(ref lastUtterance) <= clock
                            && (!distant || (backgroundAllowed && background && lyrics == singing));
                        if (selected != InputMode.English && language == "zh" && (!device || allowNotice) && Current())
                        {
                            string recovered = await Recover(mandarin,data,distant,lyrics);
                            if (Current() && recovered.Length > 0)
                            {
                                if (device) message = recovered;
                                else
                                {
                                    var check = lyrics ? new DevicePrompts.Decision(recovered,"",false)
                                        : DevicePrompts.Check(recovered,synthetic,voice >= 0,true);
                                    if (check.Dialogue.Length > 0) Display(check.Dialogue,true);
                                }
                            }
                        }
                    }
                    else if (number > 0 && line.Length > 0 && language == "zh" && !turnHadPrompt &&
                        (!distant || lyrics) && selected != InputMode.English)
                    {
                        lock (samples)
                            if (epoch == id && ContextActive && contextGen == cg)
                                context.Add(cg,number,voice,line,data,lyrics || light ? null : OriginalWindow(start,end+tail),!light);
                    }
                    bool human = !distant && !turnHadPrompt && !decision.Hold && line.Length > 0;
                    FinishTurn(id,start,clock,number,human,device,message);
                }
                if (final) await Complete();
                else if (preview) delayedFinish = Complete;
                if (!prompt && !distant && line.Length > 0 && voice >= 0) turnHadHuman = true;
                if (final) {
                    next = true; current = -1; pending = -1;
                    turnHadPrompt = turnHadHuman = false; delayedFinish = null;
                }
            }
        }
        catch (Exception ex) { ShowLine(ex.GetBaseException().Message, "Error", epoch); }
    }
}

static class Subtitles
{
    public static bool Supported(string language) => language is "en" or "zh";
    // Check whole Unicode scalars, including supplementary extensions and compatibility
    // ideographs. Never salvage a mixed sentence by deleting part of what was said.
    public static bool HasHan(string text)
    {
        foreach (var rune in text.EnumerateRunes())
            if (rune.Value is >= 0x2E80 and <= 0x2FDF or 0x3005 or 0x3007
                or >= 0x3021 and <= 0x3029 or >= 0x3038 and <= 0x303B
                or >= 0x31C0 and <= 0x31EF or >= 0x3220 and <= 0x3247 or >= 0x3280 and <= 0x32B0
                or >= 0x3400 and <= 0x4DBF or >= 0x4E00 and <= 0x9FFF
                or >= 0xF900 and <= 0xFAFF or >= 0x1F200 and <= 0x1F2FF
                or >= 0x20000 and <= 0x2FA1F or >= 0x30000 and <= 0x3FFFD)
                return true;
        return false;
    }
    public static bool Displayable(string text) => !string.IsNullOrWhiteSpace(text) && !HasHan(text);
    public static string Clean(string text) => Regex.Replace(Dialogue(text), @"(.{5,}?)((?:\s*\1){2,})",
        "$1", RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100));
    // Strip stage directions from either pass while preserving dialogue about music.
    public static string Dialogue(string text)
    {
        var cleaned = Regex.Replace(text, @"[\[(（【]\s*(?:(?:soft|loud|upbeat|background|dramatic|instrumental|playing|sad)\s+)*(?:music|song|silence|applause|laughter|inaudible|noise|singing|音乐|音樂|背景音乐|掌声|笑声)(?:\s+(?:playing|plays|continues|fades|in the background))*[ .…!]*[\])）】]|[♫♪♬🎵🎶]+", "", RegexOptions.IgnoreCase).Trim();
        return Regex.IsMatch(cleaned, @"^(?:(?:background |soft |upbeat )?music(?: playing| plays)?|[.?!\s…-]+)[.!…]*$", RegexOptions.IgnoreCase) ? "" : cleaned;
    }
}

// Classify the original language separately from the displayed English translation.
static class DevicePrompts
{
    public record Decision(string Dialogue, string Notice, bool Hold);
    const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    const string Distance = @"(?:\d+(?:[.,]\d+)?\s*|(?:(?:one|two|three|four|five|six|seven|eight|nine|ten|a|half|quarter|of|hundred|thousand|and)[ -]+){1,7})(?:m|km|met(?:er|re)s?|kilomet(?:er|re)s?|feet|ft|yards?|miles?)\b";
    static readonly Regex Instructions = new(
        @"^(?:(?:now|please|then|ahead)[, ]+)?(?:" +
        @"(?:in|after|for)\s+"+Distance+@"|"+Distance+@"\s+(?:ahead|turn|keep|take|continue)|" +
        @"(?:turn|bear|keep|stay|make a|take a)\s+(?:to (?:the )?|slightly |slight |sharp )?(?:left|right|u[- ]?turn)(?:$|[,.!]| (?:at|on|onto|in|to|toward|ahead|and|then|for|now)\b)|" +
        @"at the (?:next )?(?:intersection|traffic light|junction)[, ]+(?:turn|take|keep|continue)|" +
        @"(?:at|enter|exit) the (?:next )?roundabout|take (?:the )?(?:next |first |second |third |fourth |\d+(?:st|nd|rd|th) )?(?:exit|ramp)|" +
        @"(?:continue|proceed|head) (?:straight|on |onto |for |toward|north|east|south|west)|" +
        @"(?:your |the )?destination (?:is|will be)|you(?: have|'ve) (?:arrived|reached) (?:at )?your destination|(?:recalculating|rerouting|replanning|route recalculation|gps signal (?:lost|restored)|speed camera ahead|speed limit (?:is |of )?\d+|navigation (?:started|ended))\b|" +
        @"(?:the )?(?:bluetooth (?:device |connection )?(?:is )?(?:connected|disconnected)|battery (?:is )?low|low battery|incoming call from|you have (?:a new|\d+ new) (?:message|notification)|please connect (?:the |your )?charger)\b|" +
        @"(?:前方|请在|请向|即将到达目的地|您已到达|正在重新规划路线|导航结束|向左转|向右转|请掉头|请直行|蓝牙已连接|电量不足))",
        Options,TimeSpan.FromMilliseconds(150));
    static readonly Regex Fragment = new(
        @"^(?:(?:in|after) (?:\d+|one|two|three|four|five|six|seven|eight|nine|a)(?: hundred| thousand)?|(?:please |then )?(?:turn|keep|take the|continue straight|at the roundabout|your destination|you have arrived))[\s,.…!]*$", Options);

    public static Decision Check(string text, bool synthetic, bool familiar, bool final)
    {
        var parts = Regex.Split(text.Trim(),@"(?<=[.!?。！？])\s+");
        var people = new List<string>();
        var notices = new List<string>();
        bool hold = false;
        foreach (string part in parts)
        {
            if (part.Length == 0) continue;
            string phrase = part.Trim(' ','"','♪').Replace('’','\'').TrimEnd('.','!');
            bool instruction;
            try { instruction = Instructions.IsMatch(phrase); }
            catch (RegexMatchTimeoutException) { return new(text,"",false); }
            // Keep short, unqualified directions from an established participant.
            if (!synthetic && familiar && Regex.IsMatch(phrase,@"^(turn|keep|stay) (left|right)$", Options))
                instruction = false;
            if (instruction) notices.Add(part);
            else if (!final && Fragment.IsMatch(phrase)) hold = true;
            else people.Add(part);
        }
        if (synthetic && notices.Count == 0) return new("",text,false);
        return new(string.Join(" ",people),string.Join(" ",notices),hold);
    }
    public static bool AllowNotice(string language,bool quiet,bool enabled) =>
        language == "zh" && quiet && enabled;
}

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
            paused = false; notice = "";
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
            if (message.Length > 0 && backgroundAllowed && Interlocked.Read(ref lastMain) <= end)
            {
                notice = message;
                noticeEnd = end;
                backgroundAt = Environment.TickCount64;
            }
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
    long lastSpeech, backgroundAt;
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
            string detected = reading?.Id == id && reading.Votes >= 2 ? reading.Label : "";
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
            if (use) { silence = 0; voiced += frame.Length; previewEnd = -1; }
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
            bool light = false, next = false; int current = -1, lastEpoch = 0;
            string lastLanguage = "";
            int confirmations = 0;
            long detectedAt = 0;
            long pending = -1;
            Action delayedFinish = null;
            bool turnHadPrompt = false, turnHadHuman = false;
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
                    if (lastEpoch != id) {
                        current = previousVoice = -1; next = false; lastEpoch = id; confirmations = 0;
                        pending = -1; delayedFinish = null; turnHadHuman = turnHadPrompt = false;
                    }
                    if (paused || !connected) continue;
                    if (pending >= 0 && confirmedEnd == pending)
                    {
                        delayedFinish?.Invoke();
                        delayedFinish = null; turnHadPrompt = turnHadHuman = false;
                        next = true; current = -1; confirmations = 0; pending = -1;
                    }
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
                bool reuse = !final && confirmations >= 2 && clock - detectedAt <= 11200;
                var p = refine ? careful : reuse ? (lastLanguage == "en" ? english : mandarin)
                    : !final && end <= 15872 ? opening : fast;
                var sw = Stopwatch.StartNew(); string line = "";
                string language = "";
                await foreach (var s in p.ProcessAsync(data))
                {
                    if (!Subtitles.Supported(s.Language) || (distant && s.NoSpeechProbability > (lyrics ? .75f : .60f))) continue;
                    language = s.Language;
                    line += s.Text;
                }
                bool en = language == "en";
                timing = $"{(lyrics ? "Vocals  " : "")}{backend}   {language.ToUpperInvariant()}   ·   {(refine ? "Detail" : "Live")} {sw.ElapsedMilliseconds} ms";
                light = sw.ElapsedMilliseconds > 490;
                if (epoch != id || (distant && (!backgroundAllowed || !background || lyrics != singing ||
                    Interlocked.Read(ref lastMain) > clock))) continue;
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
                    int verified = voices.Speaker(id,clock,start);
                    if (verified >= 0 && verified != current) confirmations = 0;
                    voice = verified;
                    if (voice >= 0 && current < 0) current = voice;
                }
                line = Subtitles.Dialogue(line);
                line = Regex.Replace(line.Trim(), @"(.{5,}?)((?:\s*\1){2,})", "$1", RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100));
                bool synthetic = !lyrics && (voices.Device(id,start,clock) ||
                    (voice < 0 && Interlocked.Read(ref lastSynthetic) > start + 4800));
                var decision = lyrics ? new DevicePrompts.Decision(line,"",false)
                    : DevicePrompts.Check(line,synthetic,voice >= 0,final || preview);
                bool prompt = decision.Notice.Length > 0;
                if (prompt) { confirmations = 0; turnHadPrompt = true; }
                line = decision.Dialogue;
                if (prompt && line.Length == 0 && !next && num > 0)
                {
                    Withdraw(id,num);
                    next = true;
                }
                if (line.Length > 0)
                {
                    if (next || num == 0) num++;
                    revision++;
                    ShowLine(line, "Large-v3 " + (en ? "English" : refine ? "detail" : "live") + " • " + backend + " • " + sw.ElapsedMilliseconds + " ms", id, next, voice, num, revision);
                    previousVoice = voice;
                    if (language == "zh" && final && !turnHadPrompt && (!distant || lyrics) && enabled && epoch == id && contextGen == cg)
                        context.Add(cg, num, voice, line, data, lyrics || light ? null : OriginalWindow(start,end+tail), !light);
                    next = false;
                }
                if (final || preview)
                {
                    bool human = !distant && !turnHadPrompt && !decision.Hold && line.Length > 0;
                    bool device = prompt && line.Length == 0 && !lyrics;
                    string message = device && DevicePrompts.AllowNotice(language,
                        !turnHadHuman && Interlocked.Read(ref lastMain) <= clock,backgroundAllowed)
                        ? decision.Notice : "";
                    int number = num;
                    if (final) FinishTurn(id,start,clock,number,human,device,message);
                    else delayedFinish = () => FinishTurn(id,start,clock,number,human,device,message);
                }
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

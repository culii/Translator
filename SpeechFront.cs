using SherpaOnnx;
using System.Threading.Channels;

sealed class Scene : IDisposable
{
    readonly AudioTagging model;
    readonly Channel<(int id,float[] pcm)> queue = Channel.CreateBounded<(int,float[])>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest });
    readonly List<float> recent = new();
    int since, generation;
    readonly Task worker;
    public record Reading(int Id, string Label, int Votes, bool Vocals, bool Synthetic = false, float Dialogue = 0);
    public volatile Reading Latest;
    public Scene()
    {
        var config = new AudioTaggingConfig { Labels = Models.PathFor("labels.csv"), TopK = 12 };
        config.Model.CED = Models.PathFor("scene.onnx");
        config.Model.NumThreads = 1;
        config.Model.Provider = "cpu";
        model = new(config);
        worker = Task.Run(async () => {
            await foreach (var (id,pcm) in queue.Reader.ReadAllAsync())
            {
                var (label, vocals, synthetic, dialogue) = Detect(pcm);
                var last = Latest;
                Latest = new(id, label, last?.Id == id && last.Label == label ? last.Votes + 1 : 1, vocals, synthetic, dialogue);
            }
        });
    }
    public (string Label, bool Vocals, bool Synthetic, float Dialogue) Detect(float[] pcm)
    {
        if (VoiceBank.Dot(pcm,pcm) < pcm.Length * .000002f) return ("",false,false,0);
        using var stream = model.CreateStream();
        stream.AcceptWaveform(16000,pcm);
        var events = model.Compute(stream,12);
        float Score(params int[] ids) => events.Where(e => ids.Contains(e.Index)).Select(e=>e.Prob).DefaultIfEmpty().Max();
        float dialogue = Score(0,1,2,3,4);
        float vocals = Score(27,28,32,33,34,35,36);
        // AudioSet 7 is speech synthesizer. Avoid treating a conversation or song as a device.
        bool synthetic = Score(7) >= .38f && Score(4) < .16f && vocals < .16f;
        return (Classify(dialogue,Score(137),vocals,Score(68)), vocals > .07f, synthetic, dialogue);
    }
    public static string Classify(float dialogue, float music, float singing, float chatter)
    {
        if (dialogue >= .26f) return "";
        if ((singing > .40f || (singing > .16f && music > .48f)) && singing > dialogue) return "Singing";
        if (music > .62f && music > 3 * dialogue) return "Music";
        return chatter > .45f ? "Chatter" : "";
    }
    public void Feed(int id, float[] pcm)
    {
        if (id != generation) { generation = id; recent.Clear(); since = 0; }
        since += pcm.Length;
        recent.AddRange(pcm);
        if (since < 9600 || recent.Count < 24000) return;
        since = 0;
        if (recent.Count > 32000) recent.RemoveRange(0,recent.Count - 32000);
        queue.Writer.TryWrite((id,recent.ToArray()));
    }
    public void Dispose() { queue.Writer.TryComplete(); worker.GetAwaiter().GetResult(); model.Dispose(); }
}


// A single consumer processes the mix off the WASAPI callback thread.
sealed class SpeechFront : IDisposable
{
    readonly OnlineSpeechDenoiser filter;
    readonly VoiceActivityDetector detector, fallback;
    readonly float[] frame = new float[512], source = new float[512], probe = new float[512];
    bool probing;
    readonly List<float> frames = new(), original = new();
    double level, reference;
    int hold, quiet, rawQuiet;
    public SpeechFront()
    {
        var cfg = new OnlineSpeechDenoiserConfig();
        cfg.Model.NumThreads = 1;
        cfg.Model.Provider = "cpu";
        cfg.Model.Dpdfnet.Model = Models.PathFor("dpdfnet2.onnx");
        cfg.Model.Dpdfnet.AttenuationLimitDb = 24;
        filter = new(cfg);
        var config = new VadModelConfig { SampleRate = 16000, NumThreads = 1, Provider = "cpu" };
        config.SileroVad.Model = Models.PathFor("silero.onnx");
        config.SileroVad.WindowSize = 512;
        config.SileroVad.Threshold = .52f;
        config.SileroVad.MinSpeechDuration = .13f;
        config.SileroVad.MinSilenceDuration = .12f;
        config.SileroVad.MaxSpeechDuration = 8;
        detector = new(config, 12);
        config.SileroVad.Threshold = .60f;
        config.SileroVad.MinSpeechDuration = .16f;
        fallback = new(config, 12);
    }
    public void Reset()
    {
        filter.Reset(); detector.Reset(); fallback.Reset(); probing = false; frames.Clear(); original.Clear();
        level = reference = hold = quiet = rawQuiet = 0;
    }
    // Level only the detector input. The original power still decides proximity.
    bool Speech(VoiceActivityDetector vad, float[] audio, double power)
    {
        float gain = (float)Math.Clamp(.025 / Math.Sqrt(power + 1e-10), 1, 24);
        for (int i=0; i<audio.Length; i++) probe[i] = audio[i] * gain;
        vad.AcceptWaveform(probe);
        while (!vad.IsEmpty()) vad.Pop();
        return vad.IsSpeechDetected();
    }

    // Buffers passed to send are reused on the next frame.
    public void Feed(float[] raw, bool gaps, Action<float[],bool,bool,float[],bool> send)
    {
        original.AddRange(raw);
        if (original.Count > 16000) original.RemoveRange(0,original.Count-16000);
        var clean = filter.Run(raw, 16000);
        if (clean == null) return;
        try { if (clean.NumSamples > 0) frames.AddRange(clean.Samples); }
        finally { clean.Dispose(); }
        int used = 0;
        while (frames.Count - used >= frame.Length)
        {
            frames.CopyTo(used,frame,0,frame.Length);
            if (original.Count - used >= frame.Length) original.CopyTo(used,source,0,frame.Length);
            else frame.CopyTo(source,0);
            used += frame.Length;
            double power = VoiceBank.Dot(frame,frame) / frame.Length;
            level = .77 * level + .23 * power;
            bool speech = Speech(detector,frame,power) && level > .00000006;
            bool rawSpeech = false;
            // A cheap independent VAD on the mix catches voices removed by denoising.
            // It never opens a second recognition stream or enrolls a speaker.
            double rawPower = gaps && !speech ? VoiceBank.Dot(source,source)/source.Length : 0;
            rawQuiet = rawPower > .00000006 ? 0 : Math.Min(16,rawQuiet+1);
            if (gaps && !speech && (rawQuiet == 0 || probing && rawQuiet < 16))
            {
                probing = true;
                rawSpeech = Speech(fallback,source,rawPower) && rawPower > .00000006;
            }
            else if (probing) { fallback.Reset(); probing = false; }
            if (speech) quiet = 0;
            else if (++quiet >= 156) reference = 0;
            reference *= .994;
            if (speech && level > reference) reference += .09 * (level - reference);
            // Opening a turn takes more energy than continuing one. A soft syllable
            // should not demote a participant halfway through a sentence.
            if (speech && level >= reference * (hold > 0 ? .0025 : .006)) hold = 9;
            else if (hold > 0) hold--;
            send(frame, speech, hold > 0, source, rawSpeech);
        }
        frames.RemoveRange(0,used);
        original.RemoveRange(0,Math.Min(used,original.Count));
    }
    public void Dispose() { detector.Dispose(); fallback.Dispose(); filter.Dispose(); }
}

// Retain just the latest speaker window without shifting 2.5 seconds of audio on every frame.
sealed class VoiceWindow
{
    readonly float[] ring = new float[40000];
    int pos;
    public int Count { get; private set; }
    public void Clear() { pos = Count = 0; }
    public void Push(float[] frame, int keep)
    {
        int first = Math.Min(frame.Length,ring.Length-pos);
        Array.Copy(frame,0,ring,pos,first);
        Array.Copy(frame,first,ring,0,frame.Length-first);
        pos = (pos+frame.Length)%ring.Length;
        Count = Math.Min(keep,Count+frame.Length);
    }
    public float[] Tail(int limit = 40000)
    {
        int n = Math.Min(Count,limit), start = (pos+ring.Length-n)%ring.Length;
        var result = new float[n];
        int first = Math.Min(n,ring.Length-start);
        Array.Copy(ring,start,result,0,first);
        Array.Copy(ring,0,result,first,n-first);
        return result;
    }
}

// All times are 16 kHz sample positions. Keep only the boundaries of a candidate
// phrase while the foreground turn finishes. Audio already lives in the raw ring.
sealed class GapTracker
{
    public const int Delay = 9216; // 576 ms, just beyond the turn confirmation pause.
    public long Start { get; private set; } = -1;
    public long End { get; private set; }
    public int Samples { get; private set; }
    public void Clear() { Start = -1; Samples = 0; }
    public static bool IsDialogue(bool speech,bool strong,bool familiar,string scene,float dialogue)
    {
        if (!speech) return false;
        if (familiar) return true;
        return strong && scene != "Singing" && (scene == "" || dialogue >= .12f);
    }

    public bool Track(long now,long lastMain,int length,bool enabled,bool weak,bool waiting)
    {
        if (!enabled || now == lastMain) { Clear(); return false; }
        if (now-End > 6144) Clear();
        if (weak)
        {
            if (Start < 0) Start = now-length;
            End = now;
            Samples = Math.Min(32000,Samples+length);
        }
        return now-lastMain >= Delay && !waiting && (weak || Samples >= 3072);
    }
}

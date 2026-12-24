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
    public record Reading(int Id, string Label, int Votes, bool Vocals, bool Synthetic = false);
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
                var (label, vocals, synthetic) = Detect(pcm);
                var last = Latest;
                Latest = new(id, label, last?.Id == id && last.Label == label ? last.Votes + 1 : 1, vocals, synthetic);
            }
        });
    }
    public (string Label, bool Vocals, bool Synthetic) Detect(float[] pcm)
    {
        if (VoiceBank.Dot(pcm,pcm) < pcm.Length * .000002f) return ("",false,false);
        using var stream = model.CreateStream();
        stream.AcceptWaveform(16000,pcm);
        var events = model.Compute(stream,12);
        float Score(params int[] ids) => events.Where(e => ids.Contains(e.Index)).Select(e=>e.Prob).DefaultIfEmpty().Max();
        float dialogue = Score(0,1,2,3,4);
        float vocals = Score(27,28,32,33,34,35,36);
        // AudioSet 7 is speech synthesizer. Avoid treating a conversation or song as a device.
        bool synthetic = Score(7) >= .38f && Score(4) < .16f && vocals < .16f;
        return (Classify(dialogue,Score(137),vocals,Score(68)), vocals > .07f, synthetic);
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
    readonly VoiceActivityDetector detector;
    readonly List<float> frames = new(), original = new();
    double level, reference;
    int hold, quiet;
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
    }
    public void Reset()
    {
        filter.Reset(); detector.Reset(); frames.Clear(); original.Clear();
        level = reference = hold = quiet = 0;
    }
    public void Feed(short[] block, Action<float[],bool,bool,float[]> send)
    {
        var raw = Array.ConvertAll(block, x => x / 32768f);
        original.AddRange(raw);
        // Keep the same sample clock as the streaming denoiser, including its lookahead.
        if (original.Count > 16000) original.RemoveRange(0,original.Count-16000);
        var clean = filter.Run(raw, 16000);
        if (clean == null) return;
        try { if (clean.NumSamples > 0) frames.AddRange(clean.Samples); }
        finally { clean.Dispose(); }
        while (frames.Count >= 512)
        {
            var frame = frames.GetRange(0,512).ToArray();
            frames.RemoveRange(0,512);
            detector.AcceptWaveform(frame);
            while (!detector.IsEmpty()) detector.Pop();
            double power = VoiceBank.Dot(frame,frame) / frame.Length;
            level = .77 * level + .23 * power;
            bool speech = detector.IsSpeechDetected() && level > .0000005;
            // Follow dialogue level slowly so a single transient cannot set it.
            if (speech) quiet = 0;
            else if (++quiet >= 14) reference = 0;
            reference *= .993;
            if (speech && level > reference) reference += .09 * (level - reference);
            if (speech && level >= reference * .035) hold = 9;
            else if (hold > 0) hold--;
            var source = original.Count >= 512 ? original.GetRange(0,512).ToArray() : frame;
            if (original.Count >= 512) original.RemoveRange(0,512);
            send(frame, speech, hold > 0, source);
        }
    }
    public void Dispose() { detector.Dispose(); filter.Dispose(); }
}

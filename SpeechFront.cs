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
    public record Reading(int Id, string Label, int Votes);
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
                string label = Detect(pcm);
                var last = Latest;
                Latest = new(id, label, last?.Id == id && last.Label == label ? last.Votes + 1 : 1);
            }
        });
    }
    public string Detect(float[] pcm)
    {
        if (VoiceBank.Dot(pcm,pcm) < pcm.Length * .000002f) return "";
        using var stream = model.CreateStream();
        stream.AcceptWaveform(16000,pcm);
        var events = model.Compute(stream,12);
        float Score(params int[] ids) => events.Where(e => ids.Contains(e.Index)).Select(e=>e.Prob).DefaultIfEmpty().Max();
        float dialogue = Score(0,1,2,3,4);
        float music = Score(137), singing = Score(27,32,33,34,35);
        if (dialogue >= .26f) return "";
        if (music > .62f && music > 3 * dialogue) return singing > .26f ? "Singing" : "Music";
        return Score(68) > .45f ? "Chatter" : "";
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
    readonly List<float> frames = new();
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
        filter.Reset(); detector.Reset(); frames.Clear();
        level = reference = hold = quiet = 0;
    }
    public void Feed(short[] block, Action<float[],bool,bool> send)
    {
        var raw = Array.ConvertAll(block, x => x / 32768f);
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
            send(frame, speech, hold > 0);
        }
    }
    public void Dispose() { detector.Dispose(); filter.Dispose(); }
}

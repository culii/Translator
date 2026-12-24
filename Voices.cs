using SherpaOnnx;
using System.Threading.Channels;

// All vectors are unit length. Each confirmed slot keeps a fixed reference and a slow moving average.
sealed class VoiceBank
{
    public const int Limit = 4;
    public static string Name(int id) => id is >= 0 and < Limit ? ((char)('A' + id)).ToString() : "?";
    record Profile(float[] Anchor, float[] Average);
    record Candidate(float[] Vector, long End, int Line);
    readonly List<Profile> profiles = new(Limit);
    readonly List<Candidate> pending = new(Limit);
    public int Count => profiles.Count;
    public void Clear() { profiles.Clear(); pending.Clear(); }

    public static float Dot(float[] a, float[] b)
    {
        float sum = 0;
        for (int i = 0; i < a.Length; i++) sum += a[i] * b[i];
        return sum;
    }

    public static float[] Unit(float[] a)
    {
        float norm = MathF.Sqrt(Dot(a, a));
        if (!float.IsFinite(norm) || norm < 1e-7f) return null;
        for (int i = 0; i < a.Length; i++) a[i] /= norm;
        return a;
    }

    static float[] Blend(float[] a, float[] b, float weight)
    {
        float[] output = new float[a.Length];
        for (int i = 0; i < output.Length; i++) output[i] = a[i] + weight * (b[i] - a[i]);
        return Unit(output);
    }

    (int slot, float score, float gap, float anchor) Rank(float[] x)
    {
        int slot = -1;
        float top = -1, second = -1, anchor = -1;
        for (int i = 0; i < Count; i++)
        {
            var p = profiles[i];
            float fixedScore = Dot(x, p.Anchor);
            float score = .55f * fixedScore + .45f * Dot(x, p.Average);
            if (score > top) { second = top; top = score; slot = i; anchor = fixedScore; }
            else second = Math.Max(second, score);
        }
        return (slot, top, top - second, anchor);
    }

    public int Identify(float[] x, int current = -1)
    {
        if (x == null) return -1;
        var m = Rank(x);
        bool switching = current >= 0 && current != m.slot;
        return m.anchor >= .35f && m.score >= .42f && m.gap >= (switching ? .14f : .09f) ? m.slot : -1;
    }

    // Repeated analysis of the same speech must not count as another example.
    public (int slot, int earlier) Observe(float[] x, long end, int line)
    {
        pending.RemoveAll(p => end - p.End > 16000 * 45);
        var m = Rank(x);
        int match = Identify(x);
        if (match >= 0)
        {
            if (m.anchor > .47f && m.score > .52f && m.gap > .19f)
            {
                var profile = profiles[match];
                var adapted = Blend(profile.Average, x, .06f);
                if (Dot(adapted, profile.Anchor) > .83f)
                    profiles[match] = profile with { Average = adapted };
            }
            return (match, -1);
        }
        if (Count >= Limit || m.score >= .38f) return (-1, -1);
        int best = -1;
        float score = .48f;
        for (int i = 0; i < pending.Count; i++)
        {
            float similarity = Dot(x, pending[i].Vector);
            if (similarity > score) { best = i; score = similarity; }
        }
        if (best >= 0)
        {
            var other = pending[best];
            if (end - other.End < 16000) return (-1, -1);
            var anchor = Blend(other.Vector, x, .5f);
            if (Rank(anchor).score > .425f) return (-1, -1);
            profiles.Add(new Profile(anchor, anchor));
            pending.RemoveAll(p => Dot(p.Vector, anchor) > .30f);
            return (Count - 1, other.Line);
        }
        if (pending.Count == Limit) pending.RemoveAt(0);
        pending.Add(new Candidate(x, end, line));
        return (-1, -1);
    }
}

sealed class VoiceEncoder : IDisposable
{
    readonly SpeakerEmbeddingExtractor net;
    public VoiceEncoder(int threads)
    {
        net = new(new SpeakerEmbeddingExtractorConfig {
            Model = Models.PathFor("voice.onnx"), NumThreads = threads, Provider = "cpu" });
    }
    public float[] Encode(float[] data)
    {
        using var s = net.CreateStream();
        s.AcceptWaveform(16000, data);
        s.InputFinished();
        return net.IsReady(s) ? VoiceBank.Unit(net.Compute(s)) : null;
    }
    public void Dispose() => net.Dispose();
}

sealed class Voices : IDisposable
{
    public record Check(int Epoch, int Line, int Revision, int Original, long End, float[] Vector, float[] Audio);
    public record Result(Check Input, int Speaker, int Earlier, int Count);
    readonly VoiceBank bank = new();
    readonly VoiceEncoder fast = new(2);
    readonly VoiceEncoder verifier = new(1);
    readonly VoiceActivityDetector vad;
    readonly Channel<Check> queue = Channel.CreateBounded<Check>(new BoundedChannelOptions(2) {
        SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.DropOldest });
    readonly Task worker;
    readonly Action<Result> publish;
    int epoch;
    bool closed;

    public Voices(Action<Result> publish)
    {
        this.publish = publish;
        var config = new VadModelConfig { SampleRate = 16000, NumThreads = 1, Provider = "cpu" };
        config.SileroVad.Model = Models.PathFor("silero.onnx");
        config.SileroVad.WindowSize = 512;
        config.SileroVad.Threshold = .5f;
        config.SileroVad.MinSpeechDuration = .22f;
        config.SileroVad.MinSilenceDuration = .12f;
        config.SileroVad.MaxSpeechDuration = 5;
        vad = new VoiceActivityDetector(config, 6);
        worker = Task.Run(VerifyLoop);
    }

    public void BeginEpoch(int id, bool clear)
    {
        lock (bank) { epoch = id; if (clear) bank.Clear(); }
    }
    public (int speaker, float[] vector) Match(float[] audio, int current)
    {
        if (audio.Length < 10500) return (-1, null);
        var x = fast.Encode(audio);
        lock (bank) return (bank.Identify(x, current), x);
    }
    public void Submit(Check check) => queue.Writer.TryWrite(check);

    bool Speech(float[] audio)
    {
        vad.Reset();
        for (int i = 0; i + 512 <= audio.Length; i += 512) vad.AcceptWaveform(audio[i..(i+512)]);
        vad.Flush();
        int speech = 0;
        while (!vad.IsEmpty()) { speech += vad.Front().Samples.Length; vad.Pop(); }
        return speech >= audio.Length * .48f;
    }

    // This runs after showing the draft. No second embedding or VAD on the caption path.
    public Result Verify(Check job)
    {
        var audio = job.Audio;
        if (job.Vector == null || audio.Length < 16640 || !Speech(audio)) return null;
        int end = audio.Length;
        int window = Math.Min(23200, end);
        var first = verifier.Encode(audio[(end-window)..(end-window/2)]);
        var last = verifier.Encode(audio[(end-window/2)..end]);
        if (first == null || last == null) return null;
        float agreement = VoiceBank.Dot(first,last);
        var longer = end > 26500 ? verifier.Encode(audio) : null;
        lock (bank)
        {
            if (closed || epoch != job.Epoch) return null;
            int left = bank.Identify(first), right = bank.Identify(last);
            bool conflict = left >= 0 && right >= 0 && left != right;
            if (conflict) return new(job, -1, -1, bank.Count);
            int full = bank.Identify(job.Vector);
            int extended = bank.Identify(longer);
            int earlier = -1;
            bool consistent = (left < 0 || left == full) && (right < 0 || right == full)
                && (extended < 0 || extended == full);
            if (agreement >= .18f && consistent)
                (full, earlier) = bank.Observe(job.Vector, job.End, job.Line);
            else if (extended >= 0 && (left == extended || right == extended) && agreement > .12f)
                full = extended;
            else if (!consistent || agreement < .05f) full = -1;
            return new(job, full, earlier, bank.Count);
        }
    }

    async Task VerifyLoop()
    {
        await foreach (var job in queue.Reader.ReadAllAsync())
        {
            lock (bank) { if (closed) return; if (epoch != job.Epoch) continue; }
            var result = Verify(job);
            if (result != null) publish(result);
        }
    }
    public void Dispose()
    {
        lock (bank) closed = true;
        queue.Writer.TryComplete();
        worker.GetAwaiter().GetResult();
        vad.Dispose(); verifier.Dispose(); fast.Dispose();
    }
}

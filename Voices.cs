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
            float score = .38f * fixedScore + .62f * Dot(x, p.Average);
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
                var adapted = Blend(profile.Average, x, .12f);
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
    public record Check(int Epoch, long End, float[] Audio, bool Learn = true);
    public record Result(int Epoch, long End, int Speaker, int Count);
    readonly VoiceBank bank = new();
    readonly VoiceEncoder encoder = new(2);
    readonly Channel<Check> queue = Channel.CreateBounded<Check>(new BoundedChannelOptions(1) {
        SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest });
    readonly Task worker;
    volatile Result latest;
    int epoch, previous = -1;
    bool closed;
    public Voices() => worker = Task.Run(VerifyLoop);
    public void BeginEpoch(int id, bool clear)
    {
        lock (bank) { epoch = id; previous = -1; latest = null; if (clear) bank.Clear(); }
    }
    public void Submit(Check check) => queue.Writer.TryWrite(check);
    public Result Read(int id, long end, long start)
    {
        var r = latest;
        return r != null && r.Epoch == id && r.End > start + 6500 && end - r.End < 12800
            && r.End - end < 6200 ? r : null;
    }

    public volatile int Milliseconds;
    public Result Verify(Check job)
    {
        var audio = job.Audio;
        int n = audio.Length;
        if (n < 11200) return null;
        var recent = audio[Math.Max(0,n-24000)..];
        var x = encoder.Encode(recent);
        if (x == null) return null;
        var first = n >= 17000 ? encoder.Encode(recent[..(recent.Length/2)]) : null;
        var last = n >= 17000 ? encoder.Encode(recent[(recent.Length/2)..]) : null;
        float agreement = first == null || last == null ? 0 : VoiceBank.Dot(first,last);
        var longer = n > 28800 ? encoder.Encode(audio) : null;
        lock (bank)
        {
            if (closed || epoch != job.Epoch) return null;
            if (latest == null || job.End - latest.End > 16000) previous = -1;
            int left = bank.Identify(first), right = bank.Identify(last);
            int full = bank.Identify(x, previous), extended = bank.Identify(longer);
            bool conflict = left >= 0 && right >= 0 && left != right;
            bool consistent = (left < 0 || left == full) && (right < 0 || right == full)
                && (extended < 0 || extended == full);
            if (conflict) full = -1;
            else if (job.Learn && agreement >= .19f && consistent)
                full = bank.Observe(x, job.End, 0).slot;
            else if (extended >= 0 && (left == extended || right == extended) && agreement > .12f)
                full = extended;
            else if (right != full && (!consistent || (first != null && agreement < .05f))) full = -1;
            if (full >= 0) previous = full;
            return latest = new(epoch, job.End, full, bank.Count);
        }
    }
    async Task VerifyLoop()
    {
        await foreach (var job in queue.Reader.ReadAllAsync())
        {
            lock (bank) { if (closed) return; if (epoch != job.Epoch) continue; }
            var timer = System.Diagnostics.Stopwatch.StartNew();
            Verify(job);
            Milliseconds = (int)timer.ElapsedMilliseconds;
        }
    }
    public void Dispose()
    {
        lock (bank) closed = true;
        queue.Writer.TryComplete();
        worker.GetAwaiter().GetResult();
        encoder.Dispose();
    }
}

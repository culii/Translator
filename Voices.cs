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

    public bool Strong(float[] x, int slot)
    {
        var m = Rank(x);
        return m.slot == slot && m.anchor >= .45f && m.score >= .54f && m.gap >= .15f;
    }

    public bool Supports(float[] x, int slot)
    {
        if (x == null || slot < 0) return false;
        var m = Rank(x);
        return m.slot == slot && m.score >= .33f && m.anchor >= .29f && m.gap >= .08f;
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

// Hold candidate embeddings until the matching transcript has been screened.
// The ring covers the longest caption window plus inference time.
sealed class VoiceHistory
{
    record Sample(long End, float[] Vector, bool Learn, int Speaker);
    readonly List<Sample> recent = new(32);
    readonly VoiceBank bank = new();
    readonly List<float[]> devices = new(3);
    int stable = -1, contender = -1;
    long lastStrong, closedThrough = -1;
    public int Count => bank.Count;
    public int Current => stable;
    public void Reset(bool clear)
    {
        recent.Clear(); stable = contender = -1; lastStrong = 0; closedThrough = -1;
        if (clear) { bank.Clear(); devices.Clear(); }
    }
    public int Identify(float[] vector, int current = -1) => bank.Identify(vector,current);

    public int Record(long end, float[] vector, bool learn, int match, bool conflict)
    {
        if (end <= closedThrough) return -1;
        if (end - lastStrong > 14400) stable = contender = -1;
        if (conflict) { stable = contender = -1; match = -1; }
        else if (match >= 0)
        {
            if (match == stable || match == contender || (stable < 0 && bank.Strong(vector,match))) {
                stable = match; contender = -1; lastStrong = end;
            } else {
                contender = match; match = -1;
            }
        }
        else
        {
            contender = -1;
            // Bridge a single weak reading only with support for the same voice.
            if (stable >= 0 && end-lastStrong <= 8000 && bank.Supports(vector,stable)) match = stable;
        }
        if (recent.Count == 32) recent.RemoveAt(0);
        recent.Add(new(end,vector,learn && !conflict,match));
        return match;
    }

    public int Read(long end, long start)
    {
        for (int i=recent.Count-1; i>=0; i--)
        {
            var s = recent[i];
            if (s.End > end) continue;
            return s.End > start+6500 && end-s.End < 12800 ? s.Speaker : -1;
        }
        return -1;
    }

    public bool Device(long start,long end)
    {
        if (devices.Count == 0) return false;
        int votes = 0;
        for (int i = recent.Count-1; i>=0; i--)
        {
            var s = recent[i];
            if (s.End > end) continue;
            if (s.End < start+9600 || end-s.End > 24000) break;
            if (s.Speaker >= 0) return false;
            if (devices.Any(x=>VoiceBank.Dot(x,s.Vector) > .61f) && ++votes >= 2) return true;
        }
        return false;
    }

    public int Finish(long start,long end,bool human,bool device = false)
    {
        if (end <= closedThrough) return -1;
        int speaker = Read(end,start);
        long boundary = Math.Max(start,closedThrough);
        closedThrough = end;
        if (device && speaker < 0)
        {
            // Remember only a consistent, unfamiliar prompt voice. Never use a human slot.
            var clips = recent.Where(s=>s.End>=boundary+16000 && s.End<=end && s.Learn).ToArray();
            if (clips.Length >= 2 && clips.All(s=>s.Speaker < 0) &&
                VoiceBank.Dot(clips[0].Vector,clips[^1].Vector) > .52f &&
                !devices.Any(x=>VoiceBank.Dot(x,clips[^1].Vector) > .60f))
            {
                if (devices.Count == 3) devices.RemoveAt(0);
                devices.Add(clips[^1].Vector);
            }
        }
        else if (human)
        {
            var turn = recent.Where(s=>s.End >= boundary+9600 && s.End <= end).ToArray();
            var eligible = turn.Where(s=>s.Learn && s.End >= boundary+16000).ToArray();
            if (speaker < 0)
            {
                // A trailing breath can lose the last match. Use recent agreement only
                // when there is no competing speaker in the same phrase.
                var votes = turn.Where(s=>s.Speaker>=0 && end-s.End<=32000).ToArray();
                if (votes.Length >= 2 && votes.All(s=>s.Speaker == votes[0].Speaker) &&
                    end-votes[^1].End<=24000) speaker = votes[0].Speaker;
            }
            foreach (var s in eligible)
            {
                // Ignore solitary, weak matches. Once assigned, never allocate a second
                // colour from the same turn.
                int candidate = bank.Identify(s.Vector);
                if (candidate != speaker) continue;
                int slot = bank.Observe(s.Vector,s.End,0).slot;
                if (slot >= 0) speaker = slot;
            }
        }
        recent.RemoveAll(s=>s.End<=end);
        if (recent.Count == 0) stable = contender = -1;
        return human ? speaker : -1;
    }
}

sealed class Voices : IDisposable
{
    public record Check(int Epoch, long End, float[] Audio, bool Learn = true);
    public record Result(int Epoch, long End, int Speaker, int Count);
    readonly VoiceHistory bank = new();
    readonly VoiceEncoder encoder = new(2);
    readonly Channel<Check> queue = Channel.CreateBounded<Check>(new BoundedChannelOptions(1) {
        SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest });
    readonly Task worker;
    int epoch;
    bool closed;
    public Voices() => worker = Task.Run(VerifyLoop);
    public void BeginEpoch(int id, bool clear)
    {
        lock (bank) { epoch = id; bank.Reset(clear); }
    }
    public void Submit(Check check) => queue.Writer.TryWrite(check);
    public Result Read(int id, long end, long start)
    {
        lock (bank) return epoch == id ? new(id,end,bank.Read(end,start),bank.Count) : null;
    }
    public bool Device(int id,long start,long end)
    {
        lock (bank) return id == epoch && bank.Device(start,end);
    }
    public int Finish(int id,long start,long end,bool human,bool device = false)
    {
        lock (bank) return id == epoch ? bank.Finish(start,end,human,device) : -1;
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
            int left = bank.Identify(first), right = bank.Identify(last);
            int full = bank.Identify(x, bank.Current), extended = bank.Identify(longer);
            bool conflict = left >= 0 && right >= 0 && left != right;
            bool consistent = (left < 0 || left == full) && (right < 0 || right == full)
                && (extended < 0 || extended == full);
            if (conflict) full = -1;
            else if (extended >= 0 && (left == extended || right == extended) && agreement > .12f)
                full = extended;
            else if (right != full && (!consistent || (first != null && agreement < .05f))) full = -1;
            bool learn = job.Learn && agreement >= .19f && consistent;
            int speaker = bank.Record(job.End,x,learn,full,conflict);
            return new(epoch,job.End,speaker,bank.Count);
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

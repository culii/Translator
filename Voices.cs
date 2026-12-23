using SherpaOnnx;


class Voices : IDisposable
{
    SpeakerEmbeddingExtractor net = new(new SpeakerEmbeddingExtractorConfig { Model = Path.Combine(AppContext.BaseDirectory, "voice.onnx"), NumThreads = 2, Provider = "cpu" });
    public void Dispose() => net.Dispose();
    public float[] Encode(float[] data)
    {
        using var s = net.CreateStream(); s.AcceptWaveform(16000, data); s.InputFinished();
        return Unit(net.Compute(s));
    }
    static float[] Unit(float[] x) { float norm = MathF.Sqrt(Dot(x, x)); return x.Select(a => a / Math.Max(norm, 1e-8f)).ToArray(); }
    static float Dot(float[] x, float[] y) => x.Zip(y, (a, b) => a * b).Sum();
    float[][] centers = new float[2][];
    bool[] fixedVoice = new bool[2];
    float[] candidate;
    public void Clear() { centers = new float[2][]; fixedVoice = new bool[2]; candidate = null; }
    public bool Learn(float[] data, int k)
    {
        if (data.Length < 28800) return false;
        var a = Encode(data[..(data.Length / 2)]); var b = Encode(data[(data.Length / 2)..]);
        if (Dot(a, b) < .28) return false;
        var x = Encode(data);
        if (centers[1 - k] != null && Dot(x, centers[1 - k]) > .43)
        {
            if (fixedVoice[1 - k]) return false;
            centers[1 - k] = null;
        }
        centers[k] = x; fixedVoice[k] = true; candidate = null; return true;
    }
    public int Match(float[] audio, int current)
    {
        if (audio.Length < 10500) return -1;
        var x = Encode(audio);
        if (Dot(x, x) < .9f) return -1;
        float a = centers[0] == null ? -1 : Dot(x, centers[0]);
        float b = centers[1] == null ? -1 : Dot(x, centers[1]);
        float best = Math.Max(a, b), gap = Math.Abs(a - b);
        if (best < .25f && audio.Length >= 17800 && (centers[0] == null || centers[1] == null))
        {
            int slot = centers[0] == null ? 0 : 1;
            if (candidate != null && Dot(candidate, x) > .38f)
            {
                centers[slot] = Unit(candidate.Zip(x, (m, n) => m + n).ToArray()); candidate = null; return slot;
            }
            candidate = x; return -1;
        }
        int k = a >= b ? 0 : 1;
        if (best < .30f || gap < (current >= 0 && current != k ? .14f : .085f)) return -1;
        if (!fixedVoice[k] && best > .47 && gap > .19 && audio.Length >= 18400)
            centers[k] = Unit(centers[k].Zip(x, (c, v) => c * .94f + v * .06f).ToArray());
        return k;
    }
}

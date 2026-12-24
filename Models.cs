using System.Security.Cryptography;

sealed class Models : Form
{
    record Model(string File, string Url, string Hash);
    static readonly string Cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Translator", "Models");
    static readonly Model[] Catalog = ReadCatalog();
    static Model[] ReadCatalog()
    {
        using var reader = new StreamReader(typeof(Models).Assembly.GetManifestResourceStream("models.txt"));
        return reader.ReadToEnd().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(' ')).Select(v => new Model(v[0], v[1], v[2])).ToArray();
    }
    public static string PathFor(string name)
    {
        var local = Path.Combine(AppContext.BaseDirectory, name);
        return File.Exists(local) ? local : Path.Combine(Cache, name);
    }
    static bool Ready(Model m)
    {
        var path = PathFor(m.File);
        var f = new FileInfo(path);
        if (!f.Exists) return false;
        if (f.DirectoryName != Cache) return true; // Verified by the source setup script.
        try { return File.ReadAllText(path + ".verified") == Stamp(m, f); }
        catch (IOException) { return false; }
    }
    static string Stamp(Model m, FileInfo f) => $"{m.Hash}:{f.Length}:{f.LastWriteTimeUtc.Ticks}";
    public static bool EnsureReady()
    {
        if (Catalog.All(Ready)) return true;
        using var dialog = new Models();
        return dialog.ShowDialog() == DialogResult.OK;
    }

    readonly Label status = new() { AutoSize = false, Bounds = new(24, 93, 494, 53) };
    readonly ProgressBar progress = new() { Bounds = new(24, 150, 490, 16) };
    readonly Button start = new() { Text = "Download", Bounds = new(279, 190, 120, 36) };
    readonly Button cancel = new() { Text = "Cancel", Bounds = new(411, 190, 104, 36) };
    readonly CancellationTokenSource stop = new();
    bool running;
    Models()
    {
        Text = "Translator • Model setup";
        Font = new Font("Segoe UI", 10);
        ClientSize = new Size(540, 246);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        Controls.AddRange(new Control[] {
            new Label {Text = "Download local AI models", Bounds = new(22, 17, 490, 34), Font = new Font("Segoe UI", 15, FontStyle.Bold)},
            new Label {Text = "The first setup needs 7.2 GB from GitHub and Hugging Face.\nUpdates reuse verified files. Audio stays on this PC.", Bounds = new(24, 48, 492, 44)},
            status, progress, start, cancel });
        status.Text = "Click Select source after setup. Mandarin and English speech only.";
        cancel.Click += (_, _) => Close();
        FormClosing += (_, e) => { if (running) { e.Cancel = true; stop.Cancel(); status.Text = "Stopping download…"; } };
        start.Click += async (_, _) =>
        {
            start.Enabled = false;
            running = true;
            try
            {
                using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
                foreach (var model in Catalog.Where(m => !Ready(m))) await Fetch(client, model, stop.Token);
                running = false;
                DialogResult = DialogResult.OK;
            }
            catch (Exception ex)
            {
                running = false;
                if (stop.IsCancellationRequested) { Close(); return; }
                status.Text = "Setup paused. " + ex.Message;
                start.Text = "Retry";
                start.Enabled = true;
            }
        };
    }

    static void Install(Model m, string temp, string path)
    {
        File.Move(temp, path, true);
        File.WriteAllText(path + ".verified", Stamp(m, new FileInfo(path)));
    }

    async Task Fetch(HttpClient client, Model m, CancellationToken token)
    {
        Directory.CreateDirectory(Cache);
        var path = Path.Combine(Cache, m.File);
        var temp = path + ".part";
        // Older builds could reject a complete download solely due to hex casing.
        if (File.Exists(temp))
        {
            status.Text = $"Checking existing download for {m.File}…";
            if (await ModelFiles.VerifiedAsync(temp,m.Hash,token))
            {
                Install(m,temp,path);
                progress.Value = 100;
                return;
            }
        }
        status.Text = $"Connecting for {m.File}…";
        progress.Value = 0;
        using var response = await client.GetAsync(m.Url, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        long total = response.Content.Headers.ContentLength ?? 0;
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var input = await response.Content.ReadAsStreamAsync(token))
        await using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 131072, true))
        {
            var buffer = new byte[131072];
            long next = 0;
            while (true)
            {
                int n = await input.ReadAsync(buffer, token).AsTask().WaitAsync(TimeSpan.FromMinutes(2), token);
                if (n == 0) break;
                sha.AppendData(buffer, 0, n);
                await file.WriteAsync(buffer.AsMemory(0, n), token);
                if (Environment.TickCount64 < next) continue;
                next = Environment.TickCount64 + 150;
                if (total > 0) progress.Value = (int)Math.Min(100, 100 * file.Position / total);
                status.Text = $"{m.File}   •   {file.Position / 1000000:N0} MB downloaded";
            }
        }
        if (!ModelFiles.Matches(sha.GetHashAndReset(),m.Hash)) throw new IOException($"Verification failed for {m.File}.");
        Install(m,temp,path);
        progress.Value = 100;
    }
}

static class ModelFiles
{
    public static bool Matches(byte[] digest, string expected) =>
        digest.Length == 32 && Convert.ToHexString(digest).Equals(expected, StringComparison.OrdinalIgnoreCase);

    public static async Task<bool> VerifiedAsync(string path,string expected,CancellationToken token)
    {
        await using var prior = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,131072,true);
        return Matches(await SHA256.HashDataAsync(prior,token),expected);
    }
}

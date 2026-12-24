using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

sealed record Updates(Version Version, string Url, string Hash, long Bytes)
{
    public static readonly Version Current = typeof(Updates).Assembly.GetName().Version;
    const string Repo = "culii/Translator", Asset = "Translator-win-x64.msi";
    static readonly HttpClient client = new() { Timeout = TimeSpan.FromMinutes(5) };
    static Updates() => client.DefaultRequestHeaders.UserAgent.ParseAdd("Translator/"+Current.ToString(3));
    public static Updates Parse(string json,Version current)
    {
        using var doc = JsonDocument.Parse(json);
        var release = doc.RootElement;
        var tag = release.GetProperty("tag_name").GetString();
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean()
            || !Regex.IsMatch(tag,@"^v\d{1,3}\.\d{1,3}\.\d{1,5}\z")) return null;
        var version = Version.Parse(tag[1..]);
        if (version <= current) return null;
        string url = $"https://github.com/{Repo}/releases/download/{tag}/{Asset}";
        var file = release.GetProperty("assets").EnumerateArray().Single(x=>x.GetProperty("name").GetString()==Asset);
        var digest = file.GetProperty("digest").GetString();
        long bytes = file.GetProperty("size").GetInt64();
        if (file.GetProperty("browser_download_url").GetString()!=url || bytes is <=0 or > 536870912
            || digest == null || !Regex.IsMatch(digest,@"^sha256:[a-fA-F0-9]{64}\z"))
            throw new InvalidDataException("Missing or invalid release verification data.");
        return new(version,url,digest[7..],bytes);
    }
    public static async Task<Updates> Latest()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        return Parse(await client.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest",stop.Token),Current);
    }
    public async Task<string> Download()
    {
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Translator","Updates");
        Directory.CreateDirectory(folder);
        string target = Path.Combine(folder,Asset);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        using var response = await client.GetAsync(Url,HttpCompletionOption.ResponseHeadersRead,timeout.Token);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
        await using (var output = new FileStream(target+".part",FileMode.Create,FileAccess.Write,FileShare.None,81920,true))
        {
            byte[] buffer = new byte[81920];
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            int read;
            while ((read=await input.ReadAsync(buffer,timeout.Token))>0)
            {
                if (output.Length+read>Bytes) throw new InvalidDataException("Unexpected installer size.");
                sha.AppendData(buffer,0,read);
                await output.WriteAsync(buffer.AsMemory(0,read),timeout.Token);
            }
            if (output.Length!=Bytes || !Convert.ToHexString(sha.GetHashAndReset()).Equals(Hash,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Installer verification failed.");
        }
        File.Move(target+".part",target,true);
        return target;
    }
}

partial class Live
{
    bool checking;
    Updates available;
    string updateTitle => checking ? "Checking GitHub…" : available == null ? "Check for updates" : "Install v"+available.Version+"…";
    async Task CheckUpdates(bool manual)
    {
        if (checking || (!manual && !autoCheck)) return;
        checking = true;
        try
        {
            available = await Updates.Latest();
            if (ended || !manual) return;
            if (available == null) { MessageBox.Show(this,"You have the latest stable release.","Translator"); return; }
            bool local = File.Exists(Path.Combine(AppContext.BaseDirectory,"large.bin"));
            string note = local ? "This will install a separate Start menu copy and leave your development build unchanged."
                : "Your downloaded models will be reused.";
            if (MessageBox.Show(this,$"Download v{available.Version} from GitHub and open Windows Installer? Translator will close. The installed app will open automatically after installation.\n\n{note}\n\nThe MSI is unsigned. Its SHA-256 will be checked against the GitHub release.",
                "Update Translator",MessageBoxButtons.YesNo,MessageBoxIcon.Information) != DialogResult.Yes) return;
            var path = await available.Download();
            if (ended) return;
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"msiexec.exe")) { UseShellExecute=false };
            start.ArgumentList.Add("/i"); start.ArgumentList.Add(path);
            Process.Start(start)?.Dispose();
            Close();
        }
        catch (Exception e) { if (manual && !ended) MessageBox.Show(this,e.Message,"Update unavailable"); }
        finally { checking=false; }
    }
}

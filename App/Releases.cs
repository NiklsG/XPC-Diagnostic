using System.Net.Http;
using System.Text.Json;
using System.Security.Cryptography;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Reflection.PortableExecutable;

record Release(string Tag, string Notes, long Size, string Digest)
{
    public const string Asset = "XPC-Diagnostic-win-x64.exe";
    public const string Repo = "NiklsG/XPC-Diagnostic";
    public string Url => $"https://github.com/{Repo}/releases/download/{Tag}/{Asset}";
}

static class Releases
{
    const string Api = "https://api.github.com/repos/" + Release.Repo + "/releases";
    static readonly HttpClient client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
    static Releases() => client.DefaultRequestHeaders.UserAgent.ParseAdd("XPC-Diagnostic/" + Core.Version);
    public static (Version Number, int Stage) Parse(string tag)
    {
        var m = Regex.Match(tag, @"\Av?(0|[1-9][0-9]{0,7})\.(0|[1-9][0-9]{0,7})\.(0|[1-9][0-9]{0,7})(-preview(?:\.(0|[1-9][0-9]{0,7}))?)?\z");
        if (!m.Success) throw new InvalidDataException("Неизвестный формат версии");
        int Part(int n) => int.Parse(m.Groups[n].Value, CultureInfo.InvariantCulture);
        return (new Version(Part(1),Part(2),Part(3)), !m.Groups[4].Success ? int.MaxValue : m.Groups[5].Success ? Part(5) : -1);
    }
    public static bool Newer(string tag, string current) => Parse(tag).CompareTo(Parse(current)) > 0;
    internal static Release Select(JsonElement item, bool previews, Release best = null)
    {
        var tag = item.GetProperty("tag_name").GetString();
        if (item.GetProperty("draft").GetBoolean() || !tag.StartsWith('v')) return best;
        bool preview = tag.Contains('-');
        if (preview != item.GetProperty("prerelease").GetBoolean() || preview && !previews) return best;
        try { if (!Newer(tag, best?.Tag ?? Core.Version)) return best; }
        catch (InvalidDataException) { return best; }
        var assets = item.GetProperty("assets").EnumerateArray().ToArray();
        JsonElement Asset(string name) => assets.Single(a => a.GetProperty("name").GetString() == name);
        var exe = Asset(Release.Asset);
        var sum = Asset(Release.Asset + ".sha256");
        var release = new Release(tag, item.GetProperty("body").GetString() ?? "Нет описания", exe.GetProperty("size").GetInt64(),
            exe.TryGetProperty("digest", out var d) ? d.GetString() : null);
        if (release.Size is <= 0 or > 536870912 || exe.GetProperty("browser_download_url").GetString() != release.Url ||
            sum.GetProperty("browser_download_url").GetString() != release.Url + ".sha256")
            throw new InvalidDataException("Неверный источник или размер обновления");
        return release;
    }
    static async Task<HttpResponseMessage> Get(string url, CancellationToken token, bool asset = false, HttpClient transport = null)
    {
        var response = await (transport ?? client).GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
        if (asset && (int)response.StatusCode is 302 or 307)
        {
            var next = response.Headers.Location;
            response.Dispose();
            if (!TrustedRedirect(next)) throw new InvalidDataException("Загрузка вне GitHub запрещена");
            response = await client.GetAsync(next, HttpCompletionOption.ResponseHeadersRead, token);
        }
        if (response.StatusCode == System.Net.HttpStatusCode.OK) return response;
        response.Dispose();
        throw new HttpRequestException((int)response.StatusCode is 403 or 429 ? "GitHub ограничил запросы. Повторите позже." : $"GitHub • HTTP {(int)response.StatusCode}");
    }
    internal static bool TrustedRedirect(Uri uri) => uri is { IsAbsoluteUri:true, Scheme:"https", Port:443, UserInfo:"", Host:"release-assets.githubusercontent.com" or "objects.githubusercontent.com" };
    public static async Task<Release> Latest(bool previews, HttpClient transport = null)
    {
        using var limit = new CancellationTokenSource(15000);
        async Task<JsonDocument> Read(string suffix)
        {
            using var response = await Get(Api + suffix, limit.Token, transport: transport);
            await response.Content.LoadIntoBufferAsync(4_000_000, limit.Token);
            return JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(limit.Token));
        }
        using var stable = await Read("/latest");
        var result = Select(stable.RootElement, false);
        if (previews)
        {
            using var list = await Read("?per_page=100");
            foreach (var item in list.RootElement.EnumerateArray()) result = Select(item, true, result);
        }
        return result;
    }
    internal static string Checksum(string text, string digest)
    {
        var m = Regex.Match(text.Trim(), @"\A([a-fA-F0-9]{64})[ \t]+\*?" + Regex.Escape(Release.Asset) + @"\z");
        if (!m.Success || digest != null && !string.Equals("sha256:" + m.Groups[1].Value, digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Неверная контрольная сумма релиза");
        return m.Groups[1].Value.ToUpperInvariant();
    }
    internal static async Task Copy(Stream input, Stream output, long size, string expected, IProgress<long> progress, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[131072]; long count = 0;
        var watch = Stopwatch.StartNew();
        while (true)
        {
            int n = await input.ReadAsync(buffer, token);
            if (n == 0) break;
            if ((count += n) > size) throw new InvalidDataException("Превышен размер файла");
            hash.AppendData(buffer,0,n);
            await output.WriteAsync(buffer.AsMemory(0,n), token);
            if (watch.ElapsedMilliseconds >= 120) { progress?.Report(count); watch.Restart(); }
        }
        if (count != size) throw new EndOfStreamException("Загрузка прервана");
        if (Convert.ToHexString(hash.GetHashAndReset()) != expected) throw new InvalidDataException("SHA-256 не совпадает");
        progress?.Report(count);
    }
    public static async Task<string> Download(Release release, string path, IProgress<long> progress, CancellationToken token)
    {
        using var checksum = await Get(release.Url + ".sha256", token, true);
        await checksum.Content.LoadIntoBufferAsync(1024, token);
        string expected = Checksum(await checksum.Content.ReadAsStringAsync(token), release.Digest);
        using var response = await Get(release.Url, token, true);
        using var input = await response.Content.ReadAsStreamAsync(token);
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true);
        await Copy(input, output, release.Size, expected, progress, token);
        return expected;
    }
    public static void Validate(string path, string tag, string expected)
    {
        using var file = File.OpenRead(path);
        if (Convert.ToHexString(SHA256.HashData(file)) != expected || !Newer(tag, Core.Version)) throw new InvalidDataException("Файл изменён или версия устарела");
        var version = FileVersionInfo.GetVersionInfo(path);
        if (version.ProductVersion?.Split('+')[0] != tag[1..] || version.ProductName != "XPC Diagnostic")
            throw new InvalidDataException("Версия или продукт не совпадает с релизом");
        if (Signed(path) || Signed(Environment.ProcessPath)) VerifyTrust(path);
    }
    internal static bool Signed(string path)
    {
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        if (pe.PEHeaders.CoffHeader.Machine != Machine.Amd64) throw new InvalidDataException("Требуется EXE Windows x64");
        return pe.PEHeaders.PEHeader.CertificateTableDirectory.Size != 0;
    }
    [StructLayout(LayoutKind.Sequential)]
    unsafe struct TrustFile { public uint Size; public char* Path; public nint Handle, Subject; }
    [StructLayout(LayoutKind.Sequential)]
    unsafe struct TrustData
    {
        public uint Size; public nint Policy, Sip; public uint Ui, Revoke, Choice; public TrustFile* File;
        public uint Action; public nint State, Url; public uint Flags, Context; public nint Signature;
    }
    [DllImport("wintrust.dll", ExactSpelling=true)]
    static extern unsafe int WinVerifyTrust(nint hwnd, ref Guid action, ref TrustData data);
    static unsafe void VerifyTrust(string path)
    {
        Guid action = new("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
        fixed (char* name = path)
        {
            TrustFile file = new() { Size = (uint)sizeof(TrustFile), Path = name };
            TrustData data = new() { Size = (uint)sizeof(TrustData), Ui = 2, Revoke = 1, Choice = 1, File = &file, Flags = 0x80 };
            if (WinVerifyTrust(-1, ref action, ref data) != 0) throw new InvalidDataException("Windows не подтвердила цифровую подпись");
        }
    }
}

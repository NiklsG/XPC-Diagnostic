static class UpdateLog
{
    internal static readonly string FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XPC Diagnostic", "updates.log");
    static readonly object gate = new();
    public static void Write(string message)
    {
        if (typeof(UpdateLog).Assembly.GetName().Name != "XPC Diagnostic") return;
        try
        {
            lock (gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FileName));
                if (File.Exists(FileName) && new FileInfo(FileName).Length >= 256 * 1024)
                    File.Move(FileName, FileName + ".old", true);
                File.AppendAllText(FileName, $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}  {Core.Version}  {message}\r\n");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
    public static string Describe(Exception e) => e is System.Net.Http.HttpRequestException h && h.StatusCode != null
        ? $"HTTP {(int)h.StatusCode}" : e.GetType().Name;
}

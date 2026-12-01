using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32;

namespace Encoder.App;

internal sealed class ReleaseUpdate
{
    private const string Release =
        "https://github.com/TheGrifer1337/Encoder-by-Maximilian/releases/latest/download/";
    private const string Installer = "Encoder-by-Maximilian-Setup.exe";
    private const string RegistryKey =
        @"Software\Microsoft\Windows\CurrentVersion\Uninstall\EncoderByMaximilian";
    private static readonly HttpClient Http = new(new HttpClientHandler
    {
        AutomaticDecompression = DecompressionMethods.None
    }) { Timeout = TimeSpan.FromMinutes(8) };

    private string? pending;
    private byte[]? pendingHash;

    public bool IsReady => pending is not null;

    public async Task<string> Check(CancellationToken cancellation, IProgress<Version> progress)
    {
        string? download = null;
        try
        {
            using RegistryKey? registration = Registry.CurrentUser.OpenSubKey(RegistryKey);
            if (registration is null || registration.GetValue("InstallLocation") is not string install ||
                !string.Equals(Path.GetDirectoryName(Environment.ProcessPath), install, StringComparison.OrdinalIgnoreCase))
                return "Updates sind nach der Installation verfügbar.";
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(TimeSpan.FromMinutes(8));
            cancellation = timeout.Token;
            string cache = Path.Combine(Program.Data, "Updates");
            Directory.CreateDirectory(cache);
            foreach (string old in Directory.EnumerateFiles(cache, "Encoder-*.exe"))
                Delete(old);

            byte[] manifest = await ReadLimited("encoder-update.json", 2048, cancellation);
            byte[] signature = await ReadLimited("encoder-update.sig", 1024, cancellation);
            using var rsa = RSA.Create();
            using Stream keyStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Encoder.ReleasePublicKey")!;
            using var key = new StreamReader(keyStream);
            rsa.ImportFromPem(await key.ReadToEndAsync(cancellation));
            if (!rsa.VerifyData(manifest, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                return "Die Update-Signatur konnte nicht bestätigt werden.";

            using var document = JsonDocument.Parse(manifest);
            JsonElement metadata = document.RootElement;
            if (metadata.GetProperty("product").GetString() != Program.UpdateProduct ||
                !Version.TryParse(metadata.GetProperty("version").GetString(), out Version? version) ||
                version.Build < 0 || version.Revision != -1)
                return "Die Versionsdaten sind ungültig.";

            if (version <= new Version(Program.Version.Major, Program.Version.Minor, Program.Version.Build))
                return $"Version {Program.Version.ToString(3)} ist aktuell.";

            byte[] expected = Convert.FromHexString(metadata.GetProperty("sha256").GetString()!);
            long length = metadata.GetProperty("bytes").GetInt64();
            if (expected.Length != 32 || length is < 1024 or > 280_000_000)
                return "Die Update-Dateiangaben sind ungültig.";

            progress.Report(version);
            download = Path.Combine(cache, "Encoder-" + Guid.NewGuid().ToString("N") + ".exe");
            using (var response = await Http.GetAsync(Release + Installer, HttpCompletionOption.ResponseHeadersRead, cancellation))
            {
                response.EnsureSuccessStatusCode();
                using Stream source = await response.Content.ReadAsStreamAsync(cancellation);
                using var output = new FileStream(download, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    64 * 1024, useAsync: true);
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                byte[] buffer = new byte[64 * 1024];
                long total = 0;
                for (int count; (count = await source.ReadAsync(buffer, cancellation)) > 0;)
                {
                    total += count;
                    if (total > length)
                        return "Die Update-Datei ist größer als angegeben.";
                    hash.AppendData(buffer.AsSpan(0, count));
                    await output.WriteAsync(buffer.AsMemory(0, count), cancellation);
                }
                if (total != length || !CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), expected))
                    return "Die Update-Datei weicht von der signierten Version ab.";
                output.Flush(true);
            }
            cancellation.ThrowIfCancellationRequested();
            pendingHash = expected;
            pending = download;
            download = null;
            return $"Version {version} ist zur Installation bereit.";
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return "Auf GitHub ist noch kein signiertes Update verfügbar.";
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or CryptographicException or JsonException
            or FormatException or InvalidOperationException or KeyNotFoundException or OperationCanceledException
            or UnauthorizedAccessException)
        {
            return "Die Update-Prüfung ist momentan nicht verfügbar.";
        }
        finally
        {
            if (download is not null)
                Delete(download);
        }
    }

    public string? TakeReadyInstaller()
    {
        if (pending is null || pendingHash is null)
            return null;
        try
        {
            using var installer = File.OpenRead(pending);
            return CryptographicOperations.FixedTimeEquals(SHA256.HashData(installer), pendingHash) ? pending : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private static async Task<byte[]> ReadLimited(string name, int maximum, CancellationToken cancellation)
    {
        using var response = await Http.GetAsync(Release + name, HttpCompletionOption.ResponseHeadersRead, cancellation);
        response.EnsureSuccessStatusCode();
        using Stream source = await response.Content.ReadAsStreamAsync(cancellation);
        byte[] bytes = new byte[maximum + 1];
        int length = await source.ReadAtLeastAsync(bytes, bytes.Length, false, cancellation);
        if (length > maximum)
            throw new InvalidDataException("Die Update-Datei ist zu groß.");
        return bytes[..length];
    }

    private static void Delete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HePedalCurves;

internal sealed record ReleaseVersion(Version Version, long? Size, bool FromMirror = false)
{
    public string Tag => $"v{Version}";
    public string Installer => $"HePedalCurves-Setup-{Tag}.exe";
}

internal sealed class UpdateService(HttpClient client, string publicKey)
{
    public const string Repository = "BBin17/pedalshaper";
    public const string ReleasesUrl = "https://github.com/" + Repository + "/releases";
    public const string LicenseUrl = "https://github.com/" + Repository + "/blob/main/LICENSE";
    private const string MirrorRepository = "bbin17/pedalshaper-updates";
    private const string MirrorReleasesUrl = "https://gitee.com/" + MirrorRepository + "/releases";
    private const string Api = "https://api.github.com/repos/" + Repository + "/releases";
    private const string MirrorApi = "https://gitee.com/api/v5/repos/" + MirrorRepository + "/releases";
    private const string Manifest = "SHA256SUMS.txt";
    private const string Signature = "SHA256SUMS.sig";
    private const long MaxInstallerSize = 128 * 1024 * 1024;
    private static readonly HttpClient Shared = new(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(10) })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    public UpdateService() : this(Shared, ReadPublicKey()) { }

    public static Version CurrentVersion
    {
        get
        {
            var version = typeof(UpdateService).Assembly.GetName().Version!;
            return new Version(version.Major, version.Minor, version.Build);
        }
    }

    public async Task<ReleaseVersion?> CheckAsync(CancellationToken lifetime)
    {
        ReleaseVersion? primary;
        try
        {
            primary = await ReadReleaseAsync(Api + "/latest", false, lifetime);
        }
        catch (Exception ex) when (!lifetime.IsCancellationRequested && IsCheckFailure(ex))
        {
            return await ReadReleaseAsync(MirrorApi + "/latest", true, lifetime);
        }

        if (primary is not null) return primary;

        // The mirror may already have the release while GitHub still returns older metadata.
        try
        {
            return await ReadReleaseAsync(MirrorApi + "/latest", true, lifetime);
        }
        catch (Exception ex) when (!lifetime.IsCancellationRequested && IsCheckFailure(ex))
        {
            return null;
        }
    }

    private async Task<ReleaseVersion?> ReadReleaseAsync(string url, bool fromMirror, CancellationToken lifetime)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        using var response = await OpenAsync(url, limit.Token, revalidate: true);
        using var json = JsonDocument.Parse(await ReadSmallAsync(response, 1024 * 1024, limit.Token));
        var root = json.RootElement;
        var isDraft = fromMirror
            ? root.TryGetProperty("draft", out var draft) && draft.GetBoolean()
            : root.GetProperty("draft").GetBoolean();
        if (isDraft || root.GetProperty("prerelease").GetBoolean()) return null;

        var tag = root.GetProperty("tag_name").GetString();
        if (tag is null || !tag.StartsWith('v') || !Version.TryParse(tag.AsSpan(1), out var version) ||
            version.Build < 0 || version.Revision >= 0 || tag != $"v{version}")
            throw new InvalidDataException("Invalid release tag.");
        if (version <= CurrentVersion) return null;

        var expected = new ReleaseVersion(version, null, fromMirror);
        var assets = root.GetProperty("assets").EnumerateArray()
            .ToLookup(asset => asset.GetProperty("name").GetString(), StringComparer.Ordinal);
        if (assets[expected.Installer].Count() != 1 || assets[Manifest].Count() != 1 || assets[Signature].Count() != 1)
            throw new InvalidDataException("Release files missing or duplicated.");
        var installer = assets[expected.Installer].Single();
        // Gitee's release metadata omits sizes. Still enforce the download cap and signed hash.
        if (fromMirror && !installer.TryGetProperty("size", out _)) return expected;
        var size = installer.GetProperty("size").GetInt64();
        if (size is <= 0 or > MaxInstallerSize) throw new InvalidDataException("Invalid installer size.");
        return expected with { Size = size };
    }

    public async Task<string> DownloadAsync(ReleaseVersion release, IProgress<int> progress, CancellationToken lifetime)
    {
        if (release.Version <= CurrentVersion || release.Size is <= 0 or > MaxInstallerSize ||
            (release.Size is null && !release.FromMirror))
            throw new InvalidDataException("Invalid update.");

        if (release.FromMirror) return await DownloadFromAsync(release, progress, lifetime);
        try
        {
            return await DownloadFromAsync(release, progress, lifetime);
        }
        catch (Exception ex) when (!lifetime.IsCancellationRequested && IsSourceUnavailable(ex))
        {
            var mirror = await ReadReleaseAsync(MirrorApi + "/tags/" + release.Tag, true, lifetime);
            if (mirror is null || mirror.Version != release.Version ||
                (mirror.Size is long mirrorSize && mirrorSize != release.Size))
                throw new InvalidDataException("The mirror does not have the selected release.");

            progress.Report(0);
            return await DownloadFromAsync(mirror with { Size = release.Size }, progress, lifetime);
        }
    }

    private async Task<string> DownloadFromAsync(ReleaseVersion release, IProgress<int> progress, CancellationToken lifetime)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        var token = timeout.Token;
        var releases = release.FromMirror ? MirrorReleasesUrl : ReleasesUrl;
        var baseUrl = $"{releases}/download/{release.Tag}";
        using var manifestResponse = await OpenAsync($"{baseUrl}/{Manifest}", token);
        var manifest = await ReadSmallAsync(manifestResponse, 4096, token);
        using var signatureResponse = await OpenAsync($"{baseUrl}/{Signature}", token);
        var signature = await ReadSmallAsync(signatureResponse, 4096, token);
        using var rsa = RSA.Create();
        rsa.ImportFromPem(publicKey);
        if (!rsa.VerifyData(manifest, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
            throw new CryptographicException("The release signature is invalid.");

        var line = Encoding.ASCII.GetString(manifest).TrimEnd('\r', '\n');
        if (line.Length != 66 + release.Installer.Length ||
            !line.AsSpan(64).SequenceEqual($"  {release.Installer}"))
            throw new InvalidDataException("The signed manifest does not match the selected version.");
        var hash = Convert.FromHexString(line.AsSpan(0, 64));

        var folder = Directory.CreateTempSubdirectory("HePedalCurves-update-");
        var installer = Path.Combine(folder.FullName, release.Installer);
        var partial = installer + ".partial";
        try
        {
            using var response = await OpenAsync($"{baseUrl}/{release.Installer}", token);
            response.EnsureSuccessStatusCode();
            var advertisedSize = response.Content.Headers.ContentLength;
            if (advertisedSize > MaxInstallerSize)
                throw new InvalidDataException("The installer exceeds its download limit.");
            var progressSize = release.Size ?? advertisedSize;
            await using var source = await response.Content.ReadAsStreamAsync(token);
            using var downloadHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[65536];
            long total = 0;
            int lastPercent = -1;
            await using (var target = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
            {
                int received;
                while ((received = await source.ReadAsync(buffer.AsMemory(), token)) != 0)
                {
                    total += received;
                    if (total > (release.Size ?? MaxInstallerSize))
                        throw new InvalidDataException("The installer is larger than expected.");
                    downloadHash.AppendData(buffer, 0, received);
                    await target.WriteAsync(buffer.AsMemory(0, received), token);
                    if (progressSize is > 0)
                    {
                        var percent = (int)Math.Min(99, 100 * total / progressSize.Value);
                        if (percent != lastPercent)
                        {
                            progress.Report(percent);
                            lastPercent = percent;
                        }
                    }
                }
            }
            token.ThrowIfCancellationRequested();
            if (total == 0 || (release.Size is long size && total != size) ||
                !CryptographicOperations.FixedTimeEquals(downloadHash.GetHashAndReset(), hash))
                throw new CryptographicException("The downloaded installer failed verification.");
            File.Move(partial, installer);
            progress.Report(100);
            return installer;
        }
        catch
        {
            try { folder.Delete(true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    private static bool IsSourceUnavailable(Exception error) =>
        error is HttpRequestException or HttpIOException or OperationCanceledException;

    private static bool IsCheckFailure(Exception error) => IsSourceUnavailable(error) ||
        error is JsonException or InvalidDataException or KeyNotFoundException or InvalidOperationException;

    private async Task<HttpResponseMessage> OpenAsync(string url, CancellationToken token, bool revalidate = false)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd($"HePedalCurves/{CurrentVersion}");
        if (revalidate) request.Headers.CacheControl = new() { NoCache = true };
        return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
    }

    private static async Task<byte[]> ReadSmallAsync(HttpResponseMessage response, int maxBytes, CancellationToken token)
    {
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(token);
        using var output = new MemoryStream();
        var buffer = new byte[4096];
        int count;
        while ((count = await input.ReadAsync(buffer.AsMemory(), token)) != 0)
        {
            if (output.Length + count > maxBytes) throw new InvalidDataException("Release metadata exceeds its size limit.");
            output.Write(buffer, 0, count);
        }
        return output.ToArray();
    }

    private static string ReadPublicKey()
    {
        using var resource = typeof(UpdateService).Assembly.GetManifestResourceStream("HePedalCurves.UpdatePublicKey.pem")
            ?? throw new InvalidOperationException("Release public key missing.");
        using var reader = new StreamReader(resource);
        return reader.ReadToEnd();
    }
}

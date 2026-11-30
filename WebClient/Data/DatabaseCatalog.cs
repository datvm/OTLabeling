using System.Net.Http.Json;
using Microsoft.AspNetCore.Components.WebAssembly.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.JSInterop;

namespace WebClient.Data;

public sealed class DatabaseCatalog : IAsyncDisposable
{
#if DEBUG
    const string DefaultCatalogBaseUrl = "dev-db/";
#else
    const string DefaultCatalogBaseUrl = "https://datvm.github.io/OTLabelingDb/";
#endif

    readonly HttpClient http;
    readonly IConfiguration configuration;
    readonly TagCatalog tags;
    readonly TopicCatalog topics;
    readonly LabelingDatabase database;
    readonly DotNetObjectReference<DatabaseCatalog> self;
    Task? ready;

    public DatabaseCatalog(
        HttpClient http,
        IConfiguration configuration,
        TagCatalog tags,
        TopicCatalog topics,
        LabelingDatabase database)
    {
        this.http = http;
        this.configuration = configuration;
        this.tags = tags;
        this.topics = topics;
        this.database = database;
        self = DotNetObjectReference.Create(this);
    }

    public DatabaseManifest? Local { get; private set; }
    public DatabaseManifest? Remote { get; private set; }
    public bool IsOpen { get; private set; }
    public bool RemoteChecked { get; private set; }
    public bool IsBusy { get; private set; }
    public long ReceivedBytes { get; private set; }
    public long TotalBytes { get; private set; }
    public string? LocalError { get; private set; }
    public string? RemoteError { get; private set; }
    public int Percent => TotalBytes <= 0 ? 0 : (int)Math.Min(100, ReceivedBytes * 100 / TotalBytes);
    public bool UpdateAvailable => Local is not null && Remote is not null && Remote.Version > Local.Version;

    public event Action? Changed;

    public Task EnsureReadyAsync() => ready ??= InitializeAsync();

    public async Task DownloadAsync()
    {
        if (Remote is null)
            throw new InvalidOperationException("No catalog manifest is available.");
        if (IsBusy)
            return;

        Validate(Remote);
        IsBusy = true;
        ReceivedBytes = 0;
        TotalBytes = 0;
        Changed?.Invoke();
        try
        {
            var saved = await database.DownloadAsync(
                FileUri(DownloadName(Remote)).AbsoluteUri,
                Remote,
                self);
            Validate(saved);
            Local = saved;
            IsOpen = true;
            LocalError = null;
            tags.Reset();
            topics.Reset();
        }
        finally
        {
            IsBusy = false;
            ReceivedBytes = 0;
            TotalBytes = 0;
            Changed?.Invoke();
        }
    }

    public async Task RemoveAsync()
    {
        if (IsBusy)
            return;

        IsBusy = true;
        Changed?.Invoke();
        try
        {
            await database.RemoveAsync();
            Local = null;
            IsOpen = false;
            LocalError = null;
            tags.Reset();
            topics.Reset();
        }
        finally
        {
            IsBusy = false;
            Changed?.Invoke();
        }
    }

    [JSInvokable]
    public void Report(long received, long total)
    {
        ReceivedBytes = received;
        TotalBytes = total;
        Changed?.Invoke();
    }

    public ValueTask DisposeAsync()
    {
        self.Dispose();
        return ValueTask.CompletedTask;
    }

    async Task InitializeAsync()
    {
        try
        {
            Local = await database.OpenLocalAsync();
            IsOpen = Local is not null;
        }
        catch (Exception ex)
        {
            Local = null;
            IsOpen = false;
            LocalError = ex.Message;
        }

        await RefreshRemoteAsync();
    }

    async Task RefreshRemoteAsync()
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, FileUri("manifest.json"));
            request.SetBrowserRequestCache(BrowserRequestCache.NoStore);
            using var response = await http.SendAsync(request);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Could not load the catalog manifest ({(int)response.StatusCode}).");

            var manifest = await response.Content.ReadFromJsonAsync<DatabaseManifest>()
                ?? throw new InvalidOperationException("The catalog manifest is empty.");
            Validate(manifest);
            Remote = manifest;
            RemoteError = null;
        }
        catch (Exception ex)
        {
            Remote = null;
            RemoteError = ex.Message;
        }
        finally
        {
            RemoteChecked = true;
            Changed?.Invoke();
        }
    }

    Uri FileUri(string fileName)
    {
        var baseUrl = configuration["CatalogBaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl))
            baseUrl = DefaultCatalogBaseUrl;
        if (!baseUrl.EndsWith('/'))
            baseUrl += "/";

        return new Uri(http.BaseAddress!, baseUrl + fileName);
    }

    static string DownloadName(DatabaseManifest manifest) =>
        IsGzip(manifest) ? manifest.CompressedFile : manifest.File;

    static void Validate(DatabaseManifest manifest)
    {
        if (manifest.Version < 1)
            throw new InvalidOperationException("The catalog version must be 1 or greater.");
        if (!IsCatalogFile(manifest.File))
            throw new InvalidOperationException("The catalog file must be a .db or .sqlite file name.");

        var encoding = manifest.Encoding?.Trim() ?? "";
        if (encoding.Length == 0)
            return;
        if (!encoding.Equals("gzip", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The catalog compression must be gzip.");
        if (!IsGzipFile(manifest.CompressedFile))
            throw new InvalidOperationException("The compressed catalog file must be a .gz file name.");
        if (manifest.Bytes <= 0 || manifest.CompressedBytes <= 0)
            throw new InvalidOperationException("The catalog must include the compressed and database sizes.");
        if (!IsSha256(manifest.Sha256) || !IsSha256(manifest.CompressedSha256))
            throw new InvalidOperationException("The catalog hashes must be SHA-256.");
    }

    static bool IsGzip(DatabaseManifest manifest) =>
        string.Equals(manifest.Encoding?.Trim(), "gzip", StringComparison.OrdinalIgnoreCase);

    static bool IsCatalogFile(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name != Path.GetFileName(name))
            return false;

        return name.EndsWith(".sqlite", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".db", StringComparison.OrdinalIgnoreCase);
    }

    static bool IsGzipFile(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name != Path.GetFileName(name))
            return false;

        return name.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)
            && name.Length > ".gz".Length;
    }

    static bool IsSha256(string? value)
    {
        if (value is null || value.Length != 64)
            return false;

        foreach (var character in value)
        {
            var hex = character is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F';
            if (!hex)
                return false;
        }

        return true;
    }
}

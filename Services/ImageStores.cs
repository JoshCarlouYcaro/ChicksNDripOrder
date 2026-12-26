using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace ChicksNDrip.Services;

public interface IImageStore
{
    /// <summary>"Local disk" or "Supabase Storage".</summary>
    string Mode { get; }
    /// <summary>True when the Supabase key is a publishable / anon key.</summary>
    bool WrongKey { get; }
    Task<string> SaveAsync(IFormFile file, string extension);
    Task DeleteAsync(string imagePath);
}

public static class ImageValidator
{
    public const long MaxBytes = 5L * 1024 * 1024;
    private static readonly string[] Allowed = { ".jpg", ".jpeg", ".png", ".webp" };

    /// <summary>Returns null when the file is valid, otherwise an error message. extension is lowercase with dot.</summary>
    public static string Check(IFormFile file, out string extension)
    {
        extension = null;
        if (file == null || file.Length == 0) return null; // image is optional
        if (file.Length > MaxBytes) return "Image is too large. Maximum size is 5 MB.";

        var ext = Path.GetExtension(file.FileName ?? "").ToLowerInvariant();
        if (Array.IndexOf(Allowed, ext) < 0) return "Image must be a JPG, PNG or WEBP file.";
        var ct = (file.ContentType ?? "").ToLowerInvariant();
        if (!ct.StartsWith("image/")) return "The uploaded file is not an image.";

        var head = new byte[12];
        int read;
        using (var s = file.OpenReadStream())
        {
            read = s.Read(head, 0, head.Length);
        }
        if (read < 12) return "The uploaded file is not a valid image.";

        var isJpeg = head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF;
        var isPng = head[0] == 0x89 && head[1] == 0x50 && head[2] == 0x4E && head[3] == 0x47
                    && head[4] == 0x0D && head[5] == 0x0A && head[6] == 0x1A && head[7] == 0x0A;
        var isWebp = head[0] == 0x52 && head[1] == 0x49 && head[2] == 0x46 && head[3] == 0x46
                     && head[8] == 0x57 && head[9] == 0x45 && head[10] == 0x42 && head[11] == 0x50;

        if ((ext == ".jpg" || ext == ".jpeg") && !isJpeg) return "The file content is not a valid JPEG image.";
        if (ext == ".png" && !isPng) return "The file content is not a valid PNG image.";
        if (ext == ".webp" && !isWebp) return "The file content is not a valid WEBP image.";

        extension = ext == ".jpeg" ? ".jpg" : ext;
        return null;
    }
}

public class LocalImageStore : IImageStore
{
    public const string UrlPrefix = "/uploads/products/";
    private readonly string _dir;

    public LocalImageStore(string directory)
    {
        _dir = directory;
        Directory.CreateDirectory(_dir);
    }

    public string Mode => "Local disk";
    public bool WrongKey => false;

    public async Task<string> SaveAsync(IFormFile file, string extension)
    {
        var name = Guid.NewGuid().ToString("N") + extension;
        var full = Path.Combine(_dir, name);
        using (var fs = new FileStream(full, FileMode.Create, FileAccess.Write))
        {
            await file.CopyToAsync(fs);
        }
        return UrlPrefix + name;
    }

    public Task DeleteAsync(string imagePath)
    {
        if (string.IsNullOrEmpty(imagePath) || !imagePath.StartsWith(UrlPrefix)) return Task.CompletedTask;
        var name = Path.GetFileName(imagePath);
        if (string.IsNullOrEmpty(name)) return Task.CompletedTask;
        try
        {
            var full = Path.Combine(_dir, name);
            if (File.Exists(full)) File.Delete(full);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return Task.CompletedTask;
    }
}

public class SupabaseImageStore : IImageStore
{
    private readonly string _url;
    private readonly string _key;
    private readonly string _bucket;
    private readonly HttpClient _http;
    private readonly LocalImageStore _local;
    private readonly ILogger _log;
    private bool _bucketChecked;
    private readonly object _lock = new object();

    public SupabaseImageStore(string url, string key, string bucket, LocalImageStore local, ILogger log)
    {
        _url = url.TrimEnd('/');
        _key = key.Trim();
        _bucket = string.IsNullOrWhiteSpace(bucket) ? "product-images" : bucket.Trim();
        _local = local;
        _log = log;
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(40) };
        WrongKey = DetectWrongKey(_key);
    }

    public string Mode => "Supabase Storage";
    public bool WrongKey { get; private set; }

    private static bool DetectWrongKey(string key)
    {
        if (key.StartsWith("sb_publishable_", StringComparison.OrdinalIgnoreCase)) return true;
        if (!key.StartsWith("eyJ")) return false;
        try
        {
            var parts = key.Split('.');
            if (parts.Length < 2) return false;
            var p = parts[1].Replace('-', '+').Replace('_', '/');
            switch (p.Length % 4)
            {
                case 2: p += "=="; break;
                case 3: p += "="; break;
            }
            var json = Encoding.UTF8.GetString(Convert.FromBase64String(p));
            return json.Contains("\"role\":\"anon\"");
        }
        catch (Exception)
        {
            return false;
        }
    }

    private HttpRequestMessage Req(HttpMethod method, string url)
    {
        var r = new HttpRequestMessage(method, url);
        r.Headers.TryAddWithoutValidation("apikey", _key);
        if (_key.StartsWith("eyJ")) r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _key);
        return r;
    }

    private const string WrongKeyMessage =
        "Supabase rejected the upload (row-level security). The key in SUPABASE_SERVICE_KEY is a publishable/anon key. " +
        "Use the SECRET key (sb_secret_...) or the legacy service_role key instead.";

    private async Task EnsureBucketAsync()
    {
        if (_bucketChecked) return;
        try
        {
            var r = Req(HttpMethod.Post, _url + "/storage/v1/bucket");
            var body = JsonSerializer.Serialize(new { id = _bucket, name = _bucket, @public = true });
            r.Content = new StringContent(body, Encoding.UTF8, "application/json");
            using var resp = await _http.SendAsync(r);
            // 200 created, 400/409 already exists - both fine
            _bucketChecked = true;
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Could not verify Supabase bucket");
        }
    }

    public async Task<string> SaveAsync(IFormFile file, string extension)
    {
        if (WrongKey) throw new InvalidOperationException(WrongKeyMessage);
        await EnsureBucketAsync();
        var name = Guid.NewGuid().ToString("N") + extension;
        var r = Req(HttpMethod.Post, _url + "/storage/v1/object/" + _bucket + "/" + name);
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var content = new ByteArrayContent(ms.ToArray());
        content.Headers.ContentType = new MediaTypeHeaderValue(extension == ".png" ? "image/png" : extension == ".webp" ? "image/webp" : "image/jpeg");
        r.Content = content;
        r.Headers.TryAddWithoutValidation("x-upsert", "false");
        using var resp = await _http.SendAsync(r);
        if (!resp.IsSuccessStatusCode)
        {
            var text = await resp.Content.ReadAsStringAsync();
            _log.LogWarning("Supabase upload failed {Status}: {Body}", (int)resp.StatusCode, text);
            if (text.IndexOf("row-level security", StringComparison.OrdinalIgnoreCase) >= 0)
                throw new InvalidOperationException(WrongKeyMessage);
            throw new InvalidOperationException("Image upload to Supabase failed (HTTP " + (int)resp.StatusCode + ").");
        }
        return _url + "/storage/v1/object/public/" + _bucket + "/" + name;
    }

    public async Task DeleteAsync(string imagePath)
    {
        if (string.IsNullOrEmpty(imagePath)) return;
        if (imagePath.StartsWith(LocalImageStore.UrlPrefix))
        {
            await _local.DeleteAsync(imagePath);
            return;
        }
        var prefix = _url + "/storage/v1/object/public/" + _bucket + "/";
        if (!imagePath.StartsWith(prefix)) return;
        var file = imagePath.Substring(prefix.Length);
        if (string.IsNullOrEmpty(file)) return;
        try
        {
            var r = Req(HttpMethod.Delete, _url + "/storage/v1/object/" + _bucket);
            r.Content = new StringContent(JsonSerializer.Serialize(new { prefixes = new[] { file } }), Encoding.UTF8, "application/json");
            using var resp = await _http.SendAsync(r);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Supabase image delete failed");
        }
    }
}

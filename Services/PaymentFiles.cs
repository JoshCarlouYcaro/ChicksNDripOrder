namespace ChicksNDrip.Services;

public class PaymentFiles
{
    public const string UrlPrefix = "/uploads/payments/";
    private readonly string _dir;
    private readonly IImageStore _store;

    public PaymentFiles(string directory, IImageStore store)
    {
        _dir = directory;
        _store = store;
        Directory.CreateDirectory(_dir);
    }

    private bool UseSupabase { get { return _store != null && _store.Mode == "Supabase Storage"; } }

    public async Task<string> SaveAsync(IFormFile file, string extension, string prefix)
    {
        if (UseSupabase) return await _store.SaveAsync(file, extension);

        var name = prefix + Guid.NewGuid().ToString("N") + extension;
        var full = Path.Combine(_dir, name);
        using (var fs = new FileStream(full, FileMode.Create, FileAccess.Write))
        {
            await file.CopyToAsync(fs);
        }
        return UrlPrefix + name;
    }

    public void Delete(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        if (!path.StartsWith(UrlPrefix))
        {
            if (UseSupabase) _ = _store.DeleteAsync(path);
            return;
        }
        var name = Path.GetFileName(path);
        if (string.IsNullOrEmpty(name)) return;
        try
        {
            var full = Path.Combine(_dir, name);
            if (File.Exists(full)) File.Delete(full);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
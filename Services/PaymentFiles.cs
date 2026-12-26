namespace ChicksNDrip.Services;

/// <summary>
/// Stores payment images (account QR codes and customer receipts) in wwwroot/uploads/payments.
/// File names are random GUIDs, so a receipt link cannot be guessed.
/// </summary>
public class PaymentFiles
{
    public const string UrlPrefix = "/uploads/payments/";
    private readonly string _dir;

    public PaymentFiles(string directory)
    {
        _dir = directory;
        Directory.CreateDirectory(_dir);
    }

    public async Task<string> SaveAsync(IFormFile file, string extension, string prefix)
    {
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
        if (string.IsNullOrEmpty(path) || !path.StartsWith(UrlPrefix)) return;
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

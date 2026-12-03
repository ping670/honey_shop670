namespace pcheli_diplomenproekt.Services;

public record ChatFile(string StoredName, string OriginalName, string ContentType, string Kind, long Size);

/// <summary>
/// Прикачени файлове в чата: снимки, гласови съобщения и документи до 10 МБ. Пазят се извън wwwroot (App_Data/chat),
/// за да са достъпни само през API-то след проверка на достъпа до разговора.
/// Снимките и аудиото се разпознават по съдържанието; документите – по разрешено разширение и се свалят, а не се отварят.
/// </summary>
public class ChatFileStore
{
    public const long MaxBytes = 10 * 1024 * 1024;
    public const string Image = "image";
    public const string Audio = "audio";
    public const string Document = "file";

    private static readonly string[] Documents = { ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".odt", ".ods", ".txt", ".csv", ".zip" };

    private readonly string _root;
    public ChatFileStore(IWebHostEnvironment env) : this(Path.Combine(env.ContentRootPath, "App_Data", "chat")) { }
    public ChatFileStore(string root) => _root = root;

    /// <summary>Определя вида на файла; null = неразрешен.</summary>
    public static (string Extension, string ContentType, string Kind)? Detect(ReadOnlySpan<byte> h, string fileName, string? declaredType)
    {
        var image = UploadService.DetectExtension(h);
        if (image != null) return (image, image == ".jpg" ? "image/jpeg" : "image/" + image[1..], Image);
        if (h.StartsWith("GIF87a"u8) || h.StartsWith("GIF89a"u8)) return (".gif", "image/gif", Image);

        // WebM и MP4 са и видео формати – приемаме ги само когато браузърът ги изпраща като аудио (запис от микрофона)
        var saysAudio = declaredType?.StartsWith("audio/", StringComparison.OrdinalIgnoreCase) == true;
        if (saysAudio && h.StartsWith(new byte[] { 0x1A, 0x45, 0xDF, 0xA3 })) return (".webm", "audio/webm", Audio);
        if (saysAudio && h.Length >= 8 && h[4..8].SequenceEqual("ftyp"u8)) return (".m4a", "audio/mp4", Audio);
        if (h.StartsWith("OggS"u8)) return (".ogg", "audio/ogg", Audio);
        if (h.StartsWith("ID3"u8)) return (".mp3", "audio/mpeg", Audio);
        if (h.Length >= 12 && h.StartsWith("RIFF"u8) && h[8..12].SequenceEqual("WAVE"u8)) return (".wav", "audio/wav", Audio);

        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return Documents.Contains(ext) ? (ext, "application/octet-stream", Document) : null;
    }

    public async Task<ChatFile> SaveAsync(IFormFile file, CancellationToken ct = default)
    {
        if (file.Length == 0) throw new BusinessException("Файлът е празен.");
        if (file.Length > MaxBytes) throw new BusinessException("Файлът е твърде голям (максимум 10 МБ).", StatusCodes.Status413PayloadTooLarge);

        var header = new byte[12];
        int read;
        await using (var s = file.OpenReadStream())
            read = await s.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, ct);

        // името се ползва само за показване и сваляне; на диска файлът е с генерирано от сървъра име
        var original = Path.GetFileName((file.FileName ?? string.Empty).Replace('\\', '/')).Trim();
        var type = Detect(header.AsSpan(0, read), original, file.ContentType)
                   ?? throw new BusinessException("Този вид файл не е позволен. Позволени са снимки, аудио, PDF, Word, Excel, TXT, CSV и ZIP.");
        if (original.Length == 0) original = "file" + type.Extension;
        if (original.Length > 150) original = original[..(150 - type.Extension.Length)] + type.Extension;

        Directory.CreateDirectory(_root);
        var stored = Guid.NewGuid().ToString("N") + type.Extension;
        await using (var target = File.Create(Path.Combine(_root, stored)))
            await file.CopyToAsync(target, ct);
        return new ChatFile(stored, original, type.ContentType, type.Kind, file.Length);
    }

    public string? PathOf(string? storedName)
    {
        if (string.IsNullOrEmpty(storedName)) return null;
        var path = Path.Combine(_root, Path.GetFileName(storedName));
        return File.Exists(path) ? path : null;
    }

    public void Delete(string? storedName)
    {
        var path = PathOf(storedName);
        if (path is null) return;
        try { File.Delete(path); }
        catch (IOException) { /* файлът се чете в момента – остава на диска, но вече не е достъпен */ }
    }
}

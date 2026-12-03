using System.ComponentModel.DataAnnotations;

namespace pcheli_diplomenproekt.Models;

/// <summary>Съобщение в общия чат на пчеларите и администраторите (недостъпен за клиенти и гости).</summary>
public class ChatMessage
{
    public int Id { get; set; }

    [Required, MaxLength(450)] public string UserId { get; set; } = string.Empty;

    /// <summary>Името, което се показва към съобщението (име на пчелин или на администратор).</summary>
    [Required, MaxLength(100)] public string AuthorName { get; set; } = string.Empty;

    public bool IsAdmin { get; set; }

    /// <summary>NULL = общият чат; иначе лична кореспонденция между администратор и този пчелар.</summary>
    public int? BeekeeperId { get; set; }

    [Required, MaxLength(1000)] public string Text { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Кога авторът последно е коригирал съобщението.</summary>
    public DateTime? EditedAt { get; set; }

    /// <summary>Кога другата страна (администратор или пчелар) го е видяла.</summary>
    public DateTime? ReadAt { get; set; }

    // Прикачен файл (най-много един на съобщение); самият файл е на диска, вж. ChatFileStore
    [MaxLength(10)] public string? AttachmentKind { get; set; }
    [MaxLength(150)] public string? AttachmentName { get; set; }
    [MaxLength(60)] public string? AttachmentStoredName { get; set; }
    [MaxLength(80)] public string? AttachmentContentType { get; set; }
    public long? AttachmentSize { get; set; }
}

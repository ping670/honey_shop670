using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using pcheli_diplomenproekt.Data;
using pcheli_diplomenproekt.Models;
using pcheli_diplomenproekt.Services;

namespace pcheli_diplomenproekt.Controllers;

public record ChatMessageDto(int Id, string AuthorName, bool IsAdmin, bool Mine, string Text, DateTime CreatedAt,
    DateTime? EditedAt, DateTime? ReadAt, string? AttachmentKind, string? AttachmentName, long? AttachmentSize);
public class ChatSendDto
{
    public string? Text { get; set; }
    public int? Thread { get; set; }
    public IFormFile? File { get; set; }
}
public record ChatThreadDto(int Thread, int UpTo = 0);
/// <summary>Промените след зареждането: останалите (неизтрити) съобщения, коригираните, прочетените мои и кой пише.</summary>
public record ChatStateDto(List<int> Ids, List<ChatMessageDto> Edited, List<int> Read, string? Typing);
public record ChatContactDto(int Id, string ApiaryName, string FullName, string Region, string City, bool HasAccount,
    string? LastText, DateTime? LastAt, int Messages);
public record ChatStockDto(string Product, string Type, string Label, int Stock, bool Low);
public record ChatOrderDto(string OrderNumber, DateTime CreatedAt, string Status, string PaymentStatus, string Courier, string DeliveryCity,
    decimal Amount, string Items);
public record ChatOverviewDto(int Id, string ApiaryName, string FullName, decimal Revenue, decimal Collected, decimal Awaiting,
    decimal Costs, int OrdersCount, int OpenOrders, int HoneyStock, List<ChatStockDto> Stock, List<ChatOrderDto> Orders);

/// <summary>
/// Чат само за пчелари и администратори. Клиентите и нелогнатите получават 403/401.
/// лични разговори (thread = id на пчелина) са само между администратор и съответния пчелар.„лични“ разговори (thread = id на пчелина) са само между администратор и съответния пчелар.
/// Администраторът вижда и обобщение за пчелина: поръчки, пари и наличности. Клиентът проверява периодично (без SignalR).
/// </summary>
[ApiController]
[Authorize(Roles = DbInitializer.BeekeeperRole + "," + DbInitializer.AdminRole)]
[Route("api/chat")]
public class ChatController : ControllerBase
{
    private const int MaxLength = 1000;
    private const long MaxRequestBytes = ChatFileStore.MaxBytes + 64 * 1024;
    private static readonly TimeSpan TypingLifetime = TimeSpan.FromSeconds(5);
    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly IBeekeeperService _beekeepers;

    private readonly INotificationService _notify;
    private readonly IConfiguration _config;

    private readonly ChatFileStore _files;
    private readonly IMemoryCache _cache;

    public ChatController(ApplicationDbContext db, UserManager<ApplicationUser> users, IBeekeeperService beekeepers,
        INotificationService notify, IConfiguration config, ChatFileStore files, IMemoryCache cache)
    {
        _db = db; _users = users; _beekeepers = beekeepers; _notify = notify; _config = config;
        _files = files; _cache = cache;
    }

    // „Пише…“ е краткотрайно състояние и се пази само в паметта, по разговор и страна (администратор / пчелар)
    private static string TypingKey(int thread, bool adminSide) => $"chat-typing:{thread}:{adminSide}";

    private static ChatMessageDto ToDto(ChatMessage m, string me) => new(m.Id, m.AuthorName, m.IsAdmin, m.UserId == me, m.Text,
        Utc(m.CreatedAt), Utc(m.EditedAt), Utc(m.ReadAt), m.AttachmentKind, m.AttachmentName, m.AttachmentSize);

    // базата връща датите без часова зона, а браузърът трябва да знае, че са UTC
    private static DateTime Utc(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc);
    private static DateTime? Utc(DateTime? d) => d is { } v ? Utc(v) : null;

    private static string Preview(ChatMessage m) => m.Text.Length > 0 ? m.Text : m.AttachmentKind switch
    {
        ChatFileStore.Image => "📷 Снимка",
        ChatFileStore.Audio => "🎤 Гласово съобщение",
        _ => "📎 " + m.AttachmentName
    };

    private static string CheckText(string? value, bool hasAttachment)
    {
        var text = (value ?? string.Empty).Trim().ReplaceLineEndings("\n");
        if (text.Length == 0 && !hasAttachment) throw new BusinessException("Съобщението е празно.");
        if (text.Length > MaxLength) throw new BusinessException($"Съобщението е твърде дълго (най-много {MaxLength} знака).");
        return text;
    }

    private static void Attach(ChatMessage m, ChatFile f)
    {
        m.AttachmentKind = f.Kind; m.AttachmentName = f.OriginalName; m.AttachmentStoredName = f.StoredName;
        m.AttachmentContentType = f.ContentType; m.AttachmentSize = f.Size;
    }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)
                             ?? throw new BusinessException("Нужен е вход.", StatusCodes.Status401Unauthorized);
    private bool IsAdmin => User.IsInRole(DbInitializer.AdminRole);

    /// <summary>Админът има достъп до всеки личен разговор, пчеларят – само до своя.</summary>
    private async Task EnsureThreadAccessAsync(int? thread)
    {
        if (thread is null || IsAdmin) return;
        var mine = await _beekeepers.GetIdByUserAsync(UserId);
        if (mine != thread) throw new BusinessException("Нямате достъп до този разговор.", StatusCodes.Status403Forbidden);
    }

    // GET api/chat?thread=5&after=123 – последните 100 съобщения или само по-новите от „after“
    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] int? thread, [FromQuery] int after = 0, CancellationToken ct = default)
    {
        if (thread is null) throw new BusinessException("Изберете разговор.");
        await EnsureThreadAccessAsync(thread);
        var me = UserId;
        var q = _db.ChatMessages.AsNoTracking().Where(m => m.BeekeeperId == thread && m.Id > after);
        var items = after > 0
            ? await q.OrderBy(m => m.Id).Take(200).ToListAsync(ct)
            : (await q.OrderByDescending(m => m.Id).Take(100).ToListAsync(ct)).AsEnumerable().Reverse().ToList();
        return Ok(items.Select(m => ToDto(m, me)));
    }

    // POST api/chat (multipart/form-data: thread, text и/или file)
    [HttpPost]
    [EnableRateLimiting("api")]
    [RequestSizeLimit(MaxRequestBytes)]
    public async Task<IActionResult> Send([FromForm] ChatSendDto dto, CancellationToken ct)
    {
        var text = CheckText(dto.Text, dto.File != null);
        if (dto.Thread is null) throw new BusinessException("Изберете разговор.");
        await EnsureThreadAccessAsync(dto.Thread);
        if (!await _db.Beekeepers.AnyAsync(b => b.Id == dto.Thread, ct))
            throw new BusinessException("Пчеларят не е намерен.", StatusCodes.Status404NotFound);

        var userId = UserId;
        var user = await _users.FindByIdAsync(userId)
                   ?? throw new BusinessException("Нужен е вход.", StatusCodes.Status401Unauthorized);
        var isAdmin = IsAdmin;

        // Пчеларят се представя с името на пчелина си, администраторът – с името си
        var apiary = isAdmin ? null : await _db.Beekeepers.AsNoTracking()
            .Where(b => b.UserId == userId).Select(b => b.ApiaryName).FirstOrDefaultAsync(ct);
        var name = !string.IsNullOrWhiteSpace(apiary) ? apiary
                 : !string.IsNullOrWhiteSpace(user.FullName) ? user.FullName
                 : "Потребител";

        var msg = new ChatMessage { UserId = userId, AuthorName = name, IsAdmin = isAdmin, Text = text, BeekeeperId = dto.Thread };
        if (dto.File != null) Attach(msg, await _files.SaveAsync(dto.File, ct));
        _db.ChatMessages.Add(msg);
        try { await _db.SaveChangesAsync(ct); }
        catch { _files.Delete(msg.AttachmentStoredName); throw; }
        _cache.Remove(TypingKey(dto.Thread.Value, isAdmin));

        // известие по имейл до получателя: от администратор – до пчеларя, от пчелар – до администратора
        var to = isAdmin
            ? await _db.Beekeepers.AsNoTracking().Where(b => b.Id == dto.Thread).Select(b => b.Email).FirstOrDefaultAsync(ct)
            : _config["Shop:ContactEmail"] ?? _config["Admin:Email"];
        if (!string.IsNullOrWhiteSpace(to)) _notify.ChatReceived(to, name, Preview(msg));

        return Ok(ToDto(msg, userId));
    }

    // PUT api/chat/5 – само авторът коригира текста и/или заменя прикачения файл
    [HttpPut("{id:int}")]
    [EnableRateLimiting("api")]
    [RequestSizeLimit(MaxRequestBytes)]
    public async Task<IActionResult> Edit(int id, [FromForm] ChatSendDto dto, CancellationToken ct)
    {
        var msg = await _db.ChatMessages.FindAsync(new object[] { id }, ct)
                  ?? throw new BusinessException("Съобщението не е намерено.", StatusCodes.Status404NotFound);
        await EnsureThreadAccessAsync(msg.BeekeeperId);
        if (msg.UserId != UserId)
            throw new BusinessException("Можете да коригирате само свои съобщения.", StatusCodes.Status403Forbidden);

        var text = CheckText(dto.Text, dto.File != null || msg.AttachmentKind != null);
        if (text == msg.Text && dto.File == null) return Ok(ToDto(msg, UserId));

        var oldFile = msg.AttachmentStoredName;
        if (dto.File != null) Attach(msg, await _files.SaveAsync(dto.File, ct));
        msg.Text = text;
        msg.EditedAt = DateTime.UtcNow;
        msg.ReadAt = null; // новата версия още не е видяна
        try { await _db.SaveChangesAsync(ct); }
        catch { if (msg.AttachmentStoredName != oldFile) _files.Delete(msg.AttachmentStoredName); throw; }
        if (msg.AttachmentStoredName != oldFile) _files.Delete(oldFile);
        return Ok(ToDto(msg, UserId));
    }

    // GET api/chat/5/file – прикаченият файл, само за участник в разговора
    [HttpGet("{id:int}/file")]
    public async Task<IActionResult> Attachment(int id, CancellationToken ct)
    {
        var msg = await _db.ChatMessages.AsNoTracking().FirstOrDefaultAsync(m => m.Id == id, ct);
        if (msg is not null) await EnsureThreadAccessAsync(msg.BeekeeperId);
        var path = _files.PathOf(msg?.AttachmentStoredName)
                   ?? throw new BusinessException("Файлът не е намерен.", StatusCodes.Status404NotFound);
        Response.Headers.CacheControl = "private, no-cache";
        // документите се свалят; снимките и аудиото се показват в страницата
        return msg!.AttachmentKind == ChatFileStore.Document
            ? PhysicalFile(path, msg.AttachmentContentType!, msg.AttachmentName)
            : PhysicalFile(path, msg.AttachmentContentType!, enableRangeProcessing: true);
    }

    // POST api/chat/read – видях съобщенията на другата страна до „upTo“ включително
    [HttpPost("read")]
    public async Task<IActionResult> MarkRead([FromBody] ChatThreadDto dto, CancellationToken ct)
    {
        await EnsureThreadAccessAsync(dto.Thread);
        var adminSide = IsAdmin;
        var now = DateTime.UtcNow;
        await _db.ChatMessages
            .Where(m => m.BeekeeperId == dto.Thread && m.Id <= dto.UpTo && m.IsAdmin != adminSide && m.ReadAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.ReadAt, now), ct);
        return NoContent();
    }

    // POST api/chat/typing – „пиша в момента“ (изтича след няколко секунди)
    [HttpPost("typing")]
    public async Task<IActionResult> Typing([FromBody] ChatThreadDto dto)
    {
        await EnsureThreadAccessAsync(dto.Thread);
        var adminSide = IsAdmin;
        var name = adminSide ? "Администратор"
            : await _db.Beekeepers.AsNoTracking().Where(b => b.Id == dto.Thread).Select(b => b.ApiaryName).FirstOrDefaultAsync() ?? "Пчелар";
        _cache.Set(TypingKey(dto.Thread, adminSide), name, TypingLifetime);
        return NoContent();
    }

    // GET api/chat/state?thread=5&from=120
    [HttpGet("state")]
    public async Task<IActionResult> State([FromQuery] int thread, [FromQuery] int from = 0, CancellationToken ct = default)
    {
        await EnsureThreadAccessAsync(thread);
        var me = UserId;
        var q = _db.ChatMessages.AsNoTracking().Where(m => m.BeekeeperId == thread && m.Id >= from);
        var ids = await q.Select(m => m.Id).ToListAsync(ct);
        var edited = await q.Where(m => m.EditedAt != null).ToListAsync(ct);
        var read = await q.Where(m => m.UserId == me && m.ReadAt != null).Select(m => m.Id).ToListAsync(ct);
        return Ok(new ChatStateDto(ids, edited.Select(m => ToDto(m, me)).ToList(), read,
            _cache.Get<string>(TypingKey(thread, !IsAdmin))));
    }

    // DELETE api/chat/5 – автор или администратор
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var msg = await _db.ChatMessages.FindAsync(new object[] { id }, ct);
        if (msg is null) return NoContent();
        if (msg.UserId != UserId && !IsAdmin)
            throw new BusinessException("Нямате право да изтриете това съобщение.", StatusCodes.Status403Forbidden);
        _db.ChatMessages.Remove(msg);
        await _db.SaveChangesAsync(ct);
        _files.Delete(msg.AttachmentStoredName);
        return NoContent();
    }

    // GET api/chat/contacts – администраторът получава всички пчелари; пчеларят – само своя разговор с администратор
    [HttpGet("contacts")]
    public async Task<IActionResult> Contacts(CancellationToken ct)
    {
        var q = _db.Beekeepers.AsNoTracking().Include(b => b.Region).AsQueryable();
        if (!IsAdmin)
        {
            var mine = await _beekeepers.GetIdByUserAsync(UserId)
                       ?? throw new BusinessException("Акаунтът ви не е свързан с пчелин. Свържете се с администратор.", StatusCodes.Status403Forbidden);
            q = q.Where(b => b.Id == mine);
        }
        var bks = await q.OrderBy(b => b.ApiaryName).ToListAsync(ct);
        var ids = bks.Select(b => b.Id).ToList();
        var stats = (await _db.ChatMessages.AsNoTracking().Where(m => m.BeekeeperId != null && ids.Contains(m.BeekeeperId!.Value))
            .GroupBy(m => m.BeekeeperId!.Value)
            .Select(g => new { Id = g.Key, Count = g.Count(), At = g.Max(m => m.CreatedAt) }).ToListAsync(ct)).ToDictionary(x => x.Id);
        var lastTexts = new Dictionary<int, string>();
        foreach (var s in stats.Values)
        {
            var last = Preview(await _db.ChatMessages.AsNoTracking().Where(m => m.BeekeeperId == s.Id).OrderByDescending(m => m.Id)
                .FirstAsync(ct));
            lastTexts[s.Id] = last.Length > 60 ? last[..60] + "…" : last;
        }
        return Ok(bks.Select(b => new ChatContactDto(b.Id, b.ApiaryName, b.FullName, b.Region?.Name ?? string.Empty, b.CityOrVillage,
                b.UserId != null, lastTexts.GetValueOrDefault(b.Id), stats.TryGetValue(b.Id, out var st) ? st.At : null, stats.TryGetValue(b.Id, out var st2) ? st2.Count : 0))
            .OrderByDescending(c => c.LastAt ?? DateTime.MinValue).ThenBy(c => c.ApiaryName));
    }

    // GET api/chat/overview/5 – само за администратори: поръчки, пари и наличности на пчелина
    [HttpGet("overview/{beekeeperId:int}")]
    [Authorize(Roles = DbInitializer.AdminRole)]
    public async Task<IActionResult> Overview(int beekeeperId, CancellationToken ct)
    {
        var bk = await _db.Beekeepers.AsNoTracking().FirstOrDefaultAsync(b => b.Id == beekeeperId, ct)
                 ?? throw new BusinessException("Пчеларят не е намерен.", StatusCodes.Status404NotFound);

        var products = await _db.Products.AsNoTracking().Include(p => p.Variants).Where(p => p.BeekeeperId == beekeeperId).ToListAsync(ct);
        var ids = products.Select(p => p.Id).ToHashSet();
        var stock = products.SelectMany(p => p.Variants.Select(v => new ChatStockDto(p.Name, p.Type, v.Label, v.StockQuantity,
            v.StockQuantity <= ProductService.LowStockThreshold))).OrderBy(s => s.Stock).ToList();
        var honeyStock = products.Where(p => p.Type == "Мед").SelectMany(p => p.Variants).Sum(v => v.StockQuantity);

        var orders = await _db.Orders.AsNoTracking().Include(o => o.Items)
            .Where(o => o.Items.Any(i => ids.Contains(i.ProductId)))
            .OrderByDescending(o => o.CreatedAt).Take(500).ToListAsync(ct);

        decimal Amount(Order o) => o.Items.Where(i => ids.Contains(i.ProductId)).Sum(i => i.TotalPrice);
        bool Cod(Order o) => o.PaymentStatus == "Наложен платеж";
        var live = orders.Where(o => o.Status != OrderService.Cancelled && o.PaymentStatus != StripePaymentService.Failed).ToList();
        var collected = live.Where(o => o.PaymentStatus == StripePaymentService.Paid || (Cod(o) && o.Status == "Доставена")).Sum(Amount);
        var awaiting = live.Where(o => o.PaymentStatus == StripePaymentService.Pending || (Cod(o) && o.Status != "Доставена")).Sum(Amount);
        // Разходи (по поръчки само с артикули на този пчелар): дадени отстъпки и платена доставка
        var costs = live.Where(o => o.Items.All(i => ids.Contains(i.ProductId))).Sum(o => o.DiscountAmount + o.ShippingAmount);

        var recent = orders.Take(15).Select(o => new ChatOrderDto(o.OrderNumber, o.CreatedAt, o.Status, o.PaymentStatus, o.Courier, o.DeliveryCity,
            Amount(o), string.Join(", ", o.Items.Where(i => ids.Contains(i.ProductId)).Select(i => $"{i.Quantity}× {i.ProductName} ({i.Weight})")))).ToList();

        return Ok(new ChatOverviewDto(bk.Id, bk.ApiaryName, bk.FullName, live.Sum(Amount), collected, awaiting, costs, live.Count,
            orders.Count(o => o.Status != "Доставена" && o.Status != OrderService.Cancelled), honeyStock, stock, recent));
    }
}

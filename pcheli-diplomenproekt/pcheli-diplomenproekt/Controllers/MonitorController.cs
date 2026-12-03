using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using pcheli_diplomenproekt.Data;
using pcheli_diplomenproekt.Services;

namespace pcheli_diplomenproekt.Controllers;

public record MonitorMoneyDto(decimal Revenue, decimal Collected, decimal Awaiting, decimal Shipping);
public record MonitorDeliveryDto(int Accepted, int Processing, int Shipped, int Delivered, int Cancelled);
public record MonitorOrderDto(int Id, string OrderNumber, DateTime CreatedAt, string CustomerName, string CustomerPhone,
    string Status, string PaymentStatus, string PaymentMethod, string Courier, string DeliveryType, string DeliveryCity,
    string DeliveryAddress, decimal Amount, decimal ShippingAmount, string Items);
public record MonitorDto(bool AllOrders, string Scope, MonitorMoneyDto Money, MonitorDeliveryDto Deliveries, List<MonitorOrderDto> Orders);

/// <summary>
/// Следене на поръчки, доставки и пари – само за администратори и пчелари.
/// Администраторът вижда всичко; пчеларят – само частта от поръчките, която са неговите артикули (без доставката).
/// Отказаните поръчки не се броят към парите.
/// </summary>
[ApiController]
[Authorize(Roles = DbInitializer.AdminRole + "," + DbInitializer.BeekeeperRole)]
[Route("api/monitor")]
public class MonitorController : ControllerBase
{
    private readonly ApplicationDbContext _db;
    private readonly IBeekeeperService _beekeepers;

    public MonitorController(ApplicationDbContext db, IBeekeeperService beekeepers) { _db = db; _beekeepers = beekeepers; }

    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] string? status, CancellationToken ct)
    {
        var isAdmin = User.IsInRole(DbInitializer.AdminRole);
        HashSet<int>? mine = null;
        var scope = "Всички поръчки на платформата";

        if (!isAdmin)
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            var bkId = userId is null ? null : await _beekeepers.GetIdByUserAsync(userId);
            if (bkId is null)
                throw new BusinessException("Акаунтът ви не е свързан с пчелин. Свържете се с администратор.", StatusCodes.Status403Forbidden);
            mine = (await _db.Products.AsNoTracking().Where(p => p.BeekeeperId == bkId).Select(p => p.Id).ToListAsync(ct)).ToHashSet();
            scope = "Само вашите артикули";
        }

        var query = _db.Orders.AsNoTracking().Include(o => o.Items).AsQueryable();
        if (mine is not null) query = query.Where(o => o.Items.Any(i => mine.Contains(i.ProductId)));
        var orders = await query.OrderByDescending(o => o.CreatedAt).ThenByDescending(o => o.Id).Take(1000).ToListAsync(ct);

        // сума на пчеларя = неговите артикули; на администратора = цялата поръчка (с доставката)
        decimal Amount(Models.Order o) => mine is null ? o.TotalAmount : o.Items.Where(i => mine.Contains(i.ProductId)).Sum(i => i.TotalPrice);
        bool Cod(Models.Order o) => o.PaymentStatus == "Наложен платеж";

        var live = orders.Where(o => o.Status != OrderService.Cancelled && o.PaymentStatus != StripePaymentService.Failed).ToList();
        // получени: платени онлайн или наложен платеж, събран при доставка
        var collected = live.Where(o => o.PaymentStatus == StripePaymentService.Paid || (Cod(o) && o.Status == "Доставена")).Sum(Amount);
        // очакват се: наложен платеж, още не е доставен, или онлайн плащане, което чака потвърждение
        var awaiting = live.Where(o => o.PaymentStatus == StripePaymentService.Pending || (Cod(o) && o.Status != "Доставена")).Sum(Amount);
        var money = new MonitorMoneyDto(live.Sum(Amount), collected, awaiting, mine is null ? live.Sum(o => o.ShippingAmount) : 0m);

        int Count(string s) => orders.Count(o => o.Status == s);
        var deliveries = new MonitorDeliveryDto(Count("Приета"), Count("Обработва се"), Count("Изпратена"), Count("Доставена"), Count(OrderService.Cancelled));

        var list = orders.Where(o => string.IsNullOrWhiteSpace(status) || o.Status == status).Take(200)
            .Select(o => new MonitorOrderDto(o.Id, o.OrderNumber, o.CreatedAt, o.CustomerName, o.CustomerPhone, o.Status, o.PaymentStatus,
                o.PaymentMethod, o.Courier, o.DeliveryType, o.DeliveryCity, o.DeliveryAddress, Amount(o), mine is null ? o.ShippingAmount : 0m,
                string.Join(", ", o.Items.Where(i => mine is null || mine.Contains(i.ProductId)).Select(i => $"{i.Quantity}× {i.ProductName} ({i.Weight})"))))
            .ToList();

        return Ok(new MonitorDto(isAdmin, scope, money, deliveries, list));
    }
}

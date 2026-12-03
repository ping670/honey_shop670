using pcheli_diplomenproekt.Dtos;
using pcheli_diplomenproekt.Models;
using pcheli_diplomenproekt.Services;

namespace pcheli_diplomenproekt.Tests;

public class OrderCorrectionTests
{
    private static async Task<(Order Order, ProductVariant Variant)> PlaceAsync(TestDb db, FakeNotifier? notifier = null,
        int qty = 1, string? promo = null)
    {
        var (_, product) = db.SeedProduct();
        var variant = product.Variants.First(v => v.Price == 20.00m);
        await Make.Orders(db, notifier).CreateAsync(Make.Order(variant.Id, qty, promo));
        return (db.Context.Orders.Single(), variant);
    }

    private static UpdateOrderDto Change(int variantId, int qty, DateOnly? date = null, string address = "ул. Тест 1") => new()
    {
        DeliveryCity = "София", DeliveryAddress = address, DeliveryDate = date,
        Items = { new CreateOrderItemDto { ProductVariantId = variantId, Quantity = qty } }
    };

    private static int Stock(TestDb db, int variantId)
    {
        db.Context.ChangeTracker.Clear();
        return db.Context.ProductVariants.Single(v => v.Id == variantId).StockQuantity;
    }

    private static DateOnly InDays(int days) => DateOnly.FromDateTime(DateTime.UtcNow).AddDays(days);

    [Fact]
    public async Task Quantity_Change_RecalculatesTotals_AndAdjustsStock()
    {
        using var db = new TestDb();
        var notifier = new FakeNotifier();
        var (order, variant) = await PlaceAsync(db, notifier, qty: 1, promo: "BG10");
        var stock = Stock(db, variant.Id);

        var up = await Make.Orders(db, notifier).UpdateDetailsAsync(order.Id, Change(variant.Id, 3));

        Assert.Equal(60.00m, up.Subtotal);
        Assert.Equal(6.00m, up.DiscountAmount);
        Assert.Equal(0m, up.ShippingAmount);
        Assert.Equal(54.00m, up.TotalAmount);
        Assert.Equal(stock - 2, Stock(db, variant.Id));
        Assert.Contains(up.Events!, e => e.Status == OrderService.Corrected);
        Assert.Single(notifier.Updated);

        var down = await Make.Orders(db).UpdateDetailsAsync(order.Id, Change(variant.Id, 1));

        Assert.Equal(21.00m, down.TotalAmount);
        Assert.Equal(stock, Stock(db, variant.Id));
    }

    [Fact]
    public async Task DateAndPlace_Change_KeepsAmounts()
    {
        using var db = new TestDb();
        var (order, variant) = await PlaceAsync(db);
        var total = order.TotalAmount;

        var up = await Make.Orders(db).UpdateDetailsAsync(order.Id, Change(variant.Id, 1, InDays(5), "ул. Нова 2"));

        Assert.Equal("ул. Нова 2", up.DeliveryAddress);
        Assert.Equal(InDays(5), up.DeliveryDate);
        Assert.Equal(total, up.TotalAmount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    [InlineData(61)]
    public async Task DeliveryDate_OutsideAllowedRange_IsRejected(int days)
    {
        using var db = new TestDb();
        var (order, variant) = await PlaceAsync(db);

        await Assert.ThrowsAsync<BusinessException>(() => Make.Orders(db).UpdateDetailsAsync(order.Id, Change(variant.Id, 1, InDays(days))));
    }

    [Fact]
    public async Task Quantity_AboveStock_IsRejected_AndNothingChanges()
    {
        using var db = new TestDb();
        var (order, variant) = await PlaceAsync(db);
        db.Context.ProductVariants.Single(v => v.Id == variant.Id).StockQuantity = 2;
        db.Context.SaveChanges();

        await Assert.ThrowsAsync<BusinessException>(() => Make.Orders(db).UpdateDetailsAsync(order.Id, Change(variant.Id, 10)));

        Assert.Equal(2, Stock(db, variant.Id));
        Assert.Equal(1, db.Context.OrderItems.Single().Quantity);
    }

    [Fact]
    public async Task ShippedOrder_CannotBeCorrected()
    {
        using var db = new TestDb();
        var (order, variant) = await PlaceAsync(db);
        await Make.Orders(db).UpdateStatusAsync(order.Id, "Изпратена");

        var ex = await Assert.ThrowsAsync<BusinessException>(() => Make.Orders(db).UpdateDetailsAsync(order.Id, Change(variant.Id, 2)));

        Assert.Equal(409, ex.StatusCode);
    }

    [Fact]
    public async Task PaidOrder_AmountIsLocked_ButAddressCanChange()
    {
        using var db = new TestDb();
        var (order, variant) = await PlaceAsync(db);
        order.PaymentStatus = StripePaymentService.Paid;
        db.Context.SaveChanges();

        var ex = await Assert.ThrowsAsync<BusinessException>(() => Make.Orders(db).UpdateDetailsAsync(order.Id, Change(variant.Id, 2)));
        Assert.Equal(409, ex.StatusCode);
        db.Context.ChangeTracker.Clear();

        var up = await Make.Orders(db).UpdateDetailsAsync(order.Id, Change(variant.Id, 1, address: "ул. Нова 2"));
        Assert.Equal("ул. Нова 2", up.DeliveryAddress);
    }

    [Fact]
    public async Task Customer_CanCorrectOnlyOwnOrder_WhileAccepted()
    {
        using var db = new TestDb();
        var (order, variant) = await PlaceAsync(db);
        var owner = Make.User(db);
        order.UserId = owner.Id;
        db.Context.SaveChanges();

        var foreign = await Assert.ThrowsAsync<BusinessException>(() =>
            Make.Orders(db).UpdateDetailsByCustomerAsync(order.OrderNumber, "someone-else", Change(variant.Id, 2)));
        Assert.Equal(404, foreign.StatusCode);

        var up = await Make.Orders(db).UpdateDetailsByCustomerAsync(order.OrderNumber, owner.Id, Change(variant.Id, 2));
        Assert.Equal(2, up.Items.Single().Quantity);

        await Make.Orders(db).UpdateStatusAsync(order.Id, "Обработва се");
        var late = await Assert.ThrowsAsync<BusinessException>(() =>
            Make.Orders(db).UpdateDetailsByCustomerAsync(order.OrderNumber, owner.Id, Change(variant.Id, 3)));
        Assert.Equal(409, late.StatusCode);
    }
}

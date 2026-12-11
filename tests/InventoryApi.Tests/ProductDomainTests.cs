using InventoryApi.Domain;
using Xunit;

namespace InventoryApi.Tests;

public class ProductDomainTests
{
    private static Product NewProduct() => new() { Sku = "TST-001", Name = "Test", Price = 1m, ReorderLevel = 2 };

    [Fact]
    public void Every_change_creates_a_movement_and_a_new_version()
    {
        var product = NewProduct();
        var version = product.Version;

        product.ApplyMovement(MovementType.In, 5, null);

        Assert.Equal(5, product.QuantityOnHand);
        Assert.Single(product.Movements);
        Assert.NotEqual(version, product.Version);
    }

    [Fact]
    public void Stock_can_never_go_negative()
    {
        var product = NewProduct();
        product.ApplyMovement(MovementType.In, 2, null);

        Assert.Throws<InsufficientStockException>(() => product.ApplyMovement(MovementType.Out, 3, null));
        Assert.Equal(2, product.QuantityOnHand);
        Assert.Single(product.Movements);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void Low_stock_is_at_or_below_the_reorder_level(int quantity, bool expected)
    {
        var product = NewProduct();
        product.ApplyMovement(MovementType.Adjustment, quantity, "count");
        Assert.Equal(expected, product.IsLowStock);
    }
}

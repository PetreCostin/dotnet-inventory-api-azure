using System.ComponentModel.DataAnnotations;
using InventoryApi.Domain;

namespace InventoryApi.Contracts;

public record CreateProductRequest(
    [property: Required, RegularExpression("^[A-Za-z0-9-]{3,32}$", ErrorMessage = "SKU must be 3-32 letters, digits or dashes")]
    string Sku,
    [property: Required, StringLength(200, MinimumLength = 1)] string Name,
    [property: Range(0, 1_000_000)] decimal Price,
    [property: Range(0, 1_000_000)] int ReorderLevel,
    [property: Range(0, 1_000_000)] int InitialQuantity);

public record UpdateProductRequest(
    [property: Required, StringLength(200, MinimumLength = 1)] string Name,
    [property: Range(0, 1_000_000)] decimal Price,
    [property: Range(0, 1_000_000)] int ReorderLevel);

public record StockMovementRequest(
    [property: Required] MovementType? Type,
    [property: Range(0, 1_000_000)] int Quantity,
    [property: StringLength(500)] string? Reason);

public record ProductDto(
    int Id,
    string Sku,
    string Name,
    decimal Price,
    int QuantityOnHand,
    int ReorderLevel,
    bool IsLowStock,
    DateTime CreatedAt,
    Guid Version)
{
    public static ProductDto From(Product p) =>
        new(p.Id, p.Sku, p.Name, p.Price, p.QuantityOnHand, p.ReorderLevel, p.IsLowStock, p.CreatedAt, p.Version);
}

public record MovementDto(int Id, MovementType Type, int Quantity, int Delta, int QuantityAfter, string? Reason, DateTime CreatedAt)
{
    public static MovementDto From(StockMovement m) =>
        new(m.Id, m.Type, m.Quantity, m.Delta, m.QuantityAfter, m.Reason, m.CreatedAt);
}

public record MovementResult(MovementDto Movement, ProductDto Product);

public record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public record InventoryValueReport(int ProductCount, int TotalUnits, decimal TotalValue);

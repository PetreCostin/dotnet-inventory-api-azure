using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace InventoryApi.Domain;

public class Product
{
    public int Id { get; set; }
    public required string Sku { get; set; }
    public required string Name { get; set; }
    public decimal Price { get; set; }
    public int ReorderLevel { get; set; }

    /// <summary>Only changed through <see cref="ApplyMovement"/>, so every change has a history entry.</summary>
    public int QuantityOnHand { get; private set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Optimistic concurrency token: EF Core rejects a save if another request changed the row first.</summary>
    [ConcurrencyCheck]
    public Guid Version { get; set; } = Guid.NewGuid();

    public List<StockMovement> Movements { get; } = [];

    [NotMapped]
    public bool IsLowStock => QuantityOnHand <= ReorderLevel;

    public StockMovement ApplyMovement(MovementType type, int quantity, string? reason)
    {
        var delta = type switch
        {
            MovementType.In => quantity,
            MovementType.Out => -quantity,
            MovementType.Adjustment => quantity - QuantityOnHand, // an adjustment sets the counted amount
            _ => throw new ArgumentOutOfRangeException(nameof(type)),
        };

        if (QuantityOnHand + delta < 0)
        {
            throw new InsufficientStockException(Sku, QuantityOnHand, quantity);
        }

        QuantityOnHand += delta;
        Version = Guid.NewGuid();

        var movement = new StockMovement
        {
            Type = type,
            Quantity = quantity,
            Delta = delta,
            QuantityAfter = QuantityOnHand,
            Reason = reason,
        };
        Movements.Add(movement);
        return movement;
    }
}

public class StockMovement
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public MovementType Type { get; set; }
    public int Quantity { get; set; }
    public int Delta { get; set; }
    public int QuantityAfter { get; set; }
    public string? Reason { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public enum MovementType
{
    In,
    Out,
    Adjustment,
}

public class InsufficientStockException(string sku, int available, int requested)
    : Exception($"Cannot remove {requested} units of {sku}: only {available} in stock");

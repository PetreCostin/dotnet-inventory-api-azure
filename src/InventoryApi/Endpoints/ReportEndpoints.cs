using InventoryApi.Contracts;
using InventoryApi.Data;
using Microsoft.EntityFrameworkCore;

namespace InventoryApi.Endpoints;

public static class ReportEndpoints
{
    public static IEndpointRouteBuilder MapReportEndpoints(this IEndpointRouteBuilder app)
    {
        var reports = app.MapGroup("/api/reports").WithTags("Reports");

        // Products at or below their reorder level, most urgent first.
        reports.MapGet("/low-stock", async (InventoryDbContext db) =>
        {
            var items = await db.Products
                .AsNoTracking()
                .Where(p => p.QuantityOnHand <= p.ReorderLevel)
                .OrderBy(p => p.QuantityOnHand - p.ReorderLevel)
                .ThenBy(p => p.Name)
                .ToListAsync();
            return TypedResults.Ok(items.Select(ProductDto.From).ToList());
        });

        reports.MapGet("/inventory-value", async (InventoryDbContext db) =>
        {
            // SQLite has no native decimal type, so the money math happens in .NET.
            var stock = await db.Products
                .AsNoTracking()
                .Select(p => new { p.Price, p.QuantityOnHand })
                .ToListAsync();
            return TypedResults.Ok(new InventoryValueReport(
                ProductCount: stock.Count,
                TotalUnits: stock.Sum(s => s.QuantityOnHand),
                TotalValue: stock.Sum(s => s.Price * s.QuantityOnHand)));
        });

        return app;
    }
}

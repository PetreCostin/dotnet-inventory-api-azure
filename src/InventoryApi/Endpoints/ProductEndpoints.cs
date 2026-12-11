using InventoryApi.Contracts;
using InventoryApi.Data;
using InventoryApi.Domain;
using Microsoft.EntityFrameworkCore;

namespace InventoryApi.Endpoints;

public static class ProductEndpoints
{
    public static IEndpointRouteBuilder MapProductEndpoints(this IEndpointRouteBuilder app)
    {
        var products = app.MapGroup("/api/products").WithTags("Products");

        products.MapGet("/", ListProducts).Produces<PagedResult<ProductDto>>();
        products.MapGet("/{id:int}", GetProduct).Produces<ProductDto>().ProducesProblem(404);
        products.MapPost("/", CreateProduct)
            .AddEndpointFilter<ValidationFilter<CreateProductRequest>>()
            .Produces<ProductDto>(201).ProducesValidationProblem().ProducesProblem(409);
        products.MapPut("/{id:int}", UpdateProduct)
            .AddEndpointFilter<ValidationFilter<UpdateProductRequest>>()
            .Produces<ProductDto>().ProducesValidationProblem().ProducesProblem(404).ProducesProblem(412);
        products.MapDelete("/{id:int}", DeleteProduct).Produces(204).ProducesProblem(404);

        products.MapPost("/{id:int}/movements", AddMovement)
            .AddEndpointFilter<ValidationFilter<StockMovementRequest>>()
            .Produces<MovementResult>(201).ProducesValidationProblem().ProducesProblem(404).ProducesProblem(409);
        products.MapGet("/{id:int}/movements", ListMovements).Produces<List<MovementDto>>().ProducesProblem(404);

        return app;
    }

    private static async Task<IResult> ListProducts(
        InventoryDbContext db, string? search, bool? lowStockOnly, int page = 1, int pageSize = 20)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = db.Products.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(p => p.Name.ToLower().Contains(term) || p.Sku.ToLower().Contains(term));
        }
        if (lowStockOnly == true)
        {
            query = query.Where(p => p.QuantityOnHand <= p.ReorderLevel);
        }

        var total = await query.CountAsync();
        var items = await query
            .OrderBy(p => p.Name)
            .ThenBy(p => p.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return TypedResults.Ok(new PagedResult<ProductDto>(items.Select(ProductDto.From).ToList(), page, pageSize, total));
    }

    private static async Task<IResult> GetProduct(int id, InventoryDbContext db)
    {
        var product = await db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id);
        if (product is null)
        {
            return TypedResults.NotFound();
        }
        return TypedResults.Ok(ProductDto.From(product));
    }

    private static async Task<IResult> CreateProduct(CreateProductRequest request, InventoryDbContext db)
    {
        var sku = request.Sku.Trim().ToUpperInvariant();
        if (await db.Products.AnyAsync(p => p.Sku == sku))
        {
            return TypedResults.Problem(
                title: "Duplicate SKU",
                detail: $"A product with SKU {sku} already exists.",
                statusCode: StatusCodes.Status409Conflict);
        }

        var product = new Product
        {
            Sku = sku,
            Name = request.Name.Trim(),
            Price = request.Price,
            ReorderLevel = request.ReorderLevel,
        };
        if (request.InitialQuantity > 0)
        {
            product.ApplyMovement(MovementType.In, request.InitialQuantity, "Initial stock");
        }

        db.Products.Add(product);
        await db.SaveChangesAsync();
        return TypedResults.Created($"/api/products/{product.Id}", ProductDto.From(product));
    }

    /// <summary>
    /// Supports optimistic concurrency: send If-Match with the Version from a
    /// previous read, and the update fails with 412 if someone changed it since.
    /// </summary>
    private static async Task<IResult> UpdateProduct(int id, UpdateProductRequest request, HttpRequest http, InventoryDbContext db)
    {
        var product = await db.Products.FindAsync(id);
        if (product is null)
        {
            return TypedResults.NotFound();
        }

        var ifMatch = http.Headers.IfMatch.ToString().Trim('"');
        if (ifMatch.Length > 0 && ifMatch != product.Version.ToString())
        {
            return TypedResults.Problem(
                title: "Precondition failed",
                detail: "The product was modified since you read it. Reload and try again.",
                statusCode: StatusCodes.Status412PreconditionFailed);
        }

        product.Name = request.Name.Trim();
        product.Price = request.Price;
        product.ReorderLevel = request.ReorderLevel;
        product.Version = Guid.NewGuid();

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return ConcurrencyProblem();
        }
        return TypedResults.Ok(ProductDto.From(product));
    }

    private static async Task<IResult> DeleteProduct(int id, InventoryDbContext db)
    {
        var product = await db.Products.FindAsync(id);
        if (product is null)
        {
            return TypedResults.NotFound();
        }
        db.Products.Remove(product);
        await db.SaveChangesAsync();
        return TypedResults.NoContent();
    }

    private static async Task<IResult> AddMovement(int id, StockMovementRequest request, InventoryDbContext db)
    {
        var product = await db.Products.FindAsync(id);
        if (product is null)
        {
            return TypedResults.NotFound();
        }

        var type = request.Type!.Value;
        if (type != MovementType.Adjustment && request.Quantity < 1)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                [nameof(request.Quantity)] = ["Quantity must be at least 1 for In and Out movements."],
            });
        }

        try
        {
            var movement = product.ApplyMovement(type, request.Quantity, request.Reason?.Trim());
            await db.SaveChangesAsync();
            return TypedResults.Created(
                $"/api/products/{id}/movements/{movement.Id}",
                new MovementResult(MovementDto.From(movement), ProductDto.From(product)));
        }
        catch (InsufficientStockException ex)
        {
            return TypedResults.Problem(title: "Insufficient stock", detail: ex.Message, statusCode: StatusCodes.Status409Conflict);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ConcurrencyProblem();
        }
    }

    private static async Task<IResult> ListMovements(int id, InventoryDbContext db)
    {
        if (!await db.Products.AnyAsync(p => p.Id == id))
        {
            return TypedResults.NotFound();
        }

        var movements = await db.StockMovements
            .AsNoTracking()
            .Where(m => m.ProductId == id)
            .OrderByDescending(m => m.Id)
            .Take(100)
            .ToListAsync();
        return TypedResults.Ok(movements.Select(MovementDto.From).ToList());
    }

    private static IResult ConcurrencyProblem() =>
        TypedResults.Problem(
            title: "Concurrent update",
            detail: "The product was changed by another request at the same time. Please retry.",
            statusCode: StatusCodes.Status409Conflict);
}

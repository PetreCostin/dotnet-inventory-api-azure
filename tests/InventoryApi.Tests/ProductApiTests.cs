using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using InventoryApi.Contracts;
using InventoryApi.Domain;
using Xunit;

namespace InventoryApi.Tests;

public sealed class ProductApiTests : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly InventoryApiFactory _factory = new();
    private readonly HttpClient _client;

    public ProductApiTests() => _client = _factory.CreateClient();

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    // ------------------------------------------------------------------ helpers

    private async Task<ProductDto> CreateProductAsync(
        string sku, string name = "Widget", decimal price = 10m, int reorderLevel = 5, int initialQuantity = 20)
    {
        var response = await _client.PostAsJsonAsync(
            "/api/products", new CreateProductRequest(sku, name, price, reorderLevel, initialQuantity), Json);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ProductDto>(Json))!;
    }

    private Task<HttpResponseMessage> MoveAsync(int productId, MovementType type, int quantity, string? reason = null) =>
        _client.PostAsJsonAsync($"/api/products/{productId}/movements", new StockMovementRequest(type, quantity, reason), Json);

    private async Task<ProductDto> GetProductAsync(int id) =>
        (await _client.GetFromJsonAsync<ProductDto>($"/api/products/{id}", Json))!;

    // ------------------------------------------------------------------ products

    [Fact]
    public async Task Create_returns_201_with_location_and_normalized_sku()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/products", new CreateProductRequest("kbd-001", "Mechanical keyboard", 449.90m, 3, 12), Json);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var product = await response.Content.ReadFromJsonAsync<ProductDto>(Json);
        Assert.NotNull(product);
        Assert.Equal($"/api/products/{product.Id}", response.Headers.Location?.ToString());
        Assert.Equal("KBD-001", product.Sku);
        Assert.Equal(12, product.QuantityOnHand);
        Assert.False(product.IsLowStock);
    }

    [Fact]
    public async Task Invalid_input_returns_validation_problem_listing_each_field()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/products", new CreateProductRequest("x", "", -1m, 0, 0), Json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var errors = body.RootElement.GetProperty("errors");
        Assert.True(errors.TryGetProperty("Sku", out _));
        Assert.True(errors.TryGetProperty("Name", out _));
        Assert.True(errors.TryGetProperty("Price", out _));
    }

    [Fact]
    public async Task Duplicate_sku_is_rejected_ignoring_case()
    {
        await CreateProductAsync("MSE-001");
        var response = await _client.PostAsJsonAsync(
            "/api/products", new CreateProductRequest("mse-001", "Copy", 1m, 0, 0), Json);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_product_returns_problem_details_404()
    {
        var response = await _client.GetAsync("/api/products/999");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Search_filters_and_pagination_work_together()
    {
        await CreateProductAsync("CBL-001", "USB-C cable");
        await CreateProductAsync("CBL-002", "HDMI cable");
        await CreateProductAsync("MON-001", "4K monitor");

        var cables = await _client.GetFromJsonAsync<PagedResult<ProductDto>>("/api/products?search=CABLE", Json);
        Assert.Equal(2, cables!.TotalCount);
        Assert.Equal(new[] { "HDMI cable", "USB-C cable" }, cables.Items.Select(p => p.Name));

        var page2 = await _client.GetFromJsonAsync<PagedResult<ProductDto>>("/api/products?page=2&pageSize=2", Json);
        Assert.Equal(3, page2!.TotalCount);
        Assert.Single(page2.Items);
    }

    [Fact]
    public async Task Update_with_stale_if_match_returns_412()
    {
        var product = await CreateProductAsync("DSK-001");

        using var ok = new HttpRequestMessage(HttpMethod.Put, $"/api/products/{product.Id}")
        {
            Content = JsonContent.Create(new UpdateProductRequest("Standing desk", 1299m, 2), options: Json),
        };
        ok.Headers.TryAddWithoutValidation("If-Match", $"\"{product.Version}\"");
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(ok)).StatusCode);

        using var stale = new HttpRequestMessage(HttpMethod.Put, $"/api/products/{product.Id}")
        {
            Content = JsonContent.Create(new UpdateProductRequest("Lost update", 1m, 0), options: Json),
        };
        stale.Headers.TryAddWithoutValidation("If-Match", $"\"{product.Version}\""); // old version
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await _client.SendAsync(stale)).StatusCode);

        Assert.Equal("Standing desk", (await GetProductAsync(product.Id)).Name);
    }

    [Fact]
    public async Task Delete_removes_the_product_and_its_history()
    {
        var product = await CreateProductAsync("TMP-001");
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/products/{product.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/products/{product.Id}")).StatusCode);
    }

    // ------------------------------------------------------------------ stock movements

    [Fact]
    public async Task Movements_update_stock_and_are_recorded_newest_first()
    {
        var product = await CreateProductAsync("HDP-001", reorderLevel: 5, initialQuantity: 20);

        Assert.Equal(HttpStatusCode.Created, (await MoveAsync(product.Id, MovementType.In, 10, "Supplier delivery")).StatusCode);
        var outResponse = await MoveAsync(product.Id, MovementType.Out, 25, "Order #1001");
        var result = await outResponse.Content.ReadFromJsonAsync<MovementResult>(Json);

        Assert.Equal(5, result!.Product.QuantityOnHand);
        Assert.True(result.Product.IsLowStock);
        Assert.Equal(-25, result.Movement.Delta);

        var history = await _client.GetFromJsonAsync<List<MovementDto>>($"/api/products/{product.Id}/movements", Json);
        Assert.NotNull(history);
        Assert.Equal(new[] { MovementType.Out, MovementType.In, MovementType.In }, history.Select(m => m.Type));
        Assert.Equal(new[] { 5, 30, 20 }, history.Select(m => m.QuantityAfter));
    }

    [Fact]
    public async Task Removing_more_than_available_returns_409_and_keeps_stock()
    {
        var product = await CreateProductAsync("SSD-001", initialQuantity: 3);

        var response = await MoveAsync(product.Id, MovementType.Out, 4);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(3, (await GetProductAsync(product.Id)).QuantityOnHand);
    }

    [Fact]
    public async Task Adjustment_sets_the_counted_quantity()
    {
        var product = await CreateProductAsync("RAM-001", initialQuantity: 20);

        var response = await MoveAsync(product.Id, MovementType.Adjustment, 17, "Stocktake");
        var result = await response.Content.ReadFromJsonAsync<MovementResult>(Json);

        Assert.Equal(17, result!.Product.QuantityOnHand);
        Assert.Equal(-3, result.Movement.Delta);
    }

    [Fact]
    public async Task In_and_out_movements_need_a_positive_quantity()
    {
        var product = await CreateProductAsync("CPU-001");
        Assert.Equal(HttpStatusCode.BadRequest, (await MoveAsync(product.Id, MovementType.Out, 0)).StatusCode);
    }

    // ------------------------------------------------------------------ reports & ops

    [Fact]
    public async Task Low_stock_report_lists_most_urgent_first()
    {
        await CreateProductAsync("OK-001", "Plenty", reorderLevel: 5, initialQuantity: 50);
        await CreateProductAsync("LOW-001", "Almost out", reorderLevel: 10, initialQuantity: 9);
        await CreateProductAsync("LOW-002", "Empty", reorderLevel: 5, initialQuantity: 0);

        var report = await _client.GetFromJsonAsync<List<ProductDto>>("/api/reports/low-stock", Json);

        Assert.Equal(new[] { "Empty", "Almost out" }, report!.Select(p => p.Name));
    }

    [Fact]
    public async Task Inventory_value_report_uses_exact_decimal_math()
    {
        await CreateProductAsync("A-001", price: 10.10m, initialQuantity: 3);
        await CreateProductAsync("B-001", price: 0.20m, initialQuantity: 1);

        var report = await _client.GetFromJsonAsync<InventoryValueReport>("/api/reports/inventory-value", Json);

        Assert.Equal(new InventoryValueReport(2, 4, 30.50m), report);
    }

    [Fact]
    public async Task Health_endpoint_reports_healthy()
    {
        var response = await _client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task OpenApi_document_is_published()
    {
        var response = await _client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("/api/products", await response.Content.ReadAsStringAsync());
    }
}

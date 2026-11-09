using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MySystem.Repository;
using MySystem.Repository.Entities;
using MySystem.Service.Cache;
using MySystem.Service.Product;

internal static class ProductCacheChecks
{
    public static async Task RunAsync()
    {
        var memory = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));
        var cache = new RedisCacheService(memory, NullLogger<RedisCacheService>.Instance);
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var category = new Category { Id = Guid.NewGuid(), Name = "Desk", Slug = "desk" };
        var product = new Product
        {
            Id = Guid.NewGuid(), SKU = "DESK-001", Name = "Standing Desk",
            CategoryId = category.Id, Category = category.Name, ImageUrl = "", StockQuantity = 50
        };
        db.Categories.Add(category);
        db.Products.Add(product);
        await db.SaveChangesAsync();
        var service = new Service(db, cache);
        var requests = new[]
        {
            new Request.ProductListRequest { Paginator = new() { PageSize = 8 } },
            new Request.ProductListRequest { Paginator = new() { PageSize = 12 } },
            new Request.ProductListRequest { Filters = new() { Category = "Desk" }, Paginator = new() { PageSize = 8 } }
        };
        foreach (var request in requests)
            Check((await service.GetProducts(request)).Items.Single().ImageUrl == "", "Cache the original list without an image");
        await service.GetProductById(product.Id);
        await cache.SetAsync("unrelated_list", "keep");
        const string imageUrl = "https://example.test/standing-desk.webp";
        await service.UpdateProduct(product.Id, new Request.UpdateProductRequest
        {
            Name = product.Name, CategoryId = category.Id, StockQuantity = 50, ImageUrl = imageUrl
        });
        foreach (var request in requests)
            Check((await service.GetProducts(request)).Items.Single().ImageUrl == imageUrl,
                "Updating an image invalidates every cached product list, including filters and page sizes");
        Check((await service.GetProductById(product.Id)).ImageUrl == imageUrl, "Detail returns the same updated image");
        Check(await cache.GetAsync<string>("unrelated_list") == "keep", "Other cache prefixes remain intact");

        // Re-populated list keys must remain tracked for the next invalidation.
        await service.DeleteProduct(product.Id);
        foreach (var request in requests)
            Check(!(await service.GetProducts(request)).Items.Any(), "Deleting a product invalidates re-populated lists");
        Console.WriteLine("Product cache regression checks passed.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

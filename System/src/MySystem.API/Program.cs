using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using MySystem.API.Extensions;
using MySystem.API.Infrastructure;
using MySystem.API.Middleware;
using MySystem.Repository;
using MySystem.Repository.Abstractions;
using MySystem.Repository.Entities;
using Category = MySystem.Repository.Entities.Category;
using MySystem.Service;
using MySystem.Service.Cache;
using MySystem.Service.Mail;
using CloudinaryDotNet;
using Microsoft.Extensions.Options;
using MySystem.Service.Media;
using MySystem.Service.Exceptions;
using AuthService = MySystem.Service.Auth;
using ProductService = MySystem.Service.Product;
using CategoryService = MySystem.Service.Category;
using OrderService = MySystem.Service.Order;
using AssemblyReference = MySystem.Service.AssemblyReference;
using Microsoft.AspNetCore.HttpOverrides;
using System.Net;

var builder = WebApplication.CreateBuilder(args);

// Add Global Exception Middleware
builder.Services.AddTransient<GlobalExceptionHandlerMiddleware>();

// Add Controllers with JSON serialization settings
builder.Services.AddControllers(options =>
    {
        options.Filters.Add<MySystem.API.Filters.ValidationActionFilter>();
    })
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles;
        options.JsonSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
    });

// OpenAPI & Swagger Setup
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerServices();

// Configure PostgreSQL DbContext with Npgsql and Pgvector mapping
var connectionString = builder.Configuration.GetConnectionString("PostgresSql");
var dataSourceBuilder = new Npgsql.NpgsqlDataSourceBuilder(connectionString);
dataSourceBuilder.UseVector();
var dataSource = dataSourceBuilder.Build();

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(
        dataSource,
        o => o.UseVector()
    )
);

// Register HTTP Client and RAG Services
builder.Services.AddHttpClient<MySystem.Service.Embedding.IEmbeddingService, MySystem.Service.Embedding.EmbeddingService>(client =>
{
    client.BaseAddress = new Uri(builder.Configuration["Ollama:BaseUrl"] ?? "http://localhost:11434");
});

builder.Services.AddScoped<MySystem.Service.Rag.IRagService, MySystem.Service.Rag.RagService>();

builder.Services.AddHttpClient("RagChat.Ollama", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["Ollama:BaseUrl"] ?? "http://localhost:11434");
});
builder.Services.AddHttpClient("RagChat.Groq", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["Groq:BaseUrl"] ?? "https://api.groq.com");
});

// Register Rate Limiting, JWT Authentication, Redis Cache
builder.Services.AddHttpContextAccessor();
builder.Services.ConfigureRateLimiter();
builder.Services.AddJwtServices(builder.Configuration);
builder.Services.AddDistributedMemoryCache();

// Register Cache Service
builder.Services.AddSingleton<ICacheService, RedisCacheService>();

// Register Mail Option & Service
var mailOption = new MailOption();
builder.Configuration.GetSection(nameof(MailOption)).Bind(mailOption);
builder.Services.AddSingleton(mailOption);
builder.Services.AddScoped<IMailService, MailService>();

// Register Service Layer - Theo chuẩn HoaTheoMua
builder.Services.AddScoped<AuthService.IService, AuthService.Service>();
builder.Services.AddScoped<AuthService.AvatarService>();
builder.Services.AddScoped<ProductService.IService, ProductService.Service>();
builder.Services.AddScoped<CategoryService.IService, CategoryService.Service>();
builder.Services.AddScoped<OrderService.IService, OrderService.Service>();

// Cloudinary credentials are checked only when a media operation is requested.
builder.Services.Configure<CloudinaryOptions>(builder.Configuration.GetSection(nameof(CloudinaryOptions)));
builder.Services.AddSingleton<ICloudinaryUploadApi>(services =>
{
    var options = services.GetRequiredService<IOptions<CloudinaryOptions>>().Value;
    if (string.IsNullOrWhiteSpace(options.CloudName) || string.IsNullOrWhiteSpace(options.ApiKey)
        || string.IsNullOrWhiteSpace(options.ApiSecret))
    {
        throw new ServerException("Chưa cấu hình CloudinaryOptions.", "CLOUDINARY_NOT_CONFIGURED");
    }

    var cloudinary = new Cloudinary(new Account(options.CloudName, options.ApiKey, options.ApiSecret));
    cloudinary.Api.Secure = true;
    return cloudinary;
});
builder.Services.AddScoped<MySystem.Service.Media.IService, MySystem.Service.Media.Service>();

// FluentValidation - Register validators from Service assembly
builder.Services.AddValidatorsFromAssembly(AssemblyReference.Assembly);

// CORS configuration
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
    {
        policy.SetIsOriginAllowed(_ => true)
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    });
});

// Configure SignalR Services (CORS Policy & SignalR Hub registration)
builder.Services.AddSignalRServices();

// Khối kết nối: xác thực participant, theo dõi các tab online và khởi tạo state.
builder.Services.AddChatConnectionServices();

// Khối tin nhắn: kiểm tra quyền, lưu nội dung rồi phát tới người nhận.
builder.Services.AddChatMessageServices();

// Khối phòng: tạo mã mời, kiểm tra hạn mức và quản lý membership.
builder.Services.AddChatRoomServices();

// Khối kết bạn: gửi và xử lý lời mời bằng bộ khóa riêng theo cặp người dùng.
builder.Services.AddChatFriendshipServices();

// Khối lịch sử: truy vấn chỉ đọc có phân trang; API bind tùy chọn tại đây.
builder.Services.AddChatHistoryServices();
builder.Services.Configure<MySystem.Service.Chat.ChatOptions>(builder.Configuration.GetSection("Chat"));

// Khối đồng bộ: dựng snapshot và gửi cập nhật sau khi nghiệp vụ hoàn tất.
builder.Services.AddChatStateServices();

var trustedProxy = builder.Configuration["ReverseProxy:KnownProxy"];

if (!string.IsNullOrWhiteSpace(trustedProxy))
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders =
            ForwardedHeaders.XForwardedFor |
            ForwardedHeaders.XForwardedProto;

        options.ForwardLimit = 1;

        options.KnownProxies.Add(IPAddress.Parse(trustedProxy));
    });
}

var app = builder.Build();
// Chạy migration rồi kết thúc, không khởi động web server.
if (args.Contains("--migrate-db", StringComparer.OrdinalIgnoreCase))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();
    app.Logger.LogInformation("Database migrations completed.");
    return;
}
// Create the database when it is absent, then apply idempotent relational seed data.
// Chỉ seed khi chủ động chạy ứng dụng với tham số --seed-data.
if (args.Contains("--seed-data", StringComparer.OrdinalIgnoreCase))
{
    using var scope = app.Services.CreateScope();

    var dbContext = scope.ServiceProvider
        .GetRequiredService<AppDbContext>();

    await DatabaseSeeder.SeedAsync(dbContext);

    app.Logger.LogInformation("Database seed completed.");
    return;
}

app.UseForwardedHeaders();

// HTTP request pipeline configuration
app.UseMiddleware<GlobalExceptionHandlerMiddleware>();

if (app.Environment.IsDevelopment() || true)
{
    app.UseSwaggerAPI();
}

app.UseRouting();

app.UseCors("AllowAll");
app.UseRateLimiter();

app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
// Register SignalR endpoints (Map ChatHub with CORS SignalRPolicy)
app.MapSignalRHubs();

app.MapGet("/api/health/ready", async (AppDbContext db) =>
{
    try
    {
        return await db.Database.CanConnectAsync()
            ? (IResult)Results.Ok(new { status = "ready" })
            : Results.StatusCode(
                StatusCodes.Status503ServiceUnavailable);
    }
    catch (Exception)
    {
        return Results.StatusCode(
            StatusCodes.Status503ServiceUnavailable);
    }
}).AllowAnonymous();

app.Run();

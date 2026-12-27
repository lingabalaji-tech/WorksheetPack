using Microsoft.EntityFrameworkCore;
using WorksheetPack;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddProblemDetails();
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 16384);
var connection = builder.Configuration.GetConnectionString("WorksheetPack");
if (!string.IsNullOrWhiteSpace(connection))
    builder.Services.AddDbContext<Catalog>(o => o.UseSqlServer(connection, sql => sql.EnableRetryOnFailure()));

var app = builder.Build();
app.UseExceptionHandler();
app.UseStatusCodePages();
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers["Content-Security-Policy"] = "default-src 'self'; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'; base-uri 'self'";
    if (context.Request.Path.StartsWithSegments("/api"))
        context.Response.Headers.CacheControl = "private, no-store";
    await next();
});
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapGet("/health/live", () => Results.Ok());
app.MapPost("/api/v1/exports/check", IResult (Recipe recipe) =>
    recipe.Review() is { } quote ? Results.Ok(quote) :
        Results.Problem(statusCode: 400, title: "Invalid class, topic counts or practice settings."));
app.MapGet("/api/v1/plans", async Task<IResult> (IServiceProvider services, CancellationToken token) =>
{
    var db = services.GetService<Catalog>();
    if (db is null) return Results.Problem(statusCode: 503, title: "Plan catalog unavailable");
    var plans = await db.Plans.AsNoTracking().Where(p => p.Published)
        .OrderBy(p => p.AmountPaise).Select(p => new { p.Code, p.AmountPaise, p.Quota, p.Period })
        .ToListAsync(token);
    return Results.Ok(new { currency = "INR", checkoutEnabled = false, plans });
});
app.MapPost("/api/v1/checkouts", () => Results.Problem(statusCode: 503, title: "Checkout is disabled"));
app.Run();

sealed class Catalog(DbContextOptions<Catalog> options) : DbContext(options)
{
    public DbSet<Plan> Plans => Set<Plan>();
}
sealed class Plan
{
    public int Id { get; set; }
    public required string Code { get; set; }
    public int AmountPaise { get; set; }
    public int Quota { get; set; }
    public required string Period { get; set; }
    public bool Published { get; set; }
}

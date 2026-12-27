using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Antiforgery;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using WorksheetPack;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddProblemDetails();
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 65536);
var connection = builder.Configuration.GetConnectionString("WorksheetPack");
var configured = !string.IsNullOrWhiteSpace(connection);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("login", c => RateLimitPartition.GetFixedWindowLimiter(
        c.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 12, Window = TimeSpan.FromMinutes(1) }));
});
builder.Services.AddAntiforgery(o => o.HeaderName = "X-Worksheet-Token");
builder.Services.AddAuthorization(o => o.AddPolicy("admin", p => p.RequireRole("Administrator").RequireClaim("amr","mfa")));
builder.Services.AddDbContext<Store>(o => { if (configured) o.UseSqlServer(connection); });
builder.Services.AddIdentity<IdentityUser, IdentityRole>(o =>
{
    o.Password.RequiredLength = 12;
    o.Lockout.MaxFailedAccessAttempts = 5;
    o.User.RequireUniqueEmail = true;
}).AddEntityFrameworkStores<Store>().AddDefaultTokenProviders();
builder.Services.ConfigureApplicationCookie(o =>
{
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing")
        ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = 401; return Task.CompletedTask; };
    o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = 403; return Task.CompletedTask; };
});
if (configured)
    builder.Services.AddDbContext<Catalog>(o => o.UseSqlServer(connection, sql => sql.EnableRetryOnFailure()));

builder.Services.AddSingleton<Razorpay>();
builder.Services.AddHttpClient("payments", client => client.Timeout = TimeSpan.FromSeconds(12))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
var app = builder.Build();
if (args.Contains("--grant-admin"))
{
    using var scope = app.Services.CreateScope();
    var services = scope.ServiceProvider;
    var users = services.GetRequiredService<UserManager<IdentityUser>>();
    var roles = services.GetRequiredService<RoleManager<IdentityRole>>();
    var id = builder.Configuration["grant-admin"];
    if (!Guid.TryParse(id, out _)) throw new InvalidOperationException("Expected an exact account ID.");
    var user = await users.FindByIdAsync(id);
    if (user == null || !user.TwoFactorEnabled) throw new InvalidOperationException("An enrolled account is required.");
    const string role = "Administrator";
    if (!await roles.RoleExistsAsync(role) && !(await roles.CreateAsync(new IdentityRole(role))).Succeeded)
        throw new InvalidOperationException("Role creation failed.");
    if (!await users.IsInRoleAsync(user,role) && !(await users.AddToRoleAsync(user,role)).Succeeded)
        throw new InvalidOperationException("Role assignment failed.");
    await users.UpdateSecurityStampAsync(user);
    Console.WriteLine("Administrator assigned. Sign in again with MFA.");
    return;
}
if (args.Contains("--schema"))
{
    using var scope = app.Services.CreateScope();
    Console.WriteLine(scope.ServiceProvider.GetRequiredService<Store>().Database.GenerateCreateScript());
    return;
}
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
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.Use(async (ctx, next) =>
{
    var path = ctx.Request.Path;
    if (path.StartsWithSegments("/api/v1") && path != "/api/v1/exports/check" && path != "/api/v1/plans")
    {
        if (!configured && !app.Environment.IsEnvironment("Testing"))
        {
            ctx.Response.StatusCode = 503;
            return;
        }
        if (!HttpMethods.IsGet(ctx.Request.Method) && path != "/api/v1/webhooks/razorpay")
        {
            var csrf = ctx.RequestServices.GetRequiredService<IAntiforgery>();
            if (!await csrf.IsRequestValidAsync(ctx)) { ctx.Response.StatusCode = 403; return; }
        }
    }
    await next();
});
app.MapAccounts();
app.MapExports();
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
    return Results.Ok(new { currency = "INR", checkoutEnabled = services.GetRequiredService<Razorpay>().Ready, plans });
});
app.MapBilling();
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

public partial class Program { }

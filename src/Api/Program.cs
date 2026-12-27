using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Antiforgery;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using WorksheetPack;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning); // OAuth codes appear in callback query strings.
builder.Services.AddProblemDetails();
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 65536);
var connection = builder.Configuration.GetConnectionString("WorksheetPack");
var configured = !string.IsNullOrWhiteSpace(connection);
var demo = LocalDemo.Enabled(builder, connection);
if (demo) builder.Services.AddDataProtection().SetApplicationName("WorksheetPack.LocalDemo");
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("exports", c => RateLimitPartition.GetFixedWindowLimiter(
        c.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("login", c => RateLimitPartition.GetFixedWindowLimiter(
        c.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 12, Window = TimeSpan.FromMinutes(1) }));
});
builder.Services.AddAntiforgery(o =>
{
    o.HeaderName = "X-Worksheet-Token";
    if (demo) o.Cookie.Name = "wp.demo.csrf";
    // Social sign-in starts with a native form POST and follows an OAuth redirect.
    o.SuppressReadingTokenFromFormBody = false;
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing")
        ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
});
builder.Services.AddSingleton<IAntiforgeryAdditionalDataProvider, SessionBinding>();
builder.Services.AddAuthorization(o => o.AddPolicy("admin", p => p.RequireRole("Administrator").RequireClaim("amr","mfa")));
builder.Services.AddDbContext<Store>(o => { if (configured) o.UseSqlServer(connection); });
builder.Services.AddIdentity<IdentityUser, IdentityRole>(o =>
{
    o.Password.RequiredLength = 12;
    o.Lockout.MaxFailedAccessAttempts = 5;
    o.User.RequireUniqueEmail = true;
}).AddEntityFrameworkStores<Store>().AddDefaultTokenProviders();
SocialSignIn.Register(builder, demo);
builder.Services.ConfigureApplicationCookie(o =>
{
    if (demo) o.Cookie.Name = "wp.demo.auth";
    BrowserSessions.Configure(o);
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
if (demo)
    builder.Services.Configure<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>(
        IdentityConstants.TwoFactorUserIdScheme, o => o.Cookie.Name = "wp.demo.mfa");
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
    if (demo)
    {
        if (context.Connection.RemoteIpAddress is not { } ip || !System.Net.IPAddress.IsLoopback(ip))
        { context.Response.StatusCode = 403; return; }
        context.Items["wp.demo"] = true;
    }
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
SocialSignIn.Map(app);
app.MapLibrary();
if (demo) app.MapDemo();
app.MapExports();
app.MapGet("/health/live", () => Results.Ok());
app.MapGet("/health/ready", async Task<IResult> (IServiceProvider services, CancellationToken ct) =>
{
    var catalog = services.GetService<Catalog>();
    if (catalog is null) return Results.StatusCode(503);
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
    timeout.CancelAfter(TimeSpan.FromSeconds(3));
    try
    {
        var db = services.GetRequiredService<Store>();
        await db.Downloads.AnyAsync(timeout.Token);
        await db.BrowserSessions.AnyAsync(timeout.Token);
        await db.SavedPacks.AnyAsync(timeout.Token);
        return await catalog.Plans.AnyAsync(p => p.Published && p.Code == "free", timeout.Token)
            ? Results.Ok() : Results.StatusCode(503);
    }
    catch (Exception e) when (e is System.Data.Common.DbException or OperationCanceledException or
        InvalidOperationException or Microsoft.EntityFrameworkCore.Storage.RetryLimitExceededException)
    {
        return Results.StatusCode(503);
    }
});
app.MapPost("/api/v1/exports/check", IResult (Recipe recipe) =>
    recipe.Review() is { } quote ? Results.Ok(quote) :
        Results.Problem(statusCode: 400, title: "Invalid class, topic counts or practice settings."))
    .RequireRateLimiting("exports");
app.MapGet("/api/v1/plans", async Task<IResult> (HttpContext ctx, IServiceProvider services, CancellationToken token) =>
{
    var db = services.GetService<Catalog>();
    if (db is null) return Results.Problem(statusCode: 503, title: "Plan catalog unavailable");
    var plans = await db.Plans.AsNoTracking().Where(p => p.Published)
        .OrderBy(p => p.AmountPaise).Select(p => new { p.Code, p.AmountPaise, p.Quota, p.Period })
        .ToListAsync(token);
    var gateway = services.GetRequiredService<Razorpay>();
    return Results.Ok(new { currency = "INR", demo, checkoutEnabled = gateway.CanCheckout(ctx),
        live = gateway.Live, billingAvailable = gateway.Available(ctx), plans });
});
app.MapBilling();
app.Run();

public sealed class Catalog(DbContextOptions<Catalog> options) : DbContext(options)
{
    public DbSet<Plan> Plans => Set<Plan>();
}
public sealed class Plan
{
    public int Id { get; set; }
    public required string Code { get; set; }
    public int AmountPaise { get; set; }
    public int Quota { get; set; }
    public required string Period { get; set; }
    public bool Published { get; set; }
}

public partial class Program { }

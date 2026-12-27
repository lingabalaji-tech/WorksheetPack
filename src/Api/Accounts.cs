using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace WorksheetPack;

public record Credentials(string Email, string Password, string? Username = null);
public static class Accounts
{
    public static string UserId(this HttpContext c) => c.User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    public static string PrincipalId(this HttpContext c)
    {
        if (c.User.Identity?.IsAuthenticated == true) return c.UserId();
        var protector = c.RequestServices.GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("WorksheetPack.Guest.v1").ToTimeLimitedDataProtector();
        var cookieName = c.Items.ContainsKey("wp.demo") ? "wp.demo.guest" : "wp.guest";
        if (c.Request.Cookies.TryGetValue(cookieName, out var cookie))
        {
            try { return protector.Unprotect(cookie); }
            catch (CryptographicException) { }
        }
        var key = "guest-" + Guid.NewGuid().ToString("N");
        var life = TimeSpan.FromDays(90);
        c.Response.Cookies.Append(cookieName, protector.Protect(key, life),
            new CookieOptions { Secure = c.Request.IsHttps, HttpOnly = true, SameSite = SameSiteMode.Strict, MaxAge = life });
        return key;
    }

    public static void MapAccounts(this WebApplication app)
    {
        var routes = app.MapGroup("/api/v1");
        routes.MapPost("/session/renew", BrowserSessions.Renew).RequireAuthorization();
        routes.MapGet("/session", async (HttpContext c, IAntiforgery csrf, Store db, TimeProvider clock) =>
        {
            var owner = c.PrincipalId();
            var now = clock.GetUtcNow().ToUnixTimeSeconds();
            var account = c.User.Identity?.IsAuthenticated == true ? await db.Users.FindAsync(owner) : null;
            var credits = await db.Allowances.Where(a => a.Owner == owner && a.Current && (a.End == 0 || a.End > now))
                .Select(a => new { a.End, Left = a.Quota - db.Downloads.Count(d => d.Payment == a.Id) }).ToListAsync();
            var day = Exports.DaySlot(now);
            return new {
                signed = c.User.Identity?.IsAuthenticated == true,
                expiresIn = c.Items[typeof(BrowserSession)] is BrowserSession s ? s.IdleUntil - now : 0,
                admin = c.User.IsInRole("Administrator") && c.User.HasClaim("amr", "mfa"),
                mfaEnabled = account?.TwoFactorEnabled == true,
                accountId = account?.Id,
                username = account?.UserName,
                email = account?.Email,
                providers = c.Request.IsHttps ? c.RequestServices.GetRequiredService<SocialSignIn>().Providers : Array.Empty<string>(),
                packs = account == null ? Array.Empty<object>() : await PackLibrary.Read(db, owner),
                token = csrf.GetAndStoreTokens(c).RequestToken,
                free = !await db.Downloads.AnyAsync(d => d.Owner == owner && d.Slot == day),
                weekly = credits.Where(a => a.End == 0).Sum(a => a.Left),
                monthly = credits.Where(a => a.End > 0).Sum(a => a.Left),
                expires = credits.Select(a => a.End).DefaultIfEmpty().Max(),
                orders = await db.Purchases.Where(p => p.Owner == owner).OrderByDescending(p => p.Created)
                    .Take(30).Select(p => new { p.Id, p.Plan, p.Amount, p.Created, p.Status }).ToListAsync(),
                notices = await db.Notices.Where(n => n.Owner == owner).OrderByDescending(n => n.Created).Take(30)
                    .Select(n => new { n.Id, n.Message, n.Created, n.Read }).ToListAsync()
            };
        });

        routes.MapPost("/register", async Task<IResult> (Credentials input, UserManager<IdentityUser> users) =>
        {
            if (string.IsNullOrWhiteSpace(input.Email) || input.Email.Length > 254 ||
                input.Password is null || input.Password.Length is < 12 or > 128)
                return Results.BadRequest();
            var email = input.Email.Trim();
            var name = input.Username?.Trim();
            if (!string.IsNullOrEmpty(name) && !System.Text.RegularExpressions.Regex.IsMatch(name, @"\A[A-Za-z0-9_.-]{3,32}\z"))
                return Results.BadRequest();
            var result = await users.CreateAsync(new IdentityUser { UserName = string.IsNullOrEmpty(name) ? email : name, Email = email }, input.Password);
            return result.Succeeded || result.Errors.Any(e => e.Code.StartsWith("Duplicate", StringComparison.Ordinal))
                ? Results.Accepted() : Results.BadRequest();
        }).RequireRateLimiting("login");

        routes.MapPost("/login", async Task<IResult> (Credentials input, SignInManager<IdentityUser> manager) =>
        {
            if (string.IsNullOrWhiteSpace(input.Email) || input.Password is null || input.Password.Length > 128)
                return Results.Unauthorized();
            var login = input.Email.Trim();
            var user = login.Contains('@') ? await manager.UserManager.FindByEmailAsync(login)
                : await manager.UserManager.FindByNameAsync(login);
            if (user == null) return Results.Unauthorized();
            var result = await manager.PasswordSignInAsync(user, input.Password, false, true);
            if (result.RequiresTwoFactor) return Results.Json(new { requiresMfa = true });
            return result.Succeeded ? Results.Ok(new { requiresMfa = false }) : Results.Unauthorized();
        }).RequireRateLimiting("login");

        routes.MapPost("/mfa", async Task<IResult> (MfaInput input, SignInManager<IdentityUser> manager) =>
            (await manager.TwoFactorAuthenticatorSignInAsync(input.Code, false, false)).Succeeded
                ? Results.NoContent() : Results.Unauthorized()).RequireRateLimiting("login");
        routes.MapPost("/authenticator/start", async Task<IResult> (PasswordInput input, HttpContext ctx,
            SignInManager<IdentityUser> signIn) =>
        {
            var users = signIn.UserManager;
            var user = await users.GetUserAsync(ctx.User);
            if (user == null || user.TwoFactorEnabled || string.IsNullOrEmpty(input.Password) ||
                !(await signIn.CheckPasswordSignInAsync(user, input.Password, true)).Succeeded)
                return Results.StatusCode(403);
            var result = await users.ResetAuthenticatorKeyAsync(user);
            if (!result.Succeeded) return Results.Conflict();
            await signIn.RefreshSignInAsync(user);
            return Results.Ok(new { key = await users.GetAuthenticatorKeyAsync(user) });
        }).RequireAuthorization().RequireRateLimiting("login");

        routes.MapPost("/authenticator/enable", async Task<IResult> (MfaInput input, HttpContext ctx,
            SignInManager<IdentityUser> signIn) =>
        {
            var users = signIn.UserManager;
            var user = await users.GetUserAsync(ctx.User);
            if (user == null || user.TwoFactorEnabled || string.IsNullOrEmpty(input.Code) ||
                !await users.VerifyTwoFactorTokenAsync(user, TokenOptions.DefaultAuthenticatorProvider, input.Code))
                return Results.BadRequest();
            if (!(await users.SetTwoFactorEnabledAsync(user, true)).Succeeded) return Results.Conflict();
            var codes = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 8);
            await signIn.SignOutAsync();
            return Results.Ok(new { codes });
        }).RequireAuthorization().RequireRateLimiting("login");
        routes.MapPost("/recovery", async Task<IResult> (MfaInput input, SignInManager<IdentityUser> signIn) =>
        {
            if (string.IsNullOrEmpty(input.Code) || !(await signIn.TwoFactorRecoveryCodeSignInAsync(input.Code)).Succeeded)
                return Results.Unauthorized();
            return Results.NoContent();
        }).RequireRateLimiting("login");
        routes.MapPost("/logout", async (SignInManager<IdentityUser> manager) => await manager.SignOutAsync());
        routes.MapPost("/notifications/{id:guid}/read", async Task<IResult> (Guid id, HttpContext c, Store db) =>
        {
            var owner = c.UserId();
            var row = await db.Notices.SingleOrDefaultAsync(n => n.Owner == owner && n.Id == id);
            if (row == null) return Results.NotFound();
            row.Read = true;
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).RequireAuthorization();

        routes.MapGet("/admin/metrics", async Task<IResult> (DateOnly start, DateOnly end, Store db) =>
        {
            if (start.Year < 2000 || end.Year > 2100 || end < start || end.DayNumber - start.DayNumber > 365)
                return Results.BadRequest();
            static long Midnight(DateOnly day) => new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue),
                TimeSpan.FromMinutes(330)).ToUnixTimeSeconds();
            var from = Midnight(start);
            var until = Midnight(end.AddDays(1));
            var orders = db.Purchases.Where(o => o.Created >= from && o.Created < until);
            var usage = db.Downloads.Where(d => d.Created >= from && d.Created < until);
            var grants = db.Allowances.Where(a => a.Issued >= from && a.Issued < until);
            return Results.Ok(new {
                environment = "test",
                starters = await orders.Select(o => o.Owner).Distinct().CountAsync(),
                buyers = await grants.Select(a => a.Owner).Distinct().CountAsync(),
                exporters = await usage.Select(d => d.Owner).Distinct().CountAsync(),
                checkouts = await orders.GroupBy(o => new { o.Plan, o.Status })
                    .Select(g => new { g.Key.Plan, g.Key.Status, count = g.Count() }).ToListAsync(),
                exports = await usage.GroupBy(o => o.Plan).Select(g => new { plan = g.Key, count = g.Count() }).ToListAsync()
            });
        }).RequireAuthorization("admin");
    }
}
public record MfaInput(string Code);

public record PasswordInput(string Password);

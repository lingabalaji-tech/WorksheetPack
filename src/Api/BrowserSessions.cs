using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace WorksheetPack;

public sealed class BrowserSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string AccountId { get; set; }
    public long IdleUntil { get; set; }
    public long Limit { get; set; }
}

public sealed class SessionBinding : IAntiforgeryAdditionalDataProvider
{
    public string GetAdditionalData(HttpContext context) =>
        context.Items[typeof(BrowserSession)] is BrowserSession s ? s.Id.ToString("N") : "guest";
    public bool ValidateAdditionalData(HttpContext context, string additionalData) =>
        additionalData == GetAdditionalData(context);
}

public static class BrowserSessions
{
    public const int IdleSeconds = 300;
    private const string Key = "wp.sid";
    private static long Now(HttpContext c) =>
        c.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow().ToUnixTimeSeconds();

    public static void Configure(CookieAuthenticationOptions options)
    {
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = false;
        var validateIdentity = options.Events.OnValidatePrincipal;
        options.Events.OnValidatePrincipal = async ctx =>
        {
            var c = ctx.HttpContext;
            if (!ctx.Properties.Items.TryGetValue(Key, out var value) || !Guid.TryParse(value, out var id))
            {
                ctx.RejectPrincipal();
                return;
            }
            var owner = ctx.Principal!.FindFirstValue(ClaimTypes.NameIdentifier);
            var now = Now(c);
            var row = await c.RequestServices.GetRequiredService<Store>().BrowserSessions.AsNoTracking()
                .SingleOrDefaultAsync(s => s.Id == id && s.AccountId == owner && s.IdleUntil > now && s.Limit > now);
            if (row == null) { ctx.RejectPrincipal(); return; }
            c.Items[typeof(BrowserSession)] = row;
            await validateIdentity(ctx);
            if (ctx.Principal == null) c.Items.Remove(typeof(BrowserSession));
        };
        options.Events.OnSigningIn = async ctx =>
        {
            var c = ctx.HttpContext;
            var db = c.RequestServices.GetRequiredService<Store>();
            var now = Now(c);
            var owner = ctx.Principal!.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var current = c.Items[typeof(BrowserSession)] as BrowserSession;
            // Identity refreshes the existing ticket during authenticator setup.
            if (current != null && current.AccountId == owner &&
                ctx.Properties.Items.TryGetValue(Key,out var key) && key == current.Id.ToString("N")) return;
            if (current != null) await Revoke(c);
            await db.BrowserSessions.Where(s => s.IdleUntil <= now).ExecuteDeleteAsync();
            var session = new BrowserSession { AccountId = owner, IdleUntil = now + IdleSeconds,
                Limit = now + (long)options.ExpireTimeSpan.TotalSeconds };
            db.BrowserSessions.Add(session);
            await db.SaveChangesAsync();
            ctx.Properties.Items[Key] = session.Id.ToString("N");
        };
        options.Events.OnSigningOut = ctx => Revoke(ctx.HttpContext);
    }

    private static async Task Revoke(HttpContext c)
    {
        if (c.Items[typeof(BrowserSession)] is BrowserSession s)
            await c.RequestServices.GetRequiredService<Store>().BrowserSessions
                .Where(x => x.Id == s.Id && x.AccountId == s.AccountId).ExecuteDeleteAsync();
    }

    public static async Task<IResult> Renew(HttpContext c, Store db)
    {
        if (c.Items[typeof(BrowserSession)] is not BrowserSession session) return Results.Unauthorized();
        var now = Now(c);
        var until = Math.Min(now + IdleSeconds, session.Limit);
        var updated = await db.BrowserSessions
            .Where(x => x.Id == session.Id && x.AccountId == session.AccountId && x.IdleUntil > now && x.Limit > now)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.IdleUntil, x => x.IdleUntil > until ? x.IdleUntil : until));
        return updated == 1 ? Results.Ok(new { expiresIn = until - now }) : Results.Unauthorized();
    }
}

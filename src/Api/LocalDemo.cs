using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using System.Net;
namespace WorksheetPack;

internal static class LocalDemo
{
    public static bool Enabled(WebApplicationBuilder builder, string? connection)
    {
        if (builder.Configuration["BILLING_MODE"] != "local_demo") return false;
        var sql = new SqlConnectionStringBuilder(connection);
        if (!builder.Environment.IsDevelopment() || sql.InitialCatalog != "WorksheetPackDemo" ||
            sql.DataSource != "127.0.0.1,14339" || sql.UserID != "wp_demo")
            throw new InvalidOperationException("Local demo requires its own development database and login.");
        return true;
    }

    public static void MapDemo(this WebApplication app)
    {
        app.MapPost("/api/v1/demo/plan", async Task<IResult> (CheckoutRequest input, Store db, HttpContext c, TimeProvider clock) =>
        {
            if (c.Connection.RemoteIpAddress is not { } ip || !IPAddress.IsLoopback(ip)) return Results.Forbid();
            if (input.Plan is not ("free" or "weekly" or "monthly")) return Results.BadRequest();
            var owner = c.UserId();
            await using var tx = await db.Database.BeginTransactionAsync();
            await PackLibrary.Lock(db,owner);
            var now = clock.GetUtcNow().ToUnixTimeSeconds();
            var active = await db.Allowances.Where(a => a.Owner == owner && a.Current).ToListAsync();
            if (input.Plan == "monthly" && active.Any(a => a.End > now)) return Results.Conflict();
            foreach (var a in active)
                if (input.Plan == "free" || a.End > 0) a.Current = false;
            if (input.Plan != "free")
            {
                var plus = input.Plan == "monthly";
                var order = new Purchase { Owner=owner, Plan=input.Plan, Amount=0, Created=now, Open=false, Status="demo" };
                db.Purchases.Add(order);
                db.Allowances.Add(new Allowance { Owner=owner, Id="demo_"+order.Id.ToString("N"), OrderId=order.Id,
                    Issued=now, End=plus ? clock.GetUtcNow().AddMonths(1).ToUnixTimeSeconds() : 0, Quota=plus ? 10 : 1 });
            }
            db.Notices.Add(new Notice { Owner=owner, Created=now, Message=$"Demo plan changed to {input.Plan}. No charge." });
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return Results.NoContent();
        }).RequireAuthorization().RequireRateLimiting("login");
    }
}

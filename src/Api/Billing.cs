using System.Data;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace WorksheetPack;

public record CheckoutRequest(string Plan, bool Live = false);

public sealed class Razorpay(IConfiguration config, IHttpClientFactory factory, IHostEnvironment environment)
{
    readonly string key = config["RZP_KEY_ID"] ?? "";
    readonly string secret = config["RZP_KEY_SECRET"] ?? "";
    readonly string hook = config["RZP_WEBHOOK_SECRET"] ?? "";
    public string PlanId { get; } = config["RZP_PLAN_ID"] ?? "";
    readonly string account = config["RZP_ACCOUNT_ID"] ?? "";
    readonly string mode = config["BILLING_MODE"] ?? "";
    readonly string database = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(
        config.GetConnectionString("WorksheetPack") ?? "").InitialCatalog;
    readonly bool production = environment.IsProduction();
    readonly bool allowLiveCheckout = config["RZP_LIVE_CHECKOUT"] == "true";
    public bool Live => mode == "razorpay_live";
    public bool Ready => (Live
        ? production && database == "WorksheetPackLive" &&
          System.Text.RegularExpressions.Regex.IsMatch(account, @"^acc_[a-zA-Z0-9]+$") &&
          key.StartsWith("rzp_live_", StringComparison.Ordinal)
        : mode == "razorpay_test" && !database.Equals("WorksheetPackLive", StringComparison.OrdinalIgnoreCase) &&
          key.StartsWith("rzp_test_", StringComparison.Ordinal)) && key.Length > 9 &&
        !string.IsNullOrWhiteSpace(secret) && !string.IsNullOrWhiteSpace(hook) && hook != secret &&
        System.Text.RegularExpressions.Regex.IsMatch(PlanId, @"^plan_[a-zA-Z0-9]+$");

    public bool Available(HttpContext ctx) => Ready && (!Live || ctx.Request.IsHttps);
    public bool CanCheckout(HttpContext ctx) => Available(ctx) && (!Live || allowLiveCheckout);
    public bool MatchesMerchant(JsonElement payload) => !Live || payload.Text("account_id") == account;

    public bool Verify(byte[] raw, string signature)
    {
        if (!Ready || signature.Length != 64) return false;
        try
        {
            return CryptographicOperations.FixedTimeEquals(Convert.FromHexString(signature),
                HMACSHA256.HashData(Encoding.UTF8.GetBytes(hook), raw));
        }
        catch (FormatException) { return false; }
    }

    public async Task<JsonElement> Send(string path, object? body = null)
    {
        if (!Ready) throw new InvalidOperationException();
        using var client = factory.CreateClient("payments");
        using var request = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post,
            "https://api.razorpay.com/v1/" + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes(key + ":" + secret)));
        if (body != null) request.Content = JsonContent.Create(body);
        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public static bool SafeLink(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https" &&
        uri.IsDefaultPort && uri.UserInfo.Length == 0 && uri.Host is "rzp.io" or "rzp.in" or "razorpay.com";

    public async Task<bool> ValidPlan()
    {
        var plan = await Send("plans/" + PlanId);
        var item = plan.GetProperty("item");
        return plan.Text("id") == PlanId && plan.Text("period") == "monthly" && plan.Number("interval") == 1 &&
            item.Number("amount") == 4900 && item.Text("currency") == "INR";
    }

    public async Task<JsonElement> Create(Purchase order)
    {
        var reference = order.Id.ToString("N");
        if (order.Plan == "weekly")
            return await Send("payment_links", new {
                amount = order.Amount, currency = "INR", accept_partial = false,
                notify = new { sms = false, email = false }, reminder_enable = false,
                reference_id = reference, description = Live ? "WorksheetPack Weekly Workbook" : "WorksheetPack Weekly test workbook"
            });
        return await Send("subscriptions", new {
            plan_id = PlanId, total_count = 12, quantity = 1, customer_notify = 0,
            notes = new { order_id = reference }
        });
    }
}

public static class Billing
{
    public static string? Text(this JsonElement obj, string key) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var value)
            && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    public static long Number(this JsonElement obj, string key) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var value)
            && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var n) ? n : -1;

    public static void MapBilling(this WebApplication app)
    {
        var api = app.MapGroup("/api/v1");
        api.MapPost("/checkouts", Checkout).RequireAuthorization().RequireRateLimiting("login");
        api.MapPost("/subscriptions/{id:guid}/cancel", Cancel).RequireAuthorization().RequireRateLimiting("login");
        api.MapPost("/webhooks/razorpay", Hook);
    }

    static async Task<IResult> Checkout(CheckoutRequest request, HttpContext ctx, Store db,
        Razorpay gateway, TimeProvider clock, IServiceProvider services)
    {
        if (!gateway.CanCheckout(ctx)) return Results.StatusCode(503);
        if (request.Live != gateway.Live) return Results.Conflict();
        if (request.Plan is not ("weekly" or "monthly")) return Results.BadRequest();
        var owner = ctx.UserId();
        var now = clock.GetUtcNow().ToUnixTimeSeconds();
        var monthly = request.Plan == "monthly";
        var previous = await db.Purchases.SingleOrDefaultAsync(p => p.Owner == owner && p.Open && p.Plan == request.Plan);
        if (previous != null)
            return previous.Status == "pending" && Razorpay.SafeLink(previous.Link)
                ? Results.Ok(new { previous.Id, url = previous.Link }) : Results.Conflict();
        if (monthly && await db.Allowances.AnyAsync(a => a.Owner == owner && a.Current && a.End > now))
            return Results.Conflict();
        var catalog = services.GetService<Catalog>();
        var price = monthly ? 4900 : 1900;
        if (catalog == null || !await catalog.Plans.AnyAsync(p => p.Code == request.Plan && p.Published
            && p.AmountPaise == price && p.Quota == (monthly ? 10 : 1) && p.Period == (monthly ? "billing-month" : "once")))
            return Results.StatusCode(503);

        var order = new Purchase { Owner = owner, Plan = request.Plan, Created = now,
            Amount = price, ProviderPlan = monthly ? gateway.PlanId : null };
        try
        {
            if (monthly && !await gateway.ValidPlan()) return Results.StatusCode(503);
            db.Purchases.Add(order);
            await db.SaveChangesAsync();
            var result = await gateway.Create(order);
            var provider = result.Text("id");
            var url = result.Text("short_url");
            if (provider == null || !provider.StartsWith(monthly ? "sub_" : "plink_", StringComparison.Ordinal)
                || !Razorpay.SafeLink(url)) return Results.StatusCode(502);
            order.Provider = provider;
            order.Link = url;
            order.Status = "pending";
            await db.SaveChangesAsync();
            return Results.Ok(new { order.Id, url });
        }
        catch (DbUpdateException) { return Results.Conflict(); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException)
        {
            // Preserve the reservation on an ambiguous provider response.
            return Results.StatusCode(502);
        }
    }

    static async Task<IResult> Cancel(Guid id, HttpContext ctx, Store db, Razorpay gateway, TimeProvider clock)
    {
        if (!gateway.Available(ctx)) return Results.StatusCode(503);
        var owner = ctx.UserId();
        var p = await db.Purchases.SingleOrDefaultAsync(p => p.Owner == owner && p.Id == id && p.Plan == "monthly");
        if (p == null) return Results.NotFound();
        if (p.Status == "ending") return Results.NoContent();
        if (p.Status != "active" || p.Provider == null) return Results.Conflict();
        var result = await gateway.Send("subscriptions/" + Uri.EscapeDataString(p.Provider) + "/cancel",
            new { cancel_at_cycle_end = true });
        if (result.Text("id") != p.Provider) return Results.StatusCode(502);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        await db.Entry(p).ReloadAsync();
        if (p.Status == "active")
        {
            p.Status = "ending";
            db.Notices.Add(new Notice { Owner = owner, Created = clock.GetUtcNow().ToUnixTimeSeconds(),
                Message = "Renewal stopped. Your current Plus allowance remains available until its expiry." });
            await db.SaveChangesAsync();
        }
        await tx.CommitAsync();
        return Results.NoContent();
    }

    static async Task<IResult> Hook(HttpContext ctx, Store db, Razorpay gateway, TimeProvider clock)
    {
        if (!gateway.Available(ctx)) return Results.StatusCode(503);
        using var buffer = new MemoryStream();
        await ctx.Request.Body.CopyToAsync(buffer);
        var bytes = buffer.ToArray();
        if (!gateway.Verify(bytes, ctx.Request.Headers["X-Razorpay-Signature"].ToString()))
            return Results.Unauthorized();
        try
        {
            using var json = JsonDocument.Parse(bytes);
            var root = json.RootElement;
            if (!gateway.MatchesMerchant(root)) return Results.Unauthorized();
            var kind = root.Text("event");
            if (kind is not ("subscription.charged" or "subscription.cancelled" or "subscription.completed"
                or "payment_link.paid" or "payment_link.expired" or "payment_link.cancelled"))
                return Results.NoContent();
            var payload = root.GetProperty("payload");
            var monthly = kind.StartsWith("subscription.", StringComparison.Ordinal);
            var entity = payload.GetProperty(monthly ? "subscription" : "payment_link").GetProperty("entity");
            var provider = entity.Text("id");
            if (string.IsNullOrEmpty(provider)) return Results.BadRequest();
            var now = clock.GetUtcNow().ToUnixTimeSeconds();
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var order = await db.Purchases.SingleOrDefaultAsync(p => p.Provider == provider);
            if (order == null) return Results.NotFound();
            if (monthly != (order.Plan == "monthly")) return Results.BadRequest();
            if (monthly)
            {
                if (entity.Text("plan_id") != order.ProviderPlan || entity.Number("quantity") != 1 ||
                    entity.GetProperty("notes").Text("order_id") != order.Id.ToString("N"))
                    return Results.BadRequest();
            }
            else if (entity.Text("reference_id") != order.Id.ToString("N") ||
                entity.Number("amount") != order.Amount || entity.Text("currency") != "INR")
                return Results.BadRequest();

            string message;
            if (kind is "subscription.cancelled" or "subscription.completed" or "payment_link.expired" or "payment_link.cancelled")
            {
                if (!order.Open) return Results.NoContent();
                order.Status = kind.Split('.')[1];
                order.Open = false;
                message = monthly ? "Plus renewal ended. Paid time is preserved." : "Weekly checkout closed.";
            }
            else
            {
                var payment = payload.GetProperty("payment").GetProperty("entity");
                var id = payment.Text("id");
                if (id == null || !id.StartsWith("pay_", StringComparison.Ordinal) ||
                    payment.Text("status") != "captured" || payment.Number("amount") != order.Amount ||
                    payment.Text("currency") != "INR" || order.Amount != (monthly ? 4900 : 1900))
                    return Results.BadRequest();
                if (!monthly && (entity.Text("status") != "paid" || entity.Number("amount_paid") != order.Amount))
                    return Results.BadRequest();
                var end = monthly ? entity.Number("current_end") : 0;
                if (await db.Allowances.AnyAsync(a => a.Id == id || (a.OrderId == order.Id && a.End == end)))
                    return Results.NoContent();
                if (!order.Open) return Results.Conflict();
                if (monthly)
                {
                    if (end <= now || entity.Number("current_start") > now || entity.Number("current_start") <= 0)
                        return Results.BadRequest();
                    var previous = await db.Allowances
                        .Where(a => a.Owner == order.Owner && a.Current && a.End > 0).ToListAsync();
                    if (previous.Any(a => a.End >= end)) return Results.NoContent();
                    foreach (var old in previous) old.Current = false;
                }
                db.Allowances.Add(new Allowance { Id = id, Owner = order.Owner, OrderId = order.Id,
                    Issued = now, End = end, Quota = monthly ? 10 : 1 });
                order.Open = monthly;
                order.Status = monthly ? order.Status == "ending" ? "ending" : "active" : "paid";
                message = monthly ? "Plus payment confirmed. 10 workbooks available this cycle." :
                    "Weekly payment confirmed. One workbook credit added.";
            }
            order.Link = null;
            db.Notices.Add(new Notice { Owner = order.Owner, Created = now, Message = message });
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return Results.NoContent();
        }
        catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException or JsonException)
        {
            return Results.BadRequest();
        }
    }
}

using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;

namespace WorksheetPack;

public record ExportRequest(Recipe Recipe, uint Seed, string Tier);
public record Question(string Prompt, int Answer);

public static class Exports
{
    public static string DaySlot(long now) => "day-" + (now + 19800) / 86400;

    public static Question[][] Generate(Recipe recipe, uint seed)
    {
        if (recipe.Version == 2) return GeneratorV2.Generate(recipe,seed);
        var state = seed;
        int Next(int cap)
        {
            state = unchecked(state * 1664525u + 1013904223u);
            return (int)((long)state * cap >> 32);
        }
        var level = recipe.Difficulty switch { "Easy" => 1, "Hard" => 3, _ => 2 };
        var range = recipe.Grade * level * 5;
        var days = new List<Question[]>();
        for (int day = 0; day < recipe.Days; day++)
        {
            var questions = new List<Question>();
            for (int i = 0; i < recipe.Arithmetic; i++)
            {
                var x = Next(6 + level * 3) + 1;
                questions.Add(new($"{recipe.Table} × {x}", recipe.Table * x));
            }
            for (int i = 0; i < recipe.Fractions; i++)
            {
                var d = 2 + Next(level + 1);
                var x = 1 + Next(range / d);
                questions.Add(new($"1/{d} of {x * d}", x));
            }
            for (int i = 0; i < recipe.Stories; i++)
            {
                var x = 2 + Next(4 * level);
                var y = 2 + Next(recipe.Grade + 2);
                questions.Add(new($"{x} bags each hold {y} oranges. How many oranges in all?", x * y));
            }
            for (int i = 0; i < recipe.Mental; i++)
            {
                var x = Next(range) + 1;
                var y = Next(range) + 1;
                questions.Add(new($"{x} + {y}", x + y));
            }
            for (int i = 0; i < recipe.Money; i++)
            {
                var cost = 1 + Next(range);
                var change = 1 + Next(range);
                questions.Add(new($"Spend ₹{cost} from ₹{cost + change}. Change in rupees?", change));
            }
            for (int i = 0; i < recipe.Time; i++)
            {
                var h = 1 + Next(level * 3);
                var m = Next(12) * 5;
                questions.Add(new($"How many minutes in {h} h {m} min?", 60 * h + m));
            }
            days.Add(questions.ToArray());
        }
        return days.ToArray();
    }

    private static string Fingerprint(Recipe recipe, uint Seed, bool free)
    {
        if (recipe.Arithmetic == 0) recipe = recipe with { Table = 1 };
        var key = JsonSerializer.SerializeToUtf8Bytes(new { version = recipe.Version == 2 ? 2 : 1, recipe, Seed, free });
        return Convert.ToHexString(SHA256.HashData(key));
    }

    public static void MapExports(this WebApplication app)
    {
        app.MapPost("/api/v1/exports/options", async Task<IResult> (PackSettings input, Store db, HttpContext c, TimeProvider clock) =>
        {
            if (input.Recipe?.Review() is not { } quote) return Results.BadRequest();
            var owner = c.PrincipalId();
            var slot = DaySlot(clock.GetUtcNow().ToUnixTimeSeconds());
            var free = Fingerprint(quote.FreeCopy,input.Seed,true);
            var full = Fingerprint(input.Recipe,input.Seed,false);
            var rows = await db.Downloads.Where(d => d.Owner == owner &&
                (d.Slot == slot || d.Fingerprint == free || d.Fingerprint == full))
                .Select(d => new {d.Slot,d.Fingerprint}).ToListAsync();
            return Results.Ok(new {
                available = !rows.Any(d => d.Slot == slot),
                freeRepeat = rows.Any(d => d.Fingerprint == free),
                fullRepeat = rows.Any(d => d.Fingerprint == full)
            });
        }).RequireRateLimiting("exports");
        app.MapPost("/api/v1/exports", async Task<IResult> (ExportRequest input, Store db, HttpContext ctx, TimeProvider clock) =>
        {
            if (input.Recipe?.Review() is not { } quote || input.Tier is not ("free" or "weekly" or "monthly"))
                return Results.BadRequest();
            var free = input.Tier == "free";
            if (!free && ctx.User.Identity?.IsAuthenticated != true) return Results.Unauthorized();
            var owner = ctx.PrincipalId();
            var recipe = free ? quote.FreeCopy : input.Recipe;
            if (recipe.Arithmetic == 0) recipe = recipe with { Table = 1 };
            var fingerprint = Fingerprint(recipe, input.Seed, free);
            var document = JsonSerializer.Serialize(Generate(recipe, input.Seed), JsonSerializerOptions.Web);
            var now = clock.GetUtcNow().ToUnixTimeSeconds();
            try
            {
                await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
                if (db.Database.IsSqlServer())
                {
                    var resource = "worksheet-export:" + owner;
                    await db.Database.ExecuteSqlInterpolatedAsync($@"
                        DECLARE @result int;
                        EXEC @result = sys.sp_getapplock @Resource={resource},
                            @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=5000;
                        IF @result < 0 THROW 51001, 'Export busy', 1;");
                }
                var prior = await db.Downloads.SingleOrDefaultAsync(d => d.Owner == owner && d.Fingerprint == fingerprint);
                if (prior != null) return Results.Ok(new { prior.Id, repeat = true });
                string slot = DaySlot(now);
                string? payment = null;
                if (free)
                {
                    if (await db.Downloads.AnyAsync(d => d.Owner == owner && d.Slot == slot))
                        return Results.StatusCode(402);
                }
                else
                {
                    var grant = await db.Allowances
                        .Where(a => a.Owner == owner && a.Current && (a.End == 0 || a.End > now))
                        .Select(a => new { a.Id, a.End, a.Issued, a.Quota, Used = db.Downloads.Count(d => d.Payment == a.Id) })
                        .Where(a => a.Used < a.Quota)
                        .OrderBy(a => a.End == 0).ThenBy(a => a.Issued).ThenBy(a => a.Id)
                        .FirstOrDefaultAsync();
                    if (grant == null) return Results.StatusCode(402);
                    if ((grant.End == 0) != (input.Tier == "weekly")) return Results.Conflict();
                    payment = grant.Id;
                    slot = payment + "-" + grant.Used;
                }
                var row = new Download { Owner = owner, Plan = input.Tier, Created = now, Slot = slot,
                    Fingerprint = fingerprint, Payment = payment, Document = document };
                db.Downloads.Add(row);
                await db.SaveChangesAsync();
                await tx.CommitAsync();
                return Results.Ok(new { row.Id, repeat = false });
            }
            catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 or 1205 })
            { return Results.Conflict(); }
            catch (InvalidOperationException ex) when (ex.InnerException is SqlException { Number: 1205 })
            { return Results.Conflict(); }
            catch (SqlException ex) when (ex.Number is 1205 or 51001) { return Results.Conflict(); }
        }).RequireRateLimiting("exports");
        app.MapGet("/api/v1/exports/{id:guid}/teacher", async Task<IResult> (Guid id, Store db, HttpContext ctx, TimeProvider clock) =>
        {
            var owner = ctx.PrincipalId();
            var now = clock.GetUtcNow().ToUnixTimeSeconds();
            var document = await db.Downloads
                .Where(d => d.Id == id && d.Owner == owner && d.Payment != null &&
                    db.Allowances.Any(a => a.Owner == owner && a.Current && a.End > now))
                .Select(d => d.Document).SingleOrDefaultAsync();
            return document == null ? Results.NotFound() : Results.Text(document, "application/json", Encoding.UTF8);
        }).RequireAuthorization();
        app.MapGet("/api/v1/exports/{id:guid}/document", async Task<IResult> (Guid id, Store db, HttpContext ctx) =>
        {
            var owner = ctx.PrincipalId();
            var doc = await db.Downloads.Where(d => d.Id == id && d.Owner == owner).Select(d => d.Document).SingleOrDefaultAsync();
            return doc == null ? Results.NotFound() : Results.Text(doc, "application/json", Encoding.UTF8);
        });
    }
}

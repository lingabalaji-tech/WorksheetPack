using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace WorksheetPack;

public sealed class SavedPack
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string AccountId { get; set; }
    public required string Settings { get; set; }
    public long Created { get; set; }
}
public record PackSettings(Recipe Recipe, uint Seed);

public static class PackLibrary
{
    public static async Task<object[]> Read(Store db, string owner)
    {
        var rows = await db.SavedPacks.AsNoTracking().Where(p => p.AccountId == owner)
            .OrderBy(p => p.Created).ThenBy(p => p.Id).ToListAsync();
        return rows.Select(p => {
            var settings = JsonSerializer.Deserialize<PackSettings>(p.Settings)!;
            return (object)new { p.Id, settings.Recipe, settings.Seed };
        }).ToArray();
    }

    public static async Task Lock(Store db, string owner)
    {
        if (db.Database.IsSqlServer())
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT Id FROM AspNetUsers WITH (UPDLOCK,HOLDLOCK) WHERE Id = {owner}");
    }

    public static void MapLibrary(this WebApplication app)
    {
        var routes = app.MapGroup("/api/v1/packs").RequireAuthorization();
        routes.MapPost("", async Task<IResult> (PackSettings input, HttpContext c, Store db, TimeProvider clock) =>
        {
            if (input.Recipe?.Review() == null || input.Recipe.Grade is < 2 or > 5 || input.Recipe.Table > 12)
                return Results.BadRequest();
            var owner = c.UserId();
            var json = JsonSerializer.Serialize(input);
            await using var tx = await db.Database.BeginTransactionAsync();
            await Lock(db, owner);
            var now = clock.GetUtcNow().ToUnixTimeSeconds();
            var existing = await db.SavedPacks.Where(p => p.AccountId == owner).ToListAsync();
            if (existing.Any(p => p.Settings == json)) return Results.NoContent();
            var plus = await db.Allowances.AnyAsync(a => a.Owner == owner && a.Current && a.End > now);
            if (existing.Count >= (plus ? 10 : 1)) return Results.Conflict();
            db.SavedPacks.Add(new SavedPack { AccountId = owner, Created = now, Settings = json });
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return Results.NoContent();
        });
        routes.MapPost("/{id:guid}/remove", async Task<IResult> (Guid id, HttpContext c, Store db) =>
        {
            var owner = c.UserId();
            return await db.SavedPacks.Where(p => p.AccountId == owner && p.Id == id).ExecuteDeleteAsync() == 1
                ? Results.NoContent() : Results.NotFound();
        });
    }
}

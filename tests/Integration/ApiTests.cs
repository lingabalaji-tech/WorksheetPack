using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WorksheetPack;
using Xunit;

public class ApiTests : IDisposable
{
    readonly SqliteConnection connection = new("Data Source=:memory:");
    readonly WebApplicationFactory<Program> host;
    public ApiTests()
    {
        connection.Open();
        host = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b
            .UseEnvironment("Testing")
            .UseContentRoot(Path.GetFullPath("../../../../../src/Api", AppContext.BaseDirectory))
            .ConfigureServices(s => s.AddDbContext<Store>(o => o.UseSqlite(connection))));
        using var scope = host.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<Store>().Database.EnsureCreated();
    }
    public void Dispose() { host.Dispose(); connection.Dispose(); }

    static async Task<JsonElement> Session(HttpClient client)
    {
        var data = await client.GetFromJsonAsync<JsonElement>("/api/v1/session");
        client.DefaultRequestHeaders.Remove("X-Worksheet-Token");
        client.DefaultRequestHeaders.Add("X-Worksheet-Token", data.GetProperty("token").GetString());
        return data;
    }

    [Fact]
    public async Task GuestLimitRepeatAndOwnership()
    {
        using var client = host.CreateClient();
        var recipe = new Recipe(4,7,"Medium",7,0,4,2,0,0,2);
        var request = new ExportRequest(recipe, 12, "free");
        const string path = "/api/v1/exports";
        Assert.Equal(HttpStatusCode.Forbidden,(await client.PostAsJsonAsync(path, request)).StatusCode);
        await Session(client);
        var first = await client.PostAsJsonAsync(path, request);
        first.EnsureSuccessStatusCode();
        var id = (await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var doc = $"{path}/{id}/document";
        Assert.Equal(8,(await client.GetFromJsonAsync<Question[][]>(doc))!.Single().Length);
        using var other = host.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(doc)).StatusCode);
        var again = await client.PostAsJsonAsync(path, request);
        Assert.True((await again.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("repeat").GetBoolean());
        Assert.Equal(402,(int)(await client.PostAsJsonAsync(path, request with {Seed = 13})).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.PostAsJsonAsync(path, request with {Tier="weekly"})).StatusCode);
    }

    [Fact]
    public async Task AdultSessionIsolatedFromAdminAndGuest()
    {
        using var client = host.CreateClient();
        await Session(client);
        var credentials = new Credentials("test@example.invalid","Fixture-Password-123!");
        (await client.PostAsJsonAsync("/api/v1/register",credentials)).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync("/api/v1/login",credentials)).EnsureSuccessStatusCode();
        Assert.True((await Session(client)).GetProperty("signed").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync("/api/v1/admin/metrics?start=2026-01-01&end=2026-01-31")).StatusCode);
        (await client.PostAsync("/api/v1/logout",null)).EnsureSuccessStatusCode();
        Assert.False((await Session(client)).GetProperty("signed").GetBoolean());
    }
}

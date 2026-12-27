using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using System.Security.Cryptography;
using System.Text;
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
        var sql = Environment.GetEnvironmentVariable("WP_TEST_LOCALDB") == "1";
        var cs = @"Server=(localdb)\MSSQLLocalDB;Database=WpTest_" + Guid.NewGuid().ToString("N")
            + ";Integrated Security=true;TrustServerCertificate=true";
        host = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b
            .UseEnvironment("Testing")
            .ConfigureAppConfiguration((_,config) => config.AddInMemoryCollection(new Dictionary<string,string?> {
                ["BILLING_MODE"]="razorpay_test", ["RZP_KEY_ID"]="rzp_test_fixture",
                ["RZP_KEY_SECRET"]="fixture", ["RZP_WEBHOOK_SECRET"]="test-only", ["RZP_PLAN_ID"]="plan_fixture"
            }))
            .UseContentRoot(Path.GetFullPath("../../../../../src/Api", AppContext.BaseDirectory))
            .ConfigureServices(s => s.AddDbContext<Store>(o =>
            {
                if (sql) o.UseSqlServer(cs); else o.UseSqlite(connection);
            })));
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SignedEventsAreIdempotent(bool monthly)
    {
        using var client = host.CreateClient();
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Store>();
        var order = new Purchase { Plan = monthly ? "monthly" : "weekly", Owner = "account",
            Provider = monthly ? "sub_1" : "plink_1", Amount = monthly ? 4900 : 1900, ProviderPlan = "plan_fixture" };
        db.Purchases.Add(order);
        await db.SaveChangesAsync();
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        async Task<HttpStatusCode> Send(int amount, string payment, int cycle, bool invalid = false)
        {
            var entity = new { id = order.Provider, reference_id = order.Id.ToString("N"),
                status = monthly ? "active" : "paid", amount = order.Amount, amount_paid = order.Amount,
                currency = "INR", notes = new { order_id = order.Id.ToString("N") }, plan_id = "plan_fixture",
                current_start = now - 5, current_end = now + cycle * 1000, quantity = 1 };
            var json = JsonSerializer.Serialize(new {
                @event = monthly ? "subscription.charged" : "payment_link.paid",
                payload = new { payment = new { entity = new { id = payment, amount, status = "captured", currency = "INR" } },
                    subscription = new { entity }, payment_link = new { entity } }
            });
            var sig = Convert.ToHexString(HMACSHA256.HashData("test-only"u8, Encoding.UTF8.GetBytes(json)));
            var body = new StringContent(json + (invalid ? " " : ""), Encoding.UTF8,"application/json");
            body.Headers.Add("X-Razorpay-Signature",sig);
            return (await client.PostAsync("/api/v1/webhooks/razorpay", body)).StatusCode;
        }
        Assert.Equal(HttpStatusCode.Unauthorized,await Send(order.Amount,"pay_a",1,true));
        Assert.Equal(HttpStatusCode.BadRequest,await Send(1,"pay_a",1));
        Assert.Empty(await db.Allowances.ToListAsync());
        Assert.Equal(HttpStatusCode.NoContent,await Send(order.Amount,"pay_a",1));
        Assert.Equal(HttpStatusCode.NoContent,await Send(order.Amount,"pay_a",1));
        Assert.Equal(HttpStatusCode.NoContent,await Send(order.Amount,"pay_b",1));
        Assert.Single(await db.Notices.ToListAsync());
        if (monthly) Assert.Equal(HttpStatusCode.NoContent,await Send(order.Amount,"pay_c",2));
        var active = await db.Allowances.SingleAsync(a => a.Current);
        Assert.Equal(monthly ? 10 : 1,active.Quota);
        Assert.Equal(monthly ? 2 : 1,await db.Notices.CountAsync());
    }

    [Fact]
    public async Task LastCreditAndNotificationOwnership()
    {
        using var client = host.CreateClient();
        await Session(client);
        var credentials = new Credentials("paid@example.invalid","Fixture-Password-123!");
        (await client.PostAsJsonAsync("/api/v1/register",credentials)).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync("/api/v1/login",credentials)).EnsureSuccessStatusCode();
        await Session(client);
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Store>();
        var owner = (await db.Users.SingleAsync()).Id;
        var purchase = new Purchase { Owner = owner, Plan = "weekly", Amount = 1900, Open = false, Status = "paid" };
        var notice = new Notice {Owner = owner, Message = "Test activation"};
        db.Add(purchase);
        db.Add(notice);
        db.Add(new Allowance {Owner = owner, Id = "pay_fixture", OrderId = purchase.Id, Quota = 1});
        await db.SaveChangesAsync();
        var request = new ExportRequest(new Recipe(4,7,"Medium",7,0,4,2,0,0,2), 1, "weekly");
        const string path = "/api/v1/exports";
        var requests = new[] {request, request with {Seed=2}};
        var responses = db.Database.IsSqlServer()
            ? await Task.WhenAll(requests.Select(r => client.PostAsJsonAsync(path, r)))
            : new[] {await client.PostAsJsonAsync(path,requests[0]),await client.PostAsJsonAsync(path,requests[1])};
        Assert.Single(responses, r => r.IsSuccessStatusCode);
        Assert.Contains(responses, r => (int)r.StatusCode is 402 or 409);
        var winner = Array.FindIndex(responses, r=>r.IsSuccessStatusCode);
        var id = (await responses[winner].Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(56,(await client.GetFromJsonAsync<Question[][]>($"{path}/{id}/document"))!.Sum(d=>d.Length));
        (await client.PostAsJsonAsync(path,requests[winner])).EnsureSuccessStatusCode();
        Assert.Equal(1, await db.Downloads.CountAsync());
        var after = await Session(client);
        Assert.Equal(0,after.GetProperty("weekly").GetInt32());
        var read = $"/api/v1/notifications/{notice.Id}/read";
        using var other = host.CreateClient();
        await Session(other);
        Assert.Equal(HttpStatusCode.Unauthorized,(await other.PostAsync(read,null)).StatusCode);
        (await client.PostAsync(read,null)).EnsureSuccessStatusCode();
        Assert.True((await Session(client)).GetProperty("notices")[0].GetProperty("read").GetBoolean());
    }

    [Fact]
    public async Task AdminRequiresRoleAndAuthenticator()
    {
        using var client = host.CreateClient();
        await Session(client);
        var credentials = new Credentials("admin@example.invalid","Fixture-Password-123!");
        (await client.PostAsJsonAsync("/api/v1/register",credentials)).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync("/api/v1/login",credentials)).EnsureSuccessStatusCode();
        await Session(client);
        (await client.PostAsJsonAsync("/api/v1/authenticator/start",new { credentials.Password })).EnsureSuccessStatusCode();
        await Session(client);
        using var scope = host.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var user = (await users.FindByEmailAsync(credentials.Email))!;
        // Generate the six-digit TOTP from the test account's enrollment key.
        var key = await users.GetAuthenticatorKeyAsync(user);
        string CurrentCode()
        {
            var bytes = new List<byte>();
            int bits = 0, buffer = 0;
            foreach (var ch in key!.ToUpperInvariant())
            {
                buffer = (buffer << 5) | "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".IndexOf(ch);
                bits += 5;
                if (bits >= 8) { bits -= 8; bytes.Add((byte)(buffer >> bits)); }
            }
            var step = System.Net.IPAddress.HostToNetworkOrder(DateTimeOffset.UtcNow.ToUnixTimeSeconds()/30);
            var hash = HMACSHA1.HashData(bytes.ToArray(),BitConverter.GetBytes(step));
            var value = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(hash[^1] & 15));
            return ((value & int.MaxValue) % 1000000).ToString("D6");
        }
        var response = await client.PostAsJsonAsync("/api/v1/authenticator/enable",new MfaInput(CurrentCode()));
        response.EnsureSuccessStatusCode();
        await Session(client);
        Assert.True((await roles.CreateAsync(new IdentityRole("Administrator"))).Succeeded);
        using var second = host.Services.CreateScope();
        var fresh = second.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        Assert.True((await fresh.AddToRoleAsync((await fresh.FindByIdAsync(user.Id))!, "Administrator")).Succeeded);
        var login = await client.PostAsJsonAsync("/api/v1/login",credentials);
        Assert.True((await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("requiresMfa").GetBoolean());
        (await client.PostAsJsonAsync("/api/v1/mfa",new MfaInput(CurrentCode()))).EnsureSuccessStatusCode();
        Assert.True((await Session(client)).GetProperty("admin").GetBoolean());
        (await client.GetAsync("/api/v1/admin/metrics?start=2026-01-01&end=2026-01-31")).EnsureSuccessStatusCode();
    }

    [Fact]
    public void SharedGeneratorFixtures()
    {
        var cases = from level in new[] { "Easy", "Medium", "Hard" }
                    from seed in new uint[] {0, 1, 12345678, uint.MaxValue}
                    from grade in new[] {2, 3, 4, 5}
                    let recipe = new Recipe(grade,7,level,7,2,4,2,3,2,2)
                    select new { recipe, seed, expected = Exports.Generate(recipe,seed) };
        var data = cases.ToArray();
        Assert.All(data, x=>Assert.Equal(105,x.expected.Sum(day=>day.Length)));
        var file = Environment.GetEnvironmentVariable("WP_PARITY_OUTPUT");
        if (!string.IsNullOrEmpty(file))
            File.WriteAllText(file,JsonSerializer.Serialize(data,JsonSerializerOptions.Web));
    }
}

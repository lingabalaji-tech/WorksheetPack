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
    readonly bool useSqlServer;
    public ApiTests()
    {
        connection.Open();
        var password = Environment.GetEnvironmentVariable("WP_TEST_DOCKER_PASSWORD");
        useSqlServer = password != null || Environment.GetEnvironmentVariable("WP_TEST_LOCALDB") == "1";
        var cs = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder {
            DataSource = password == null ? @"(localdb)\MSSQLLocalDB" : "127.0.0.1,14339",
            InitialCatalog = "WpTest_" + Guid.NewGuid().ToString("N"),
            IntegratedSecurity = password == null,
            TrustServerCertificate = true
        };
        if (password != null) { cs.UserID = "sa"; cs.Password = password; }
        host = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b
            .UseEnvironment("Testing")
            .ConfigureAppConfiguration((_,config) => config.AddInMemoryCollection(new Dictionary<string,string?> {
                ["BILLING_MODE"]="razorpay_test", ["RZP_KEY_ID"]="rzp_test_fixture",
                ["RZP_KEY_SECRET"]="fixture", ["RZP_WEBHOOK_SECRET"]="test-only", ["RZP_PLAN_ID"]="plan_fixture"
            }))
            .UseContentRoot(Path.GetFullPath("../../../../../src/Api", AppContext.BaseDirectory))
            .ConfigureServices(s => s.AddDbContext<Store>(o =>
            {
                if (useSqlServer) o.UseSqlServer(cs.ConnectionString); else o.UseSqlite(connection);
            })));
        using var scope = host.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<Store>();
        Assert.Equal(useSqlServer, store.Database.IsSqlServer());
        store.Database.EnsureCreated();
    }
    sealed class GoogleFixture(bool verified) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            object body = request.Method == HttpMethod.Post
                ? new { access_token = "fixture", token_type = "Bearer", expires_in = 3600 }
                : new { id = "google-fixture", email = "social@example.invalid", verified_email = verified };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(body) });
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GoogleCallbackRequiresVerifiedEmailAndReusesAccount(bool verified)
    {
        using var google = host.WithWebHostBuilder(b => b
            .UseSetting("Authentication:Google:ClientId","fixture")
            .UseSetting("Authentication:Google:ClientSecret","fixture-secret")
            .ConfigureServices(s => s.PostConfigure<Microsoft.AspNetCore.Authentication.Google.GoogleOptions>(
                "Google", o => o.Backchannel = new HttpClient(new GoogleFixture(verified)))));
        string? account = null;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            using var client = google.CreateClient(new WebApplicationFactoryClientOptions {
                BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
            var guest = await Session(client);
            var token = guest.GetProperty("token").GetString()!;
            client.DefaultRequestHeaders.Remove("X-Worksheet-Token");
            var start = await client.PostAsync("/api/v1/social/start/Google?next=pricing",
                new FormUrlEncodedContent(new Dictionary<string,string> { ["__RequestVerificationToken"] = token }));
            Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
            var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(start.Headers.Location!.Query);
            Assert.Equal("https://localhost/signin-google", query["redirect_uri"].ToString());
            var callback = await client.GetAsync("/signin-google?code=fixture&state=" + Uri.EscapeDataString(query["state"].ToString()));
            Assert.Equal(HttpStatusCode.Redirect,callback.StatusCode);
            if (!verified)
            {
                Assert.Equal("/?auth=failed#signin",callback.Headers.Location!.ToString());
                Assert.False((await Session(client)).GetProperty("signed").GetBoolean());
                return;
            }
            var result = await client.GetAsync(callback.Headers.Location);
            Assert.Equal("/#pricing",result.Headers.Location!.ToString());
            var session = await Session(client);
            Assert.True(session.GetProperty("signed").GetBoolean());
            account ??= session.GetProperty("accountId").GetString();
            Assert.Equal(account,session.GetProperty("accountId").GetString());
        }
    }

    sealed class PaymentFixture : HttpMessageHandler
    {
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal("api.razorpay.com",request.RequestUri!.Host);
            Assert.Equal("Basic",request.Headers.Authorization?.Scheme);
            if (request.Method == HttpMethod.Get)
            {
                Assert.Equal("/v1/plans/plan_fixture",request.RequestUri.AbsolutePath);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new {
                    id="plan_fixture",period="monthly",interval=1,item=new {amount=4900,currency="INR"}
                }) };
            }
            var body = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
            var monthly = request.RequestUri.AbsolutePath == "/v1/subscriptions";
            if (monthly)
            {
                Assert.Equal("plan_fixture",body.Text("plan_id"));
                Assert.Equal(12,body.Number("total_count"));
                Assert.NotNull(body.GetProperty("notes").Text("order_id"));
            }
            else
            {
                Assert.Equal("/v1/payment_links",request.RequestUri.AbsolutePath);
                Assert.Equal(1900,body.Number("amount"));
                Assert.Equal("INR",body.Text("currency"));
                Assert.Equal("WorksheetPack Weekly Workbook",body.Text("description"));
            }
            Calls++;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new {
                id=monthly?"sub_fixture":"plink_fixture",short_url="https://rzp.io/fixture"
            }) };
        }
    }

    [Theory]
    [InlineData("weekly",1900,1,"once")]
    [InlineData("monthly",4900,10,"billing-month")]
    public async Task LiveCheckoutRequiresLiveClientAndReusesPendingLink(string plan,int price,int quota,string period)
    {
        using var catalogConnection = new SqliteConnection("Data Source=:memory:");
        catalogConnection.Open();
        var provider = new PaymentFixture();
        using var live = host.WithWebHostBuilder(b => b.ConfigureServices(s => {
            s.AddDbContext<Catalog>(o=>o.UseSqlite(catalogConnection));
            s.AddHttpClient("payments").ConfigurePrimaryHttpMessageHandler(()=>provider);
            s.AddSingleton(sp=>new Razorpay(LiveSettings(true),sp.GetRequiredService<IHttpClientFactory>(),new FixtureEnvironment()));
        }));
        using var scope = live.Services.CreateScope();
        var catalog = scope.ServiceProvider.GetRequiredService<Catalog>();
        await catalog.Database.EnsureCreatedAsync();
        catalog.Plans.Add(new Plan {Code=plan,Published=true,AmountPaise=price,Quota=quota,Period=period});
        await catalog.SaveChangesAsync();
        using var client = live.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress=new Uri("https://localhost") });
        var plans = await client.GetFromJsonAsync<JsonElement>("/api/v1/plans");
        Assert.True(plans.GetProperty("live").GetBoolean());
        await Session(client);
        var credentials = new Credentials("buyer@example.invalid","Fixture-Password-123!");
        (await client.PostAsJsonAsync("/api/v1/register",credentials)).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync("/api/v1/login",credentials)).EnsureSuccessStatusCode();
        await Session(client);
        Assert.Equal(HttpStatusCode.Conflict,(await client.PostAsJsonAsync("/api/v1/checkouts",new {plan})).StatusCode);
        for (var i=0;i<2;i++)
        {
            var response = await client.PostAsJsonAsync("/api/v1/checkouts",new {plan,live=true});
            response.EnsureSuccessStatusCode();
            Assert.Equal("https://rzp.io/fixture",(await response.Content.ReadFromJsonAsync<JsonElement>()).Text("url"));
        }
        Assert.Equal(1,provider.Calls);
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<Store>().Allowances.ToListAsync());
    }

    static IConfiguration LiveSettings(bool enabled) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?> {
            ["RZP_LIVE_CHECKOUT"]=enabled?"true":"false", ["BILLING_MODE"]="razorpay_live", ["RZP_KEY_ID"]="rzp_live_fixture",
            ["RZP_KEY_SECRET"]="fixture", ["RZP_WEBHOOK_SECRET"]="fixture-webhook",
            ["RZP_PLAN_ID"]="plan_fixture", ["RZP_ACCOUNT_ID"]="acc_fixture",
            ["ConnectionStrings:WorksheetPack"]="Database=WorksheetPackLive"
        }).Build();

    [Fact]
    public void LiveCheckoutRequiresExplicitActivationAndIsolatedConfig()
    {
        var config = LiveSettings(false);
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        context.Request.Scheme = "https";
        var factory = host.Services.GetRequiredService<IHttpClientFactory>();
        var environment = new FixtureEnvironment();
        Razorpay Gateway() => new(config,factory,environment);
        Assert.True(Gateway().Available(context));
        Assert.False(Gateway().CanCheckout(context));
        config["RZP_LIVE_CHECKOUT"]="true";
        Assert.True(Gateway().CanCheckout(context));
        Assert.True(Gateway().MatchesMerchant(JsonSerializer.SerializeToElement(new {account_id="acc_fixture"})));
        Assert.False(Gateway().MatchesMerchant(JsonSerializer.SerializeToElement(new {account_id="acc_other"})));
        context.Request.Scheme = "http";
        Assert.False(Gateway().CanCheckout(context));
        environment.EnvironmentName="Development";
        Assert.False(Gateway().Ready);
        environment.EnvironmentName="Production";
        config["RZP_KEY_ID"]="rzp_test_fixture";
        Assert.False(Gateway().Ready);
        config["BILLING_MODE"]="razorpay_test";
        Assert.False(Gateway().Ready);
        config["BILLING_MODE"]="razorpay_live";
        config["RZP_KEY_ID"]="rzp_live_fixture";
        config["ConnectionStrings:WorksheetPack"]="Database=WorksheetPackDemo";
        Assert.False(Gateway().Ready);
    }

    sealed class FixtureEnvironment : Microsoft.Extensions.Hosting.IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = "Fixture";
        public string ContentRootPath { get; set; } = "";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
    }

    public void Dispose()
    {
        try
        {
            if (useSqlServer)
            {
                using var scope = host.Services.CreateScope();
                scope.ServiceProvider.GetRequiredService<Store>().Database.EnsureDeleted();
            }
        }
        finally { host.Dispose(); connection.Dispose(); }
    }

    [Fact]
    public async Task SessionRenewalRevocationAndTokenRotation()
    {
        using var client = host.CreateClient();
        await Session(client);
        var credentials = new Credentials("session@example.invalid","Fixture-Password-123!");
        (await client.PostAsJsonAsync("/api/v1/register",credentials)).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync("/api/v1/login",credentials)).EnsureSuccessStatusCode();
        var first = await Session(client);
        Assert.InRange(first.GetProperty("expiresIn").GetInt64(),1,BrowserSessions.IdleSeconds);
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Store>();
        var limit = DateTimeOffset.UtcNow.ToUnixTimeSeconds()+60;
        await db.BrowserSessions.ExecuteUpdateAsync(s=>s.SetProperty(x=>x.Limit,limit).SetProperty(x=>x.IdleUntil,limit-30));
        const string renew = "/api/v1/session/renew";
        (await client.PostAsync(renew,null)).EnsureSuccessStatusCode();
        Assert.Equal(limit,(await db.BrowserSessions.SingleAsync()).IdleUntil);
        (await client.PostAsync("/api/v1/logout",null)).EnsureSuccessStatusCode();
        Assert.False(await db.BrowserSessions.AnyAsync());
        await Session(client);
        (await client.PostAsJsonAsync("/api/v1/login",credentials)).EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Remove("X-Worksheet-Token");
        client.DefaultRequestHeaders.Add("X-Worksheet-Token",first.GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.Forbidden,(await client.PostAsync(renew,null)).StatusCode);
        await Session(client);
        await db.BrowserSessions.ExecuteUpdateAsync(s=>s.SetProperty(x=>x.IdleUntil,0L));
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.PostAsync(renew,null)).StatusCode);
        Assert.False((await Session(client)).GetProperty("signed").GetBoolean());
    }

    [Fact]
    public async Task AccountLibraryEnforcesOwnershipAndLimits()
    {
        using var client = host.CreateClient();
        await Session(client);
        const string path = "/api/v1/packs";
        var pack = new PackSettings(new Recipe(4,7,"Medium",7,0,4,2,0,0,2), 42);
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.PostAsJsonAsync(path,pack)).StatusCode);
        async Task<JsonElement> Login(HttpClient browser, string email)
        {
            var credentials = new Credentials(email,"Fixture-Password-123!");
            (await browser.PostAsJsonAsync("/api/v1/register",credentials)).EnsureSuccessStatusCode();
            (await browser.PostAsJsonAsync("/api/v1/login",credentials)).EnsureSuccessStatusCode();
            return await Session(browser);
        }
        var me = await Login(client,"library@example.invalid");
        var owner = me.GetProperty("accountId").GetString()!;
        (await client.PostAsJsonAsync(path,pack)).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync(path,pack)).EnsureSuccessStatusCode();
        var packs = (await Session(client)).GetProperty("packs");
        Assert.Equal(1,packs.GetArrayLength());
        var remove = path+"/"+packs[0].GetProperty("id").GetGuid()+"/remove";
        Assert.Equal(HttpStatusCode.Conflict,(await client.PostAsJsonAsync(path,pack with {Seed=43})).StatusCode);
        using var other = host.CreateClient();
        await Session(other);
        Assert.Equal(0,(await Login(other,"other@example.invalid")).GetProperty("packs").GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound,(await other.PostAsync(remove,null)).StatusCode);
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Store>();
        var order = new Purchase {Owner=owner,Plan="monthly",Amount=4900};
        var grant = new Allowance {Id="pay_save",Owner=owner,OrderId=order.Id,Quota=10,End=DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds()};
        db.AddRange(order,grant);
        await db.SaveChangesAsync();
        for(uint seed=43;seed<52;seed++)
            (await client.PostAsJsonAsync(path,pack with {Seed=seed})).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict,(await client.PostAsJsonAsync(path,pack with {Seed=52})).StatusCode);
        grant.Current=false;
        await db.SaveChangesAsync();
        Assert.Equal(10,(await Session(client)).GetProperty("packs").GetArrayLength());
        (await client.PostAsync(remove,null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict,(await client.PostAsJsonAsync(path,pack with {Seed=52})).StatusCode);
        Assert.False(await db.Downloads.AnyAsync());
        Assert.Equal(HttpStatusCode.NotFound,(await client.PostAsJsonAsync("/api/v1/demo/plan",new {plan="monthly"})).StatusCode);
    }

    [Fact]
    public async Task ExportOptionsTrackFreeRepeatsAndNewSeeds()
    {
        using var client = host.CreateClient();
        var session = await Session(client);
        Assert.Empty(session.GetProperty("providers").EnumerateArray());
        Assert.Equal(HttpStatusCode.ServiceUnavailable,
            (await client.PostAsync("/api/v1/social/start/Google",null)).StatusCode);
        var recipe = new Recipe(4,7,"Medium",7,0,4,2,0,0,2);
        async Task<JsonElement> Options(uint seed)
        {
            var result = await client.PostAsJsonAsync("/api/v1/exports/options",new PackSettings(recipe,seed));
            result.EnsureSuccessStatusCode();
            return await result.Content.ReadFromJsonAsync<JsonElement>();
        }
        Assert.True((await Options(12)).GetProperty("available").GetBoolean());
        (await client.PostAsJsonAsync("/api/v1/exports",new ExportRequest(recipe,12,"free"))).EnsureSuccessStatusCode();
        var repeat = await Options(12);
        Assert.False(repeat.GetProperty("available").GetBoolean());
        Assert.True(repeat.GetProperty("freeRepeat").GetBoolean());
        Assert.False(repeat.GetProperty("fullRepeat").GetBoolean());
        var next = await Options(13);
        Assert.False(next.GetProperty("available").GetBoolean());
        Assert.False(next.GetProperty("freeRepeat").GetBoolean());
        var registration = new Credentials("reader@example.invalid","Fixture-Password-123!","reader.test");
        (await client.PostAsJsonAsync("/api/v1/register",registration)).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync("/api/v1/login",registration with { Email="reader.test" })).EnsureSuccessStatusCode();
        var profile = await Session(client);
        Assert.Equal("reader.test",profile.GetProperty("username").GetString());
        Assert.True((await Options(12)).GetProperty("available").GetBoolean());
        Assert.False((await Options(12)).GetProperty("freeRepeat").GetBoolean());
    }

    static async Task<JsonElement> Session(HttpClient client)
    {
        var data = await client.GetFromJsonAsync<JsonElement>("/api/v1/session");
        client.DefaultRequestHeaders.Remove("X-Worksheet-Token");
        client.DefaultRequestHeaders.Add("X-Worksheet-Token", data.GetProperty("token").GetString());
        return data;
    }

    [Fact]
    public async Task ExportLimitDoesNotBlockProbes()
    {
        using var client = host.CreateClient();
        var recipe = new Recipe(4,7,"Medium",7,0,4,2,0,0,2);
        for (var i = 0; i < 60; i++)
            (await client.PostAsJsonAsync("/api/v1/exports/check",recipe)).EnsureSuccessStatusCode();
        await Session(client);
        var request = new ExportRequest(recipe, 1, "free");
        Assert.Equal(HttpStatusCode.TooManyRequests,(await client.PostAsJsonAsync("/api/v1/exports",request)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await client.GetAsync("/health/live")).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable,(await client.GetAsync("/health/ready")).StatusCode);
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
    public async Task TeacherPrintRequiresOwnedFullPackAndCurrentPlus()
    {
        using var client = host.CreateClient();
        await Session(client);
        var credentials = new Credentials("plus@example.invalid","Fixture-Password-123!");
        (await client.PostAsJsonAsync("/api/v1/register", credentials)).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync("/api/v1/login", credentials)).EnsureSuccessStatusCode();
        await Session(client);
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Store>();
        var owner = (await db.Users.SingleAsync()).Id;
        var order = new Purchase { Owner = owner, Plan = "monthly", Amount = 4900 };
        var allowance = new Allowance { Owner = owner, Id = "pay_plus", OrderId = order.Id,
            Quota = 1, End = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds() };
        db.AddRange(order, allowance);
        await db.SaveChangesAsync();
        const string path = "/api/v1/exports";
        async Task<string> Unlock(string tier)
        {
            var request = new ExportRequest(new Recipe(4,7,"Medium",7,0,4,2,0,0,2), 1, tier);
            var response = await client.PostAsJsonAsync(path, request);
            response.EnsureSuccessStatusCode();
            return path + "/" + (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        }
        var full = await Unlock("monthly");
        var free = await Unlock("free");
        using var guest = host.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync(full+"/teacher")).StatusCode);
        await Session(guest);
        var other = new Credentials("second@example.invalid","Fixture-Password-123!");
        (await guest.PostAsJsonAsync("/api/v1/register", other)).EnsureSuccessStatusCode();
        (await guest.PostAsJsonAsync("/api/v1/login", other)).EnsureSuccessStatusCode();
        var second = await Session(guest);
        var secondOwner = second.GetProperty("accountId").GetString()!;
        var secondOrder = new Purchase { Owner = secondOwner, Plan = "monthly", Amount = 4900 };
        db.AddRange(secondOrder, new Allowance { Owner = secondOwner, Id = "pay_second",
            OrderId = secondOrder.Id, Quota = 10, End = allowance.End });
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync(full+"/teacher")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(free+"/teacher")).StatusCode);
        Assert.Equal(await client.GetStringAsync(full+"/document"), await client.GetStringAsync(full+"/teacher"));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(full+"/teacher")).StatusCode);
        Assert.Equal(2, await db.Downloads.CountAsync());
        allowance.End = 1;
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(full+"/teacher")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(full+"/document")).StatusCode);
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
        var cases = from version in new[] {0,2}
                    from level in new[] { "Easy", "Medium", "Hard" }
                    from seed in new uint[] {0, 1, 12345678, uint.MaxValue}
                    from grade in new[] {2, 3, 4, 5}
                    let recipe = new Recipe(grade,7,level,7,2,4,2,3,2,2,version)
                    select new { recipe, seed, expected = Exports.Generate(recipe,seed) };
        var edge = from index in Enumerable.Range(0,6)
                   from seed in new uint[]{0, 1, 12345678, uint.MaxValue}
                   let recipe = new Recipe(2,7,"Easy",7,index==0?20:0,index==1?20:0,index==2?20:0,
                       index==3?20:0,index==4?20:0,index==5?20:0,2)
                   select new { recipe, seed, expected = Exports.Generate(recipe,seed) };
        var data = cases.Concat(edge).ToArray();
        Assert.All(data, x=>{
            var prompts = x.expected.SelectMany(day=>day).Select(q=>q.Prompt).ToArray();
            Assert.Equal(x.recipe.Review()!.Total,prompts.Length);
            if(x.recipe.Version==2)Assert.Equal(prompts.Length,prompts.Distinct().Count());
        });
        var file = Environment.GetEnvironmentVariable("WP_PARITY_OUTPUT");
        if (!string.IsNullOrEmpty(file))
            File.WriteAllText(file,JsonSerializer.Serialize(data,JsonSerializerOptions.Web));
    }
}

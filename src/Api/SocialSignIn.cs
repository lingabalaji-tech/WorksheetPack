using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;

namespace WorksheetPack;

public sealed record SocialSignIn(string[] Providers)
{
    public static void Register(WebApplicationBuilder builder, bool demo)
    {
        var providers = new List<string>();
        var auth = builder.Services.AddAuthentication();
        var config = builder.Configuration;
        var google = config["Authentication:Google:ClientId"]?.Trim();
        var secret = config["Authentication:Google:ClientSecret"]?.Trim();
        if (!demo && !string.IsNullOrEmpty(google) && !string.IsNullOrEmpty(secret))
        {
            auth.AddGoogle(o => {
                o.ClientId = google;
                o.Events.OnCreatingTicket = context =>
                {
                    var profile = context.User;
                    if (!(profile.TryGetProperty("verified_email", out var verified) ||
                          profile.TryGetProperty("email_verified", out verified)) ||
                        verified.ValueKind != System.Text.Json.JsonValueKind.True ||
                        string.IsNullOrWhiteSpace(context.Principal?.FindFirstValue(ClaimTypes.Email)))
                        throw new AuthenticationFailureException("A verified Google email is required.");
                    return Task.CompletedTask;
                };
                o.ClientSecret = secret;
                o.SignInScheme = IdentityConstants.ExternalScheme;
                o.Events.OnRemoteFailure = Failed;
            });
            providers.Add("Google");
        }
        if (!demo && config["Authentication:Facebook:AppId"] is { Length: > 0 } facebook &&
            config["Authentication:Facebook:AppSecret"] is { Length: > 0 } appSecret)
        {
            auth.AddFacebook(o => {
                o.AppId = facebook;
                o.AppSecret = appSecret;
                o.SignInScheme = IdentityConstants.ExternalScheme;
                o.Events.OnRemoteFailure = Failed;
            });
            providers.Add("Facebook");
        }
        builder.Services.AddSingleton(new SocialSignIn(providers.ToArray()));
    }

    private static Task Failed(RemoteFailureContext context)
    {
        context.HandleResponse();
        context.Response.Redirect("/?auth=failed#signin");
        return Task.CompletedTask;
    }

    public static void Map(WebApplication app)
    {
        app.MapPost("/api/v1/social/start/{provider}", IResult (string provider, HttpContext c,
            SocialSignIn social, SignInManager<IdentityUser> signIn) =>
        {
            if (!c.Request.IsHttps || !social.Providers.Contains(provider)) return Results.StatusCode(503);
            if (c.User.Identity?.IsAuthenticated == true) return Results.Conflict();
            var destination = c.Request.Query["next"] == "pricing" ? "pricing" : "account";
            var properties = signIn.ConfigureExternalAuthenticationProperties(provider, "/api/v1/social/complete");
            properties.Items["destination"] = destination;
            return Results.Challenge(properties, new[] { provider });
        }).RequireRateLimiting("login");

        app.MapGet("/api/v1/social/complete", async Task<IResult> (HttpContext c, SocialSignIn social,
            Store db, SignInManager<IdentityUser> signIn) =>
        {
            const string failed = "/?auth=failed#signin";
            if (!c.Request.IsHttps) return Results.Redirect(failed);
            var info = await signIn.GetExternalLoginInfoAsync();
            await c.SignOutAsync(IdentityConstants.ExternalScheme);
            if (info == null || !social.Providers.Contains(info.LoginProvider)) return Results.Redirect(failed);
            var users = signIn.UserManager;
            var user = await users.FindByLoginAsync(info.LoginProvider,info.ProviderKey);
            if (user == null)
            {
                // A matching email alone must never grant access to an existing account.
                var email = info.Principal.FindFirstValue(ClaimTypes.Email);
                if (string.IsNullOrWhiteSpace(email) || await users.FindByEmailAsync(email) != null)
                    return Results.Redirect("/?auth=existing#signin");
                await using var transaction = await db.Database.BeginTransactionAsync();
                user = new IdentityUser { UserName=email, Email=email, EmailConfirmed=info.LoginProvider == "Google" };
                if (!(await users.CreateAsync(user)).Succeeded || !(await users.AddLoginAsync(user,info)).Succeeded)
                    return Results.Redirect(failed);
                await transaction.CommitAsync();
            }
            var result = await signIn.ExternalLoginSignInAsync(info.LoginProvider,info.ProviderKey,false,false);
            var next = info.AuthenticationProperties?.Items["destination"] == "pricing" ? "pricing" : "account";
            if (result.RequiresTwoFactor) return Results.Redirect("/?auth=mfa&next="+next+"#signin");
            return Results.Redirect(result.Succeeded ? "/#"+next : failed);
        }).RequireRateLimiting("login");
    }
}

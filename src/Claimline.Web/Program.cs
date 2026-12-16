using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Claimline.Core;
using Claimline.Data;
using Claimline.Web;
using Claimline.Web.Components;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Radzen;

var ukCulture = CultureInfo.GetCultureInfo("en-GB");
CultureInfo.DefaultThreadCurrentCulture = ukCulture;
CultureInfo.DefaultThreadCurrentUICulture = ukCulture;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddRadzenComponents();
builder.Services.AddCascadingAuthenticationState();

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/login";
        options.AccessDeniedPath = "/login";
        options.Cookie.Name = "Claimline.Auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
    });
builder.Services.AddAuthorization();

var connectionString = builder.Configuration.GetConnectionString("Default");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "Connection string 'Default' is not configured. Set ConnectionStrings__Default (or ConnectionStrings:Default in appsettings.Development.json).");
}

builder.Services.AddDbContextFactory<ClaimlineDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IClaimExtractor, DemoClaimExtractor>();
builder.Services.AddScoped<ClaimQueryService>();
builder.Services.AddScoped<ReportQueryService>();
builder.Services.AddScoped<ClaimService>();
builder.Services.AddScoped<DbInitializer>();

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    var initializer = scope.ServiceProvider.GetRequiredService<DbInitializer>();
    await initializer.InitializeAsync();
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();
app.UseStaticFiles();

app.UseAuthentication();
app.UseAuthorization();

// Page-level sign-in gate. Static assets, sign-in, health and the Blazor circuit stay reachable;
// every page is also protected by [Authorize] and AuthorizeRouteView.
app.Use(async (context, next) =>
{
    if (context.User.Identity?.IsAuthenticated != true && RequiresSignIn(context.Request.Path))
    {
        var returnUrl = context.Request.Path + context.Request.QueryString;
        context.Response.Redirect($"/login?returnUrl={Uri.EscapeDataString(returnUrl)}");
        return;
    }

    await next();
});

app.UseAntiforgery();

app.MapStaticAssets().AllowAnonymous();

// Radzen 8.0.3 emits css/... and fonts/... URLs for the material3 theme (it treats only its older
// built-in theme names as embedded static assets). Point those paths at the packaged assets.
app.MapGet("/css/{**file}", (string file) => Results.Redirect($"/_content/Radzen.Blazor/css/{file}")).AllowAnonymous();
app.MapGet("/fonts/{**file}", (string file) => Results.Redirect($"/_content/Radzen.Blazor/fonts/{file}")).AllowAnonymous();

app.MapGet("/health", () => Results.Text("ok")).AllowAnonymous();

app.MapGet("/login", (HttpContext http, IAntiforgery antiforgery, string? returnUrl) =>
{
    if (http.User.Identity?.IsAuthenticated == true)
    {
        return Results.Redirect("/");
    }

    return Results.Content(
        LoginPageHtml(http, antiforgery, SafeReturnUrl(returnUrl), null),
        "text/html; charset=utf-8");
}).AllowAnonymous();

app.MapPost("/login", async (HttpContext http, IAntiforgery antiforgery, IConfiguration config) =>
{
    var form = await http.Request.ReadFormAsync();
    try
    {
        await antiforgery.ValidateRequestAsync(http);
    }
    catch (AntiforgeryValidationException)
    {
        return Results.Content(
            LoginPageHtml(http, antiforgery, SafeReturnUrl(form["returnUrl"]), "Your sign-in form expired. Please try again."),
            "text/html; charset=utf-8",
            statusCode: 400);
    }

    var returnUrl = SafeReturnUrl(form["returnUrl"]);
    var expected = config["Demo:Password"];
    if (string.IsNullOrEmpty(expected))
    {
        return Results.Content(
            LoginPageHtml(http, antiforgery, returnUrl, "Sign-in is not configured. Set the Demo__Password environment variable."),
            "text/html; charset=utf-8");
    }

    var entered = form["password"].ToString();
    var matches = CryptographicOperations.FixedTimeEquals(
        Encoding.UTF8.GetBytes(entered),
        Encoding.UTF8.GetBytes(expected));
    if (!matches)
    {
        return Results.Content(
            LoginPageHtml(http, antiforgery, returnUrl, "That password is not correct."),
            "text/html; charset=utf-8");
    }

    var identity = new ClaimsIdentity(
        [new System.Security.Claims.Claim(ClaimTypes.Name, ClaimWorkflow.DemoUser)],
        CookieAuthenticationDefaults.AuthenticationScheme);
    await http.SignInAsync(
        CookieAuthenticationDefaults.AuthenticationScheme,
        new ClaimsPrincipal(identity),
        new AuthenticationProperties { IsPersistent = true });
    return Results.Redirect(returnUrl);
}).AllowAnonymous();

app.MapPost("/auth/signout", async (HttpContext http) =>
{
    await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.Redirect("/login");
}).AllowAnonymous();

app.MapGet("/reports/hire-exceptions/export", async (ReportQueryService reports) =>
{
    var report = await reports.GetHireExceptionsAsync();
    return Results.File(
        new UTF8Encoding(encoderShouldEmitUTF8Identifier: true).GetBytes(ReportCsv.ForHireExceptions(report)),
        "text/csv",
        $"hire-exceptions-{report.AsOf:yyyy-MM-dd}.csv");
}).RequireAuthorization();

app.MapGet("/reports/exposure/export", async (ReportQueryService reports) =>
{
    var report = await reports.GetExposureAsync();
    return Results.File(
        new UTF8Encoding(encoderShouldEmitUTF8Identifier: true).GetBytes(ReportCsv.ForExposure(report)),
        "text/csv",
        $"accrued-charges-exposure-{report.AsOf:yyyy-MM-dd}.csv");
}).RequireAuthorization();

app.MapGet("/reports/pipeline/export", async (ReportQueryService reports) =>
{
    var report = await reports.GetPipelineAsync();
    return Results.File(
        new UTF8Encoding(encoderShouldEmitUTF8Identifier: true).GetBytes(ReportCsv.ForPipeline(report)),
        "text/csv",
        $"claims-pipeline-{report.AsOf:yyyy-MM-dd}.csv");
}).RequireAuthorization();

app.MapGet("/reports/fleet/export", async (ReportQueryService reports) =>
{
    var report = await reports.GetFleetReportAsync();
    return Results.File(
        new UTF8Encoding(encoderShouldEmitUTF8Identifier: true).GetBytes(ReportCsv.ForFleet(report)),
        "text/csv",
        $"fleet-utilisation-{report.AsOf:yyyy-MM-dd}.csv");
}).RequireAuthorization();

app.MapGet("/reports/insurers/export", async (ReportQueryService reports) =>
{
    var report = await reports.GetInsurerScorecardAsync();
    return Results.File(
        new UTF8Encoding(encoderShouldEmitUTF8Identifier: true).GetBytes(ReportCsv.ForInsurers(report)),
        "text/csv",
        $"insurer-scorecard-{report.AsOf:yyyy-MM-dd}.csv");
}).RequireAuthorization();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

static bool RequiresSignIn(PathString path)
{
    var value = path.Value ?? "/";
    return !(
        value.Equals("/login", StringComparison.OrdinalIgnoreCase) ||
        value.Equals("/health", StringComparison.OrdinalIgnoreCase) ||
        value.Equals("/auth/signout", StringComparison.OrdinalIgnoreCase) ||
        value.Equals("/favicon.png", StringComparison.OrdinalIgnoreCase) ||
        value.Equals("/app.css", StringComparison.OrdinalIgnoreCase) ||
        value.StartsWith("/css/", StringComparison.OrdinalIgnoreCase) ||
        value.StartsWith("/fonts/", StringComparison.OrdinalIgnoreCase) ||
        value.StartsWith("/_blazor", StringComparison.OrdinalIgnoreCase) ||
        value.StartsWith("/_framework", StringComparison.OrdinalIgnoreCase) ||
        value.StartsWith("/_content", StringComparison.OrdinalIgnoreCase) ||
        value.StartsWith("/lib/", StringComparison.OrdinalIgnoreCase));
}

static string SafeReturnUrl(string? returnUrl) =>
    !string.IsNullOrWhiteSpace(returnUrl) &&
    returnUrl.StartsWith('/') &&
    !returnUrl.StartsWith("//", StringComparison.Ordinal) &&
    !returnUrl.StartsWith("/\\", StringComparison.Ordinal)
        ? returnUrl
        : "/";

static string LoginPageHtml(HttpContext http, IAntiforgery antiforgery, string returnUrl, string? error)
{
    var tokens = antiforgery.GetAndStoreTokens(http);
    var errorHtml = error is null
        ? string.Empty
        : $"<div class=\"login-error\" role=\"alert\">{WebUtility.HtmlEncode(error)}</div>";
    return $$"""
        <!DOCTYPE html>
        <html lang="en-GB">
        <head>
            <meta charset="utf-8" />
            <meta name="viewport" content="width=device-width, initial-scale=1.0" />
            <title>Sign in — Claimline</title>
            <link id="radzen-theme-link" rel="stylesheet" href="/css/material3-base.css" />
            <link rel="stylesheet" href="/app.css" />
        </head>
        <body>
            <main class="login-shell">
                <div class="login-card">
                    <div class="login-brand">
                        <h1 class="login-title">Claimline</h1>
                    </div>
                    <p class="login-subtitle">Sign in to the demo claims workspace.</p>
                    {{errorHtml}}
                    <form method="post" action="/login" class="login-form">
                        <input type="hidden" name="{{WebUtility.HtmlEncode(tokens.FormFieldName)}}" value="{{WebUtility.HtmlEncode(tokens.RequestToken)}}" />
                        <input type="hidden" name="returnUrl" value="{{WebUtility.HtmlEncode(returnUrl)}}" />
                        <div class="field">
                            <label for="password">Password</label>
                            <input id="password" class="login-input" type="password" name="password" autocomplete="current-password" required />
                        </div>
                        <button type="submit" class="login-submit">Sign in</button>
                    </form>
                    <p class="login-footnote">Demo access uses one shared password set by the Demo__Password environment variable.</p>
                </div>
            </main>
        </body>
        </html>
        """;
}

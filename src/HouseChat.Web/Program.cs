using System.Net;
using HouseChat.Data;
using HouseChat.Data.Seeding;
using HouseChat.Ui;
using HouseChat.Ui.Services;
using HouseChat.Web.Admin;
using HouseChat.Web.Auth;
using HouseChat.Web.Components;
using HouseChat.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;

var checkMigrations = args is ["--check-migrations"];
var migrate = args is ["--migrate"];
var builder = WebApplication.CreateBuilder(checkMigrations || migrate ? [] : args);

var cs = builder.Configuration.GetConnectionString("HouseChat")
         ?? throw new InvalidOperationException("Connection string 'HouseChat' is missing.");
builder.Services.AddHouseChatData(cs);
builder.Services.AddScoped<IFeedService, FeedService>();
builder.Services.AddScoped<IPlaceService, PlaceService>();
builder.Services.AddScoped<IBuilderService, BuilderService>();
builder.Services.AddScoped<PollService>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, ClaimsCurrentUser>();
builder.Services.AddSingleton<IPlaceEvents, PlaceEventBus>();
builder.Services.AddScoped<IProfileService, ProfileService>();
builder.Services.AddScoped<IMembershipService, MembershipService>();
builder.Services.AddScoped<IHomeService, HomeService>();
builder.Services.AddScoped<IDiscussionService, DiscussionService>();
builder.Services.AddScoped<IPetitionService, PetitionService>();
// One cache for the whole app, so a policy saved in the console applies at once everywhere.
builder.Services.AddSingleton<PostingPolicy>(sp => new PostingPolicy(sp.GetRequiredService<IServiceScopeFactory>()));
builder.Services.AddSingleton<IPostingPolicy>(sp => sp.GetRequiredService<PostingPolicy>());
builder.Services.AddScoped<ServiceGate>();
var seedFiles = builder.Configuration.GetSection("Seed:Files").Get<string[]>() ?? [];
builder.Services.AddSingleton(new SiteInfo { SampleData = builder.Configuration.GetValue<bool>("Seed:IsSample") });

// Sign-in: Google via Firebase in the browser, then our own cookie. Moderators come from configuration.
builder.Services.Configure<AuthOptions>(builder.Configuration.GetSection("Auth"));
builder.Services.AddSingleton<FirebaseTokens>();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.Cookie.Name = "hc_auth";
        o.Cookie.SameSite = SameSiteMode.Lax;
        o.Cookie.HttpOnly = true;
        o.LoginPath = "/signin";
        o.AccessDeniedPath = "/signin";
        o.ExpireTimeSpan = TimeSpan.FromDays(30);
        o.SlidingExpiration = true;
        // Scripts calling the API get a status code, not a redirect to the sign-in page.
        o.Events.OnRedirectToLogin = ctx => ApiOr(ctx, StatusCodes.Status401Unauthorized);
        o.Events.OnRedirectToAccessDenied = ctx => ApiOr(ctx, StatusCodes.Status403Forbidden);
        static Task ApiOr(Microsoft.AspNetCore.Authentication.RedirectContext<CookieAuthenticationOptions> ctx, int status)
        {
            if (ctx.Request.Path.StartsWithSegments("/api")) ctx.Response.StatusCode = status;
            else ctx.Response.Redirect(ctx.RedirectUri);
            return Task.CompletedTask;
        }
    });
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(HcClaims.ModeratorPolicy, p => p.RequireClaim(HcClaims.Moderator, "true"));
builder.Services.AddCascadingAuthenticationState();
builder.Services.Configure<AdminOptions>(builder.Configuration.GetSection("Admin"));
builder.Services.AddAuthentication()
    .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthHandler>(ApiKeyAuthHandler.SchemeName, _ => { });

// Moderator console and the uploads it stores.
builder.Services.Configure<StorageOptions>(builder.Configuration.GetSection("Storage"));
builder.Services.AddSingleton<MediaStore>();
builder.Services.AddScoped<AdminService>();
builder.Services.AddHttpClient<ReraLookup>(c =>
{
    c.Timeout = TimeSpan.FromSeconds(20);
    c.DefaultRequestHeaders.UserAgent.ParseAdd("HouseChat/1.0 (+https://housechat.in)");
});

// The admin API reads the same JSON as seed files: comments allowed, enums by name.
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip;
    o.SerializerOptions.AllowTrailingCommas = true;
    o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
});

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// On the VPS, Docker presents host Nginx as the application network's gateway.
var trustedProxy = builder.Configuration["Hosting:TrustedProxy"];
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    if (trustedProxy is not null)
        o.KnownProxies.Add(IPAddress.Parse(trustedProxy));
});

var app = builder.Build();

if (checkMigrations)
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<HouseChatDb>();
    return (await db.Database.GetPendingMigrationsAsync()).Any() ? 10 : 0;
}

if (migrate || app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<HouseChatDb>();
    await db.Database.MigrateAsync();
    // Builder keys written by the Builders migration's SQL use simpler rules than the app; align them.
    var repair = await BuilderKeys.RepairAsync(db);
    if (repair.Clashes.Count > 0 && app.Logger.IsEnabled(LogLevel.Warning))
        app.Logger.LogWarning("Builders that look like duplicates, for a moderator to merge: {Names}", string.Join(", ", repair.Clashes));
}

if (migrate)
    return 0;

// Seed files are idempotent: rows that already exist are left alone.
foreach (var file in seedFiles)
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<HouseChatDb>();
    var seed = await Seeder.LoadAsync(Path.Combine(app.Environment.ContentRootPath, file));
    var result = await Seeder.ApplyAsync(db, seed, DateTimeOffset.UtcNow);
    // The guard keeps newer SDKs' CA1873 (log arguments evaluated while logging is off) quiet.
    if (app.Logger.IsEnabled(LogLevel.Information))
        app.Logger.LogInformation("Seeded {File}: {Result}", file, result);
}

app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}
// Friendly error pages for people; API and sign-in calls keep their plain status codes (re-executing
// a POST as a page would turn a 401 into a confusing 400).
app.UseWhen(
    ctx => !ctx.Request.Path.StartsWithSegments("/api") && !ctx.Request.Path.StartsWithSegments("/auth"),
    branch => branch.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true));

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapGet("/healthz", async (HouseChatDb db, CancellationToken ct) =>
    await db.Database.CanConnectAsync(ct) ? Results.Ok(new { status = "ok" }) : Results.StatusCode(503));

app.MapAuthEndpoints();
app.MapAdminApi();
app.MapPetitionEndpoints();
app.MapMedia();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(typeof(HouseChat.Ui.Pages.Feed).Assembly);

await app.RunAsync();
return 0;

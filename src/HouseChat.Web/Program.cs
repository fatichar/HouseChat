using System.Net;
using HouseChat.Data;
using HouseChat.Data.Seeding;
using HouseChat.Ui.Services;
using HouseChat.Web.Components;
using HouseChat.Web.Services;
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
var seedFiles = builder.Configuration.GetSection("Seed:Files").Get<string[]>() ?? [];
builder.Services.AddSingleton(new SiteInfo { SampleData = builder.Configuration.GetValue<bool>("Seed:IsSample") });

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
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);

app.UseAntiforgery();

app.MapGet("/healthz", async (HouseChatDb db, CancellationToken ct) =>
    await db.Database.CanConnectAsync(ct) ? Results.Ok(new { status = "ok" }) : Results.StatusCode(503));

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(typeof(HouseChat.Ui.Pages.Feed).Assembly);

await app.RunAsync();
return 0;

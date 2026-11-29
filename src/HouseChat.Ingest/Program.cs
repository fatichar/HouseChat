using HouseChat.Data;
using HouseChat.Ingest;

var builder = Host.CreateApplicationBuilder(args);
var cs = builder.Configuration.GetConnectionString("HouseChat")
         ?? throw new InvalidOperationException("Connection string 'HouseChat' is missing.");
builder.Services.AddHouseChatData(cs);
builder.Services.Configure<IngestOptions>(builder.Configuration.GetSection("Ingest"));
builder.Services.AddHostedService<ReraIngestWorker>();

await builder.Build().RunAsync();

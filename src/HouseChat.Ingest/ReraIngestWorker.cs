using Microsoft.Extensions.Options;

namespace HouseChat.Ingest;

public sealed class IngestOptions
{
    public bool Enabled { get; set; }
    /// <summary>MahaRERA districts to import. Launch scope is Pune only.</summary>
    public string[] Districts { get; set; } = ["Pune"];
    /// <summary>Minimum delay between requests to MahaRERA. Keep it polite.</summary>
    public TimeSpan RequestDelay { get; set; } = TimeSpan.FromSeconds(3);
    public TimeSpan RunEvery { get; set; } = TimeSpan.FromDays(1);
}

/// <summary>
/// MahaRERA import (milestone M5). Rules from docs/design.md section 7: launch districts only,
/// slow and cached, store the source URL and date with every fact, never edit discussion,
/// and stop on any CAPTCHA, login or block rather than working around it.
/// </summary>
public sealed partial class ReraIngestWorker(IOptions<IngestOptions> options, ILogger<ReraIngestWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        if (!o.Enabled)
        {
            LogDisabled(log);
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            LogRun(log, o.Districts);
            // M5: fetch project list per district, upsert by RERA number, write facts with Source = Rera.
            await Task.Delay(o.RunEvery, stoppingToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "RERA ingest is disabled (Ingest:Enabled = false). Nothing to do.")]
    private static partial void LogDisabled(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "RERA ingest run for {Districts} (not implemented until M5)")]
    private static partial void LogRun(ILogger logger, string[] districts);
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;

namespace HouseChat.Data;

public static class DataServiceCollectionExtensions
{
    public static IServiceCollection AddHouseChatData(this IServiceCollection services, string connectionString) =>
        services.AddDbContext<HouseChatDb>(o => Configure(o, connectionString));

    public static DbContextOptionsBuilder Configure(DbContextOptionsBuilder options, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options
            .UseNpgsql(connectionString, npg => npg.MigrationsHistoryTable("__ef_migrations"))
            .UseSnakeCaseNamingConvention();
    }
}

/// <summary>Used by `dotnet ef` at design time only.</summary>
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<HouseChatDb>
{
    public HouseChatDb CreateDbContext(string[] args)
    {
        var cs = Environment.GetEnvironmentVariable("HOUSECHAT_DB")
                 ?? "Host=localhost;Port=5433;Database=housechat;Username=housechat;Password=housechat";
        var options = new DbContextOptionsBuilder<HouseChatDb>();
        DataServiceCollectionExtensions.Configure(options, cs);
        return new HouseChatDb(options.Options);
    }
}

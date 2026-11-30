using HouseChat.Data;
using HouseChat.Domain;
using HouseChat.Ui.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HouseChat.Web.Services;

/// <summary>
/// The posting policy (section 3.5), read from <c>topic_policies</c> and cached. One instance serves the whole app (register it as a
/// singleton): the console calls <see cref="Invalidate"/> after saving so a change applies at once, and the cache also expires
/// after <see cref="MaxAge"/> as a safety net should the table be edited by hand or by another server.
/// A project's own row for a cell wins over the global row; no row means read only.
/// </summary>
public sealed class PostingPolicy : IPostingPolicy, IDisposable
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(5);

    private readonly Func<CancellationToken, Task<List<TopicPolicy>>> _load;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Snapshot? _snapshot;
    private int _version;

    private PostingPolicy(Func<CancellationToken, Task<List<TopicPolicy>>> load) => _load = load;

    /// <summary>Reads through short-lived contexts made by <paramref name="newDb"/> (the caller's scope may be gone by the time it reloads).</summary>
    public PostingPolicy(Func<HouseChatDb> newDb)
        : this(async ct =>
        {
            await using var db = newDb();
            return await db.TopicPolicies.AsNoTracking().ToListAsync(ct);
        })
    {
    }

    /// <summary>For the web host: a fresh scope per reload.</summary>
    public PostingPolicy(IServiceScopeFactory scopes)
        : this(async ct =>
        {
            await using var scope = scopes.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<HouseChatDb>().TopicPolicies.AsNoTracking().ToListAsync(ct);
        })
    {
    }

    private sealed record Snapshot(DateTimeOffset At, Dictionary<(long? Project, string Key, MembershipRole Role), TopicAccess> Cells, int Version);

    public void Invalidate() => Interlocked.Increment(ref _version);

    public void Dispose() => _gate.Dispose();

    private async ValueTask<Snapshot> CurrentAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var snap = _snapshot;
        if (snap is not null && snap.Version == Volatile.Read(ref _version) && now - snap.At < MaxAge) return snap;
        await _gate.WaitAsync(ct);
        try
        {
            snap = _snapshot;
            var version = Volatile.Read(ref _version);
            if (snap is not null && snap.Version == version && now - snap.At < MaxAge) return snap;
            // Read the version first: an Invalidate that lands while loading leaves this snapshot stale, so the next call reloads.
            var rows = await _load(ct);
            snap = new Snapshot(DateTimeOffset.UtcNow, rows.ToDictionary(r => (r.ProjectId, r.TopicKey, r.Role), r => r.Permission), version);
            _snapshot = snap;
            return snap;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static TopicAccess Lookup(Snapshot s, long projectId, string key, MembershipRole role) =>
        s.Cells.TryGetValue((projectId, key, role), out var own) ? own
        : s.Cells.TryGetValue((null, key, role), out var global) ? global
        : TopicAccess.Read;

    public async ValueTask<TopicAccess> PermissionAsync(long projectId, string topicKey, MembershipRole role, CancellationToken ct = default) =>
        Lookup(await CurrentAsync(ct), projectId, topicKey, role);

    public async ValueTask<IReadOnlyDictionary<string, TopicAccess>> TopicsForAsync(long projectId, MembershipRole role, CancellationToken ct = default)
    {
        var s = await CurrentAsync(ct);
        return ThreadCatalog.Project.ToDictionary(t => t.Key, t => Lookup(s, projectId, t.Key, role));
    }

    public async ValueTask<IReadOnlyList<MembershipRole>> PetitionStartersAsync(long projectId, CancellationToken ct = default)
    {
        var s = await CurrentAsync(ct);
        return PostingDefaults.Roles.Where(r => Lookup(s, projectId, TopicKeys.PetitionStart, r) == TopicAccess.Post).ToList();
    }

    public async ValueTask<IReadOnlyList<MembershipRole>> MaxSignRolesAsync(long projectId, CancellationToken ct = default)
    {
        var s = await CurrentAsync(ct);
        return PostingDefaults.Roles
            .Where(r => !PostingDefaults.NeverSign.Contains(r) && Lookup(s, projectId, TopicKeys.PetitionSign, r) == TopicAccess.Post)
            .ToList();
    }
}

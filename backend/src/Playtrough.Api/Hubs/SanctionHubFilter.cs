using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.AspNetCore.SignalR;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Services.Implementations;

namespace Playtrough.Api.Hubs;

public sealed class SanctionConnections
{
    private readonly ConcurrentDictionary<string, (int UserId, Action Abort)> connections = new();

    internal void Add(HubCallerContext context, int id) => connections[context.ConnectionId] = (id, context.Abort);
    internal void Remove(string connectionId) => connections.TryRemove(connectionId, out _);
    internal int[] Users() => connections.Values.Select(item => item.UserId).Distinct().ToArray();

    internal void Abort(int id)
    {
        foreach (var connection in connections.Values)
            if (connection.UserId == id) connection.Abort();
    }
}

internal sealed class SanctionHubFilter(SanctionConnections connections, SanctionAccess access) : IHubFilter
{
    public async Task OnConnectedAsync(HubLifetimeContext context, Func<HubLifetimeContext, Task> next)
    {
        var caller = context.Context;
        var id = int.Parse(caller.UserIdentifier!, CultureInfo.InvariantCulture);
        connections.Add(caller, id);
        try
        {
            if (await access.IsClosedAsync(id, caller.ConnectionAborted)
                || await access.FindAsync(id, caller.ConnectionAborted) is not null)
            {
                caller.Abort();
                connections.Remove(caller.ConnectionId);
                return;
            }
            await next(context);
        }
        catch
        {
            connections.Remove(caller.ConnectionId);
            throw;
        }
    }

    public Task OnDisconnectedAsync(HubLifetimeContext context, Exception? error, Func<HubLifetimeContext, Exception?, Task> next)
    {
        connections.Remove(context.Context.ConnectionId);
        return next(context, error);
    }

    public async ValueTask<object?> InvokeMethodAsync(HubInvocationContext context, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        var caller = context.Context;
        var id = int.Parse(caller.UserIdentifier!, CultureInfo.InvariantCulture);
        if (await access.IsClosedAsync(id, caller.ConnectionAborted))
        {
            caller.Abort();
            throw new HubException("account_closed");
        }
        if (await access.FindAsync(id, caller.ConnectionAborted) is not null)
        {
            caller.Abort();
            throw new HubException(AccountSuspension.Code);
        }
        return await next(context);
    }
}

internal sealed class SanctionConnectionWorker(SanctionConnections connections, IServiceScopeFactory scopes, ILogger<SanctionConnectionWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                try
                {
                    var users = connections.Users();
                    if (users.Length == 0) continue;
                    await using var scope = scopes.CreateAsyncScope();
                    var access = scope.ServiceProvider.GetRequiredService<SanctionAccess>();
                    foreach (var batch in users.Chunk(250))
                        foreach (var id in await access.SuspendedUsersAsync(batch, ct)) connections.Abort(id);
                }
                catch (Exception error) when (!ct.IsCancellationRequested)
                {
                    logger.LogWarning("Suspended connection cleanup failed ({ExceptionType}).", error.GetType().Name);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }
}

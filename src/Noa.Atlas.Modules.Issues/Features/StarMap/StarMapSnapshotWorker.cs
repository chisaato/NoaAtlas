using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OrchardCore.Modules;

namespace Noa.Atlas.Modules.Issues.Features.StarMap;

public sealed class StarMapSnapshotWorker(
    IServiceScopeFactory scopeFactory,
    StarMapSnapshotQueue queue,
    IConfiguration configuration,
    ILogger<StarMapSnapshotWorker> logger) : BackgroundService
{
    public static readonly TimeSpan MaintenanceInterval = TimeSpan.FromMinutes(10);

    private int _started;

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _started, 1) == 1)
        {
            return Task.CompletedTask;
        }

        return base.StartAsync(cancellationToken);
    }

    public override Task StopAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _started, 0) == 0)
        {
            return Task.CompletedTask;
        }

        return base.StopAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (configuration.GetValue<bool>("OpenApi:ExportOnly"))
        {
            return;
        }

        try
        {
            using var recoveryScope = scopeFactory.CreateScope();
            var snapshotService = recoveryScope.ServiceProvider.GetRequiredService<StarMapSnapshotService>();
            var recovered = await snapshotService.RecoverPendingSnapshotsAsync(stoppingToken);
            if (recovered.Count > 0)
            {
                logger.LogInformation("星图快照后台任务恢复了 {Count} 个未完成快照。", recovered.Count);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "星图快照后台任务启动恢复失败，将继续监听后续队列。");
        }

        var consumerTask = RunConsumerLoopAsync(stoppingToken);
        var maintenanceTask = RunMaintenanceLoopAsync(stoppingToken);

        await Task.WhenAll(consumerTask, maintenanceTask);
    }

    private async Task RunConsumerLoopAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var snapshotId in queue.Reader.ReadAllAsync(stoppingToken))
            {
                queue.MarkDequeued(snapshotId);
                try
                {
                    using var scope = scopeFactory.CreateScope();
                    var snapshotService = scope.ServiceProvider.GetRequiredService<StarMapSnapshotService>();
                    await snapshotService.ProcessSnapshotAsync(snapshotId, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "星图快照队列消费异常: SnapshotId={SnapshotId}", snapshotId);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // 正常停机
        }
    }

    private async Task RunMaintenanceLoopAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(MaintenanceInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    using var scope = scopeFactory.CreateScope();
                    var snapshotService = scope.ServiceProvider.GetRequiredService<StarMapSnapshotService>();
                    await snapshotService.RunMaintenanceCycleAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "星图快照定期维护任务执行异常。");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // 正常停机
        }
    }
}

public sealed class StarMapSnapshotTenantEvents(StarMapSnapshotWorker worker) : ModularTenantEvents
{
    public override Task ActivatedAsync() => worker.StartAsync(CancellationToken.None);

    public override Task TerminatingAsync() => worker.StopAsync(CancellationToken.None);
}

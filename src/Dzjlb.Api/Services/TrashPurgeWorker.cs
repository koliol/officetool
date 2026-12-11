using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Dzjlb.Api.Services;

/// <summary>
/// 回收站到期清除：启动先跑一次（容器停机期间过期的也要清），之后每小时一次。
///
/// 用后台循环而不是定时框架：只有一个任务、间隔固定，
/// 引入 Quartz/Hangfire 只会多一套要维护的东西。
/// </summary>
public sealed class TrashPurgeWorker(
    IServiceScopeFactory scopes,
    ILogger<TrashPurgeWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // 启动后等一会儿再跑：让迁移与依赖先就绪，避免与启动流程抢数据库
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var trash = scope.ServiceProvider.GetRequiredService<EntityTrashService>();
                var removed = await trash.PurgeExpiredAsync(stoppingToken);

                if (removed > 0)
                {
                    logger.LogInformation("回收站到期清除 {Count} 条。", removed);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                // 清理失败不该拖垮服务：记下来，下一小时再试
                logger.LogWarning(ex, "回收站到期清除失败，将在下一轮重试。");
            }

            try
            {
                await Task.Delay(Interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}

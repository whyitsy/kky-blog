using Blog.Application.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Blog.Infrastructure.Analytics
{
    /// <summary>
    /// 周期执行 <see cref="PostViewCountMaterializer"/>。启动后先运行一次（清理上次退出时的积压），
    /// 之后按 <see cref="AnalyticsOptions.ViewCountMaterializerIntervalSeconds"/> 轮询。
    /// 关闭开关时直接退出（集成测试/A-B 切换时使用）。
    /// </summary>
    public sealed class PostViewCountHostedService : BackgroundService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly AnalyticsOptions _options;
        private readonly TimeProvider _timeProvider;
        private readonly ILogger<PostViewCountHostedService> _logger;

        public PostViewCountHostedService(
            IServiceScopeFactory scopeFactory,
            AnalyticsOptions options,
            TimeProvider timeProvider,
            ILogger<PostViewCountHostedService> logger)
        {
            _scopeFactory = scopeFactory;
            _options = options;
            _timeProvider = timeProvider;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!_options.ViewCountMaterializerEnabled)
            {
                _logger.LogInformation("ViewCount 物化任务已通过配置关闭");
                return;
            }

            await RunOnceSafelyAsync(stoppingToken);

            var interval = TimeSpan.FromSeconds(Math.Max(1, _options.ViewCountMaterializerIntervalSeconds));
            using var timer = new PeriodicTimer(interval, _timeProvider);
            try
            {
                while (await timer.WaitForNextTickAsync(stoppingToken))
                {
                    await RunOnceSafelyAsync(stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // 正常停机
            }
        }

        private async Task RunOnceSafelyAsync(CancellationToken stoppingToken)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var materializer = scope.ServiceProvider.GetRequiredService<PostViewCountMaterializer>();
                await materializer.RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // 单轮失败不能拖垮后台任务；下一轮重试。日志只记异常摘要与计数，不含事件明细/IP。
                _logger.LogError(ex, "ViewCount 物化任务失败，将在下一轮重试");
            }
        }
    }
}

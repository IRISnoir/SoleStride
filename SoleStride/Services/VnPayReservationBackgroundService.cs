
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace SoleStride.Services
{
    public class VnPayReservationBackgroundService : BackgroundService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<VnPayReservationBackgroundService> _logger;

        public VnPayReservationBackgroundService(
            IServiceScopeFactory scopeFactory,
            ILogger<VnPayReservationBackgroundService> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(
            CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = _scopeFactory.CreateScope();

                    var cleanupService = scope.ServiceProvider
                        .GetRequiredService<VnPayReservationCleanupService>();

                    await cleanupService.CleanupExpiredReservationsAsync(
                        stoppingToken);
                }
                catch (OperationCanceledException)
                    when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(
                        ex,
                        "Error while cleaning up expired VNPay reservations.");
                }

                try
                {
                    await Task.Delay(
                        TimeSpan.FromSeconds(0,5),
                        stoppingToken);
                }
                catch (OperationCanceledException)
                    when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }
    }
}

namespace AssetEmailNotifications
{
    public class EmailNotifications : BackgroundService
    {
        private readonly ILogger<EmailNotifications> _logger;
        private readonly IServiceScopeFactory _scopeFactory;

        public EmailNotifications(
            ILogger<EmailNotifications> logger,
            IServiceScopeFactory scopeFactory)
        {
            _logger = logger;
            _scopeFactory = scopeFactory;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("Email Notification Worker Started");

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = _scopeFactory.CreateScope();

                    var emailService = scope.ServiceProvider.GetRequiredService<IEmailService>();

                    await emailService.CheckMaintenanceDueAsync();
                    await emailService.CheckAssetEndDateFromRequestAsync();
                    var orgIds = await emailService.GetAllOrganizationIdsAsync();
                    foreach (var orgId in orgIds)
                    {
                        await emailService.CheckDepreciationAsync(orgId, stoppingToken);
                    }

                    _logger.LogInformation(
                        "All email notification jobs executed at: {time}",
                        DateTimeOffset.Now
                    );
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error executing notification jobs");
                }

        await Task.Delay(TimeSpan.FromHours(24), stoppingToken);
            }
        }
    }
}

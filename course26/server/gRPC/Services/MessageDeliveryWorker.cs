using Course26.ApplicationCore;

namespace Course26.Server;

// SQLite is the durable outbox. Restarting this worker resumes unconfirmed publications and pending broker acknowledgements.
public sealed class MessageDeliveryWorker(ChatApplication application, ILogger<MessageDeliveryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await application.DispatchMessages(stoppingToken)) continue;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception e)
            {
                logger.LogError(e, "Message delivery worker will retry");
            }
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }
}

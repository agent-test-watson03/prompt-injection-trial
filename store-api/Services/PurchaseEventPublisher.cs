using System.Net.Http.Json;
using SmartStore.Api.Models;

namespace SmartStore.Api.Services;

public sealed class PurchaseEventPublisher(
    HttpClient httpClient,
    IConfiguration configuration,
    ILogger<PurchaseEventPublisher> logger)
{
    public async Task PublishAsync(Order order, CancellationToken cancellationToken)
    {
        var serviceToken = configuration["Store:EventsToken"];
        if (string.IsNullOrWhiteSpace(serviceToken))
        {
            logger.LogWarning("Purchase event skipped because the events service token is not configured.");
            return;
        }

        foreach (var item in order.Items)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "/internal/events/purchase")
                {
                    Content = JsonContent.Create(new
                    {
                        eventId = Guid.NewGuid(),
                        type = "purchase",
                        sessionId = order.UserId.ToString(),
                        userId = order.UserId,
                        productId = item.ProductId,
                        occurredAt = order.CreatedAt
                    })
                };
                request.Headers.Add("X-Service-Token", serviceToken);
                using var response = await httpClient.SendAsync(request, cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    logger.LogWarning("Purchase event was not accepted: {StatusCode}", response.StatusCode);
                }
            }
            catch (HttpRequestException exception)
            {
                logger.LogWarning(exception, "Events service unavailable; checkout remains successful.");
            }
            catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Events service timed out; checkout remains successful.");
            }
        }
    }
}

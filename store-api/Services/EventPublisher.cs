using System.Net.Http.Json;
using SmartStore.Api.Contracts;

namespace SmartStore.Api.Services;

public sealed class EventPublisher(
    IHttpClientFactory clients,
    IConfiguration configuration,
    ILogger<EventPublisher> logger)
{
    public async Task PublishAsync(StoreEvent storefrontEvent, CancellationToken cancellationToken)
    {
        var httpClient = clients.CreateClient("events");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(500));
        var isPurchase = storefrontEvent.Type == "purchase";
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            isPurchase ? "/internal/events/purchase" : "/events")
        {
            Content = JsonContent.Create(storefrontEvent)
        };
        if (isPurchase)
        {
            request.Headers.Add("X-Store-Service-Key", configuration["Events:ServiceKey"]);
        }

        try
        {
            using var response = await httpClient.SendAsync(request, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Event service rejected {EventType} with status {StatusCode}",
                    storefrontEvent.Type, (int)response.StatusCode);
            }
        }
        catch (HttpRequestException)
        {
            logger.LogWarning("Event service unavailable; skipped {EventType} event", storefrontEvent.Type);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Event service timed out; skipped {EventType} event", storefrontEvent.Type);
        }
    }
}

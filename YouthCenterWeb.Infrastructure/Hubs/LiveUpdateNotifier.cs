using Microsoft.AspNetCore.SignalR;
using YouthCenterWeb.YouthCenterWeb.Application.DTOs.Cups;
using YouthCenterWeb.YouthCenterWeb.Application.Interfaces;

namespace YouthCenterWeb.YouthCenterWeb.Infrastructure.Hubs;

public class LiveUpdateNotifier(
    IHubContext<SessionHub> hub,
    ILogger<LiveUpdateNotifier> logger) : ILiveUpdateNotifier
{
    public async Task PublishAsync(int cupId, CupMatchDto match)
    {
        try
        {
            await hub.Clients.Group(SessionHub.CupGroup(cupId))
                .SendAsync("MatchUpdated", new LiveUpdateDto
                {
                    CupId = cupId,
                    MatchId = match.Id,
                    Match = match
                });
        }
        catch (Exception ex)
        {
            // التحديث الحي مش حرج: فشله ما يكسرش إدخال النتيجة
            logger.LogWarning(ex, "Live update failed for cup {CupId}", cupId);
        }
    }
}
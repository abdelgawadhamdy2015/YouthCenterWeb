using YouthCenterWeb.YouthCenterWeb.Application.DTOs.Cups;

namespace YouthCenterWeb.YouthCenterWeb.Application.Interfaces;

public interface ILiveUpdateNotifier
{
    Task PublishAsync(int cupId, CupMatchDto match);
}
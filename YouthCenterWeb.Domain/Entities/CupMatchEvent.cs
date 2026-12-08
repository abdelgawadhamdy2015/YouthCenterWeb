using YouthCenterWeb.YouthCenterWeb.Application.Common.Enums;

namespace YouthCenterWeb.YouthCenterWeb.Domain.Entities;

public class CupMatchEvent
{
    public int Id { get; set; }

    public int MatchId { get; set; }
    public CupMatch Match { get; set; } = null!;

    public int TeamId { get; set; }              // الفريق صاحب الحدث (للهدف العكسي: الفريق اللي سجّل في مرماه)
    public CupTeam Team { get; set; } = null!;

    public int? PlayerId { get; set; }
    public CupPlayer? Player { get; set; }

    /// للتمريرة الحاسمة: اللاعب اللي سجّل الهدف
    public int? RelatedPlayerId { get; set; }
    public CupPlayer? RelatedPlayer { get; set; }

    public CupEventType Type { get; set; }
    public int? Minute { get; set; }
}
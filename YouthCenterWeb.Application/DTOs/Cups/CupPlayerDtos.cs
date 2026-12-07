using System.ComponentModel.DataAnnotations;
using YouthCenterWeb.YouthCenterWeb.Application.Common.Enums;

namespace YouthCenterWeb.YouthCenterWeb.Application.DTOs.Cups;

public class CupPlayerDto
{
    public int Id { get; set; }
    public int TeamId { get; set; }
    public int? UserId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int? ShirtNumber { get; set; }
}

public class AddPlayerDto
{
    [Required, MaxLength(100)] public string Name { get; set; } = string.Empty;
    public int? UserId { get; set; }
    [Range(0, 99)] public int? ShirtNumber { get; set; }
}

public class UpdatePlayerDto
{
    [Required, MaxLength(100)] public string Name { get; set; } = string.Empty;
    [Range(0, 99)] public int? ShirtNumber { get; set; }
}

public class MatchEventInputDto
{
    public CupEventType Type { get; set; }
    public int TeamId { get; set; }
    public int? PlayerId { get; set; }
    public int? RelatedPlayerId { get; set; }
    [Range(0, 200)] public int? Minute { get; set; }
}

public class CupMatchEventDto
{
    public int Id { get; set; }
    public int MatchId { get; set; }
    public CupEventType Type { get; set; }
    public int TeamId { get; set; }
    public int? PlayerId { get; set; }
    public string? PlayerName { get; set; }
    public int? RelatedPlayerId { get; set; }
    public string? RelatedPlayerName { get; set; }
    public int? Minute { get; set; }
}

public class TopScorerDto
{
    public int PlayerId { get; set; }
    public string PlayerName { get; set; } = string.Empty;
    public int TeamId { get; set; }
    public string TeamName { get; set; } = string.Empty;
    public int Goals { get; set; }
    public int Assists { get; set; }
    public int YellowCards { get; set; }
    public int RedCards { get; set; }
}

public class LiveUpdateDto
{
    public int CupId { get; set; }
    public int MatchId { get; set; }
    public CupMatchDto Match { get; set; } = null!;
}
namespace YouthCenterWeb.YouthCenterWeb.Domain.Entities;

public class CupPlayer
{
    public int Id { get; set; }

    public int TeamId { get; set; }
    public CupTeam Team { get; set; } = null!;

    /// اختياري: لو اللاعب عنده حساب بنربطه عشان يوصله إشعارات
    public int? UserId { get; set; }
    public User? User { get; set; }

    public string Name { get; set; } = string.Empty;
    public int? ShirtNumber { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using YouthCenterWeb.YouthCenterWeb.Domain.Entities;

namespace YouthCenterWeb.YouthCenterWeb.Infrastructure.Configurations;

public class CupPlayerConfiguration : IEntityTypeConfiguration<CupPlayer>
{
    public void Configure(EntityTypeBuilder<CupPlayer> b)
    {
        b.ToTable("CupPlayers");
        b.HasKey(p => p.Id);
        b.Property(p => p.Name).IsRequired().HasMaxLength(100);

        b.HasOne(p => p.Team).WithMany(t => t.Players)
            .HasForeignKey(p => p.TeamId).OnDelete(DeleteBehavior.Cascade);

        b.HasOne(p => p.User).WithMany()
            .HasForeignKey(p => p.UserId).IsRequired(false)
            .OnDelete(DeleteBehavior.SetNull);

        // نفس اللاعب المسجّل ما يتكررش في نفس الفريق
        b.HasIndex(p => new { p.TeamId, p.UserId })
            .IsUnique().HasFilter("[UserId] IS NOT NULL");
        b.HasIndex(p => new { p.TeamId, p.ShirtNumber })
            .IsUnique().HasFilter("[ShirtNumber] IS NOT NULL");
    }
}

public class CupMatchEventConfiguration : IEntityTypeConfiguration<CupMatchEvent>
{
    public void Configure(EntityTypeBuilder<CupMatchEvent> b)
    {
        b.ToTable("CupMatchEvents");
        b.HasKey(e => e.Id);
        b.Property(e => e.Type).IsRequired().HasConversion<string>().HasMaxLength(20);

        b.HasOne(e => e.Match).WithMany(m => m.Events)
            .HasForeignKey(e => e.MatchId).OnDelete(DeleteBehavior.Cascade);

        // NoAction بدل Cascade: SQL Server بيرفض multiple cascade paths
        b.HasOne(e => e.Team).WithMany()
            .HasForeignKey(e => e.TeamId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne(e => e.Player).WithMany()
            .HasForeignKey(e => e.PlayerId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        b.HasOne(e => e.RelatedPlayer).WithMany()
            .HasForeignKey(e => e.RelatedPlayerId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);

        b.HasIndex(e => e.MatchId);
        b.HasIndex(e => new { e.PlayerId, e.Type });
    }
}
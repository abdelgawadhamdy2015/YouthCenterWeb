using Microsoft.EntityFrameworkCore;
using YouthCenterWeb.YouthCenterWeb.Application.Common.Enums;
using YouthCenterWeb.YouthCenterWeb.Application.Common.helper;
using YouthCenterWeb.YouthCenterWeb.Application.Interfaces;
using YouthCenterWeb.YouthCenterWeb.Infrastructure.Data;

namespace YouthCenterWeb.YouthCenterWeb.Application.Services
{
    public class ReservationStatusBackgroundService(
    IServiceScopeFactory scopeFactory,
    IConfiguration config,
    ILogger<ReservationStatusBackgroundService> logger) : BackgroundService
    {
        private static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);
        private static readonly TimeSpan RolloverEvery = TimeSpan.FromMinutes(10);
        private DateTime _lastRolloverUtc = DateTime.MinValue;

        protected override async Task ExecuteAsync(CancellationToken ct)
        {
            using var timer = new PeriodicTimer(Tick);
            do
            {
                try
                {
                    using var scope = scopeFactory.CreateScope();
                    var repo = scope.ServiceProvider.GetRequiredService<IReservationRepo>();
                    var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                    // كل دقيقة
                    await repo.ExpireStaleLocksAsync();
                    await SendRemindersAsync(scope.ServiceProvider, context, ct);
                    await SendMatchRemindersAsync(scope.ServiceProvider, context, ct);
                    // كل 10 دقايق
                    if (DateTime.UtcNow - _lastRolloverUtc >= RolloverEvery)
                    {
                        await RollOverFinishedAsync(context, ct);

                        await context.RefreshTokens
                            .Where(t => t.ExpiresAt < DateTime.UtcNow.AddDays(-7))
                            .ExecuteDeleteAsync(ct);

                        _lastRolloverUtc = DateTime.UtcNow;
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Reservation background job failed");
                }
            }
            while (await timer.WaitForNextTickAsync(ct));
        }

        private static async Task RollOverFinishedAsync(AppDbContext context, CancellationToken ct)
        {
            var now = CairoClock.Now;

            var reservations = await context.Reservations
                .Where(x => (x.Status == ReservationStatus.Pending ||
                             x.Status == ReservationStatus.Confirmed) &&
                            x.Date <= now.Date)               // تقليل الصفوف المحمّلة
                .ToListAsync(ct);

            foreach (var r in reservations)
            {
                if (r.Date.Date.Add(r.EndTime.ToTimeSpan()) >= now) continue;

                r.Status = r.Status == ReservationStatus.Pending
                    ? ReservationStatus.Cancelled
                    : ReservationStatus.Completed;
            }

            await context.SaveChangesAsync(ct);
        }

        private async Task SendRemindersAsync(IServiceProvider sp, AppDbContext ctx, CancellationToken ct)
        {
            var lead = TimeSpan.FromMinutes(config.GetValue("Reminders:LeadMinutes", 120));
            var now = CairoClock.Now;

            var due = await ctx.Reservations
                .Include(r => r.YouthCenterActivity).ThenInclude(y => y!.Activity)
                .Include(r => r.YouthCenterActivity).ThenInclude(y => y!.YouthCenter)
                .Where(r => r.Status == ReservationStatus.Confirmed &&
                            r.ReminderSentAt == null &&
                            r.Date >= now.Date && r.Date <= now.Date.AddDays(1))
                .ToListAsync(ct);

            if (due.Count == 0) return;
            var notifier = sp.GetRequiredService<INotificationService>();

            foreach (var r in due)
            {
                var start = r.Date.Date + r.StartTime.ToTimeSpan();
                if (start <= now || start - now > lead) continue;

                // نعلّم قبل الإرسال: لو الإرسال فشل ما نكرّرش كل دقيقة
                r.ReminderSentAt = DateTime.UtcNow;
                await ctx.SaveChangesAsync(ct);

                var center = r.YouthCenterActivity?.YouthCenter?.NameAr ?? "";
                var activity = r.YouthCenterActivity?.Activity?.NameAr ?? "";
                await notifier.SendToUserAsync(
                    userId: r.UserId,
                    title: "تذكير بحجزك",
                    body: $"حجزك في {center} ({activity}) يبدأ الساعة {r.StartTime:HH:mm}.",
                    type: "reservation",
                    targetId: r.Id);
            }
        }
        private async Task SendMatchRemindersAsync(IServiceProvider sp, AppDbContext ctx, CancellationToken ct)
        {
            var lead = TimeSpan.FromMinutes(config.GetValue("Reminders:LeadMinutes", 120));
            var now = CairoClock.Now;          // ScheduledAt متخزن بتوقيت القاهرة
            var until = now.Add(lead);

            var due = await ctx.CupMatches
     .Include(m => m.Cup)
     .Include(m => m.TeamA).ThenInclude(t => t!.Players)
     .Include(m => m.TeamB).ThenInclude(t => t!.Players)
                 .Where(m => m.ReminderSentAt == null &&
                             m.Status == CupMatchStatus.Scheduled &&
                             m.TeamAId != null && m.TeamBId != null &&
                             m.ScheduledAt != null &&
                             m.ScheduledAt > now && m.ScheduledAt <= until)
                 .ToListAsync(ct);

            if (due.Count == 0) return;
            var notifier = sp.GetRequiredService<INotificationService>();

            foreach (var m in due)
            {
                // نعلّم قبل الإرسال عشان الفشل ما يكرّرش كل دقيقة
                m.ReminderSentAt = DateTime.UtcNow;
                await ctx.SaveChangesAsync(ct);

                var captains = new[] { m.TeamA?.CaptainUserId, m.TeamB?.CaptainUserId }
                    .Where(x => x.HasValue).Select(x => x!.Value).Distinct();
                var recipients = new[] { m.TeamA, m.TeamB }
                    .Where(t => t != null)
                    .SelectMany(t => t!.Players.Where(p => p.UserId != null).Select(p => p.UserId!.Value)
                        .Append(t.CaptainUserId ?? 0))
                    .Where(id => id > 0)
                    .Distinct();
                foreach (var id in captains)
                {
                    try
                    {
                        await notifier.SendToUserAsync(
                            userId: id,
                            title: m.Cup.NameEn,
                            body: $"مباراتك {m.TeamA!.TeamName} ضد {m.TeamB!.TeamName} تبدأ الساعة {m.ScheduledAt:HH:mm}.",
                            type: "cup",
                            targetId: m.CupId);
                    }
                    catch (Exception ex)
                    {
                        logger.LogWarning(ex, "Match reminder failed for user {UserId}", id);
                    }
                }
            }
        }
    }
}
using System.Data;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.EntityFrameworkCore;
using YouthCenterWeb.YouthCenterWeb.Application.Common.Enums;
using YouthCenterWeb.YouthCenterWeb.Application.Common.Exeptions;
using YouthCenterWeb.YouthCenterWeb.Application.Common.Helpers;
using YouthCenterWeb.YouthCenterWeb.Application.DTOs.Cups;
using YouthCenterWeb.YouthCenterWeb.Domain.Entities;
using YouthCenterWeb.YouthCenterWeb.Domain.Interfaces;
using YouthCenterWeb.YouthCenterWeb.Infrastructure.Data;

namespace YouthCenterWeb.YouthCenterWeb.Infrastructure.Repositories;

public class CupRepo(AppDbContext context) : ICupRepo
{
    private readonly AppDbContext _context = context;

    // ─── Cup CRUD ─────────────────────────────────────────────────────────────
    private IQueryable<Cup> WithRelation() => _context.Cups
            .Include(c => c.YouthCenterActivity)
            .ThenInclude(y => y.Activity).Include(c => c.YouthCenterActivity).ThenInclude(y => y.YouthCenter)
            .Include(c => c.CreatedByAdmin);

    public async Task<Cup?> GetByIdAsync(int id)
    {
        return await WithRelation()
            .FirstOrDefaultAsync(c => c.Id == id);
    }

    public async Task<Cup?> GetByIdWithDetailsAsync(int id)
    {
        return await _context.Cups
            .Include(c => c.YouthCenterActivity)
                .ThenInclude(y => y.Activity)
            .Include(c => c.YouthCenterActivity)
                .ThenInclude(y => y.YouthCenter)
            .Include(c => c.CreatedByAdmin)
            .Include(c => c.Groups)
                .ThenInclude(g => g.Teams)
            .Include(c => c.Groups)
                .ThenInclude(g => g.Matches)
                    .ThenInclude(m => m.TeamA)
            .Include(c => c.Groups)
                .ThenInclude(g => g.Matches)
                    .ThenInclude(m => m.TeamB)
            .Include(c => c.Matches.Where(m => m.GroupId == null)) // knockout only
                .ThenInclude(m => m.TeamA)
            .Include(c => c.Matches.Where(m => m.GroupId == null))
                .ThenInclude(m => m.TeamB)
            .Include(c => c.Matches.Where(m => m.GroupId == null))
                .ThenInclude(m => m.Winner)
            .FirstOrDefaultAsync(c => c.Id == id);
    }

    public async Task<IEnumerable<Cup>> GetAllAsync()
    {
        return await WithRelation()
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync();
    }

    public async Task<IEnumerable<Cup>> GetByStatusAsync(CupStatus status)
    {
        return await WithRelation()
            .Where(c => c.Status == status)
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync();
    }

    public async Task<IEnumerable<Cup>> GetByYouthCenterAsync(int youthCenterId)
    {
        return await WithRelation()
            .Where(c => c.YouthCenterActivity.YouthCenterId == youthCenterId)
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync();
    }

    public async Task<IEnumerable<Cup>> GetByActivityAsync(int activityId)
    {
        return await WithRelation()
            .Where(c => c.YouthCenterActivity.ActivityId == activityId)
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync();
    }

    public async Task<Cup> CreateAsync(Cup cup)
    {
        await _context.Cups.AddAsync(cup);
        await _context.SaveChangesAsync();
        return cup;
    }

    public async Task<Cup> UpdateAsync(Cup cup)
    {
        _context.Cups.Update(cup);
        await _context.SaveChangesAsync();
        return cup;
    }

    public async Task DeleteAsync(int id)
    {
        var cup = await GetByIdAsync(id);
        if (cup is null) return;

        _context.Cups.Remove(cup);
        await _context.SaveChangesAsync();
    }

    // ─── CupGroup ─────────────────────────────────────────────────────────────

    public async Task<CupGroup?> GetGroupByIdAsync(int groupId)
    {
        return await _context.CupGroups
            .Include(g => g.Teams)
            .Include(g => g.Matches)
                .ThenInclude(m => m.TeamA)
            .Include(g => g.Matches)
                .ThenInclude(m => m.TeamB)
            .FirstOrDefaultAsync(g => g.Id == groupId);
    }

    public async Task<IEnumerable<CupGroup>> GetGroupsByCupAsync(int cupId)
    {
        return await _context.CupGroups
            .Include(g => g.Teams)
            .Include(g => g.Matches)
                .ThenInclude(m => m.TeamA)
            .Include(g => g.Matches)
                .ThenInclude(m => m.TeamB)
            .Where(g => g.CupId == cupId)
            .OrderBy(g => g.GroupNumber)
            .ToListAsync();
    }

    public async Task CreateGroupsAsync(IEnumerable<CupGroup> groups)
    {
        await _context.CupGroups.AddRangeAsync(groups);
        await _context.SaveChangesAsync();
    }

    // ─── CupTeam ──────────────────────────────────────────────────────────────

    public async Task<CupTeam?> GetTeamByIdAsync(int teamId)
    {
        return await _context.CupTeams
            .Include(t => t.CaptainUser)
            .Include(t => t.Group)
            .FirstOrDefaultAsync(t => t.Id == teamId);
    }

    public async Task<CupTeam?> GetTeamByCupAndUserAsync(int cupId, int userId)
    {
        return await _context.CupTeams
            .FirstOrDefaultAsync(t =>
                t.CupId == cupId &&
                t.CaptainUserId == userId &&
                t.Status != CupTeamStatus.Rejected);
    }

    public async Task<IEnumerable<CupTeam>> GetTeamsByCupAsync(int cupId)
    {
        return await _context.CupTeams
            .Include(t => t.CaptainUser)
            .Include(t => t.Group)
            .Where(t => t.CupId == cupId)
            .OrderByDescending(t => t.RegisteredAt)
            .ToListAsync();
    }

    public async Task<IEnumerable<CupTeam>> GetPendingTeamsByCupAsync(int cupId)
    {
        return await _context.CupTeams
            .Include(t => t.CaptainUser)
            .Where(t => t.CupId == cupId && t.Status == CupTeamStatus.Pending)
            .OrderBy(t => t.RegisteredAt)
            .ToListAsync();
    }

    public async Task<IEnumerable<CupTeam>> GetAcceptedTeamsByCupAsync(int cupId)
    {
        return await _context.CupTeams
            .Where(t => t.CupId == cupId && t.Status == CupTeamStatus.Accepted)
            .OrderBy(t => t.RegisteredAt)
            .ToListAsync();
    }

    public async Task<CupTeam> CreateTeamAsync(CupTeam team)
    {
        await _context.CupTeams.AddAsync(team);
        await _context.SaveChangesAsync();
        return team;
    }

    public async Task<CupTeam> UpdateTeamAsync(CupTeam team)
    {
        _context.CupTeams.Update(team);
        await _context.SaveChangesAsync();
        return team;
    }

    public async Task<Cup> AcceptTeamAndIncrementCountAsync(int teamId)
    {
        var team = await _context.CupTeams
            .Include(t => t.Cup)
            .FirstOrDefaultAsync(t => t.Id == teamId)
            ?? throw new KeyNotFoundException($"CupTeam {teamId} not found");

        if (team.Status != CupTeamStatus.Pending)
            throw new InvalidOperationException(
                $"Cannot accept a team with status '{team.Status}'.");

        if (team.Cup.Status != CupStatus.RegistrationOpen)
            throw new InvalidOperationException(
                $"Cannot accept teams when cup status is '{team.Cup.Status}'.");

        if (team.Cup.CurrentTeamCount >= team.Cup.MaxTeams)
            throw new InvalidOperationException("The cup is already full.");

        team.Status = CupTeamStatus.Accepted;
        team.ReviewedAt = DateTime.UtcNow;
        team.Cup.CurrentTeamCount++;

        await _context.SaveChangesAsync();

        return team.Cup;
    }

    public async Task RejectTeamAsync(int teamId)
    {
        var team = await _context.CupTeams
            .FirstOrDefaultAsync(t => t.Id == teamId)
            ?? throw new KeyNotFoundException($"CupTeam {teamId} not found");

        if (team.Status != CupTeamStatus.Pending)
            throw new InvalidOperationException(
                $"Cannot reject a team with status '{team.Status}'.");

        team.Status = CupTeamStatus.Rejected;
        team.ReviewedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();
    }

    public async Task AssignGroupsToTeamsAsync(IEnumerable<(int TeamId, int GroupId)> assignments)
    {
        var teamIds = assignments.Select(a => a.TeamId).ToList();
        var teams = await _context.CupTeams
            .Where(t => teamIds.Contains(t.Id))
            .ToListAsync();

        var map = assignments.ToDictionary(a => a.TeamId, a => a.GroupId);
        foreach (var team in teams)
        {
            if (map.TryGetValue(team.Id, out var groupId))
                team.GroupId = groupId;
        }

        await _context.SaveChangesAsync();
    }
    public async Task DeleteTeamAsync(int teamId)
    {
        var team = await _context.CupTeams.FirstOrDefaultAsync(t => t.Id == teamId);
        if (team is null) return;
        _context.CupTeams.Remove(team);
        await _context.SaveChangesAsync();
    }
    public async Task UpdateTeamStandingsAsync(int teamId, int pointsDelta, int winsDelta, int drawsDelta,
       int lossesDelta, int goalsForDelta, int goalsAgainstDelta, int fairPlayDelta = 0)
    {
        var team = await _context.CupTeams
            .FirstOrDefaultAsync(t => t.Id == teamId)
            ?? throw new KeyNotFoundException($"CupTeam {teamId} not found");

        team.Points += pointsDelta;
        team.Wins += winsDelta;
        team.Draws += drawsDelta;
        team.Losses += lossesDelta;
        team.GoalsFor += goalsForDelta;
        team.GoalsAgainst += goalsAgainstDelta;
        team.FairPlayPoints += fairPlayDelta;
        await _context.SaveChangesAsync();
    }

    // ─── CupMatch ─────────────────────────────────────────────────────────────

    public async Task<CupMatch?> GetMatchByIdAsync(int matchId)
    {
        return await _context.CupMatches
            .Include(m => m.TeamA)
            .Include(m => m.TeamB)
            .Include(m => m.Winner)
            .Include(m => m.Group)
            .FirstOrDefaultAsync(m => m.Id == matchId);
    }

    public async Task<IEnumerable<CupMatch>> GetMatchesByCupAsync(int cupId)
    {
        return await _context.CupMatches
            .Include(m => m.TeamA)
            .Include(m => m.TeamB)
            .Include(m => m.Winner)
            .Include(m => m.Group)
            .Where(m => m.CupId == cupId)
            .OrderBy(m => m.Stage)
            .ThenBy(m => m.Round)
            .ThenBy(m => m.MatchNumber)
            .ToListAsync();
    }

    public async Task<IEnumerable<CupMatch>> GetMatchesByGroupAsync(int groupId)
    {
        return await _context.CupMatches
            .Include(m => m.TeamA)
            .Include(m => m.TeamB)
            .Include(m => m.Winner)
            .Where(m => m.GroupId == groupId)
            .OrderBy(m => m.MatchNumber)
            .ToListAsync();
    }

    public async Task<IEnumerable<CupMatch>> GetKnockoutMatchesByCupAsync(int cupId)
    {
        return await _context.CupMatches
            .Include(m => m.TeamA)
            .Include(m => m.TeamB)
            .Include(m => m.Winner)
            .Where(m => m.CupId == cupId && m.GroupId == null)
            .OrderBy(m => m.Stage)
            .ThenBy(m => m.MatchNumber)
            .ToListAsync();
    }

    public async Task<IEnumerable<CupMatch>> GetMatchesByStageAsync(int cupId, CupMatchStage stage)
    {
        return await _context.CupMatches
            .Include(m => m.TeamA)
            .Include(m => m.TeamB)
            .Include(m => m.Winner)
            .Where(m => m.CupId == cupId && m.Stage == stage)
            .OrderBy(m => m.MatchNumber)
            .ToListAsync();
    }

    public async Task<bool> AllGroupMatchesCompletedAsync(int cupId)
    {
        return !await _context.CupMatches
            .AnyAsync(m =>
                m.CupId == cupId &&
                m.Stage == CupMatchStage.GroupStage &&
                m.Status != CupMatchStatus.Completed);
    }

    public async Task CreateMatchesAsync(IEnumerable<CupMatch> matches)
    {
        await _context.CupMatches.AddRangeAsync(matches);
        await _context.SaveChangesAsync();
    }

    public async Task<CupMatch> UpdateMatchAsync(CupMatch match)
    {
        _context.CupMatches.Update(match);
        await _context.SaveChangesAsync();
        return match;
    }

    public async Task<CupMatch> EnterMatchResultAsync(int matchId, int scoreA, int scoreB,
        int? penaltyScoreA = null, int? penaltyScoreB = null, int? winnerId = null,
        int? yellowA = null, int? yellowB = null, int? redA = null, int? redB = null)
    {
        var match = await _context.CupMatches
            .FirstOrDefaultAsync(m => m.Id == matchId)
            ?? throw new KeyNotFoundException();

        match.ScoreA = scoreA;
        match.ScoreB = scoreB;
        match.WinnerId = winnerId;
        match.PenaltyScoreA = penaltyScoreA;
        match.PenaltyScoreB = penaltyScoreB;
        match.Status = CupMatchStatus.Completed;
        match.YellowCardsA = yellowA;
        match.YellowCardsB = yellowB;
        match.RedCardsA = redA;
        match.RedCardsB = redB;
        await _context.SaveChangesAsync();

        return match;
    }

    public async Task AdvanceWinnerToNextRoundAsync(
        int cupId,
        int currentRound,
        int currentMatchNumber,
        int winnerTeamId)
    {
        var nextMatchNumber = (int)Math.Ceiling(currentMatchNumber / 2.0);
        var nextRound = currentRound + 1;

        var nextMatch = await _context.CupMatches
            .FirstOrDefaultAsync(m =>
                m.CupId == cupId &&
                m.Round == nextRound &&
                m.MatchNumber == nextMatchNumber &&
                m.GroupId == null);

        if (nextMatch is null) return; // final had no next match

        // Odd MatchNumber → TeamA slot, Even → TeamB slot
        if (currentMatchNumber % 2 != 0)
            nextMatch.TeamAId = winnerTeamId;
        else
            nextMatch.TeamBId = winnerTeamId;

        await _context.SaveChangesAsync();
    }
    public async Task SeedKnockoutMatchesAsync(int cupId)
    {
        var cup = await _context.Cups.FirstOrDefaultAsync(c => c.Id == cupId)
            ?? throw new NotFoundException(
                messageAr: "لم يتم العثور على البطولة المطلوبة.", messageEn: "Cup not found.");

        var groups = await _context.CupGroups
            .Include(g => g.Teams)
            .Include(g => g.Matches)
            .Where(g => g.CupId == cupId)
            .OrderBy(g => g.GroupNumber)
            .ToListAsync();

        var ranked = groups.Select(g => StandingsRanker.Rank(g.Teams, g.Matches)).ToList();




        int advancing = cup.TeamsAdvancingPerGroup;
        var pairs = new List<(int A, int B)>();
        if (cup.WildcardsAdvancing > 0)
        {
            var seeds = WildcardSeeder.Pick(ranked, advancing, cup.WildcardsAdvancing);
            pairs.AddRange(WildcardSeeder.Pair(seeds).Select(p => (p.A.TeamId, p.B.TeamId)));
        }
        else if (groups.Count == 1)
        {
            pairs.Add((ranked[0][0].Id, ranked[0][1].Id));
        }
        else if (advancing == 2)
        {
            var top = new List<(int, int)>();
            var bottom = new List<(int, int)>();
            for (int p = 0; p + 1 < groups.Count; p += 2)
            {
                var g1 = ranked[p];
                var g2 = ranked[p + 1];
                top.Add((g1[0].Id, g2[1].Id));     // A1 × B2
                bottom.Add((g2[0].Id, g1[1].Id));  // B1 × A2
            }
            pairs.AddRange(top);
            pairs.AddRange(bottom);
        }
        else // advancing == 1: الأول يقابل الأخير
        {
            for (int i = 0; i < groups.Count / 2; i++)
                pairs.Add((ranked[i][0].Id, ranked[groups.Count - 1 - i][0].Id));
        }

        int knockoutTeams = groups.Count * advancing + cup.WildcardsAdvancing;
        var firstRoundStage = knockoutTeams switch
        {
            2 => CupMatchStage.FinalMatch,
            4 => CupMatchStage.SemiFinal,
            8 => CupMatchStage.QuarterFinal,
            16 => CupMatchStage.RoundOf16,
            _ => CupMatchStage.RoundOf32
        }
;

        var firstRound = await _context.CupMatches
            .Where(m => m.CupId == cupId && m.GroupId == null && m.Stage == firstRoundStage)
            .OrderBy(m => m.MatchNumber)
            .ToListAsync();

        if (firstRound.Count != pairs.Count)
            throw new BusinessException(
                messageAr: "عدد مباريات الدور الأول لا يطابق عدد المتأهلين.",
                messageEn: "First-round match count does not match the qualified teams.");

        for (int i = 0; i < pairs.Count; i++)
        {
            firstRound[i].TeamAId = pairs[i].A;
            firstRound[i].TeamBId = pairs[i].B;
        }

        await _context.SaveChangesAsync();
    }

    public async Task AssignThirdPlaceParticipantAsync(int cupId, int teamId)
    {
        var thirdPlaceMatch = await _context.CupMatches
        .FirstOrDefaultAsync(m => m.CupId == cupId && m.Stage == CupMatchStage.ThirdPlace);

        if (thirdPlaceMatch == null) return;
        if (thirdPlaceMatch.TeamAId == null)
            thirdPlaceMatch.TeamAId = teamId;
        else if (thirdPlaceMatch.TeamBId == null)
            thirdPlaceMatch.TeamBId = teamId;
        else
            throw new BusinessException(
                messageAr: "مباراة تحديد المركز الثالث ممتلئة بالفعل.",
                messageEn: "The third-place match is already full.");

        await _context.SaveChangesAsync();
    }

    public async Task<(List<Cup> Items, int Total)> GetPagedAsync(CupListQuery q)
    {
        var baseQ = _context.Cups.AsNoTracking().AsQueryable();
        if (q.Status != null)
            baseQ = baseQ.Where(c => c.Status == q.Status);
        if (q.YouthCenterId != null)
            baseQ = baseQ.Where(c => c.YouthCenterActivity.YouthCenterId == q.YouthCenterId);

        var total = await baseQ.CountAsync();
        var page = Math.Max(1, q.PageNumber);
        var size = Math.Clamp(q.PageSize, 1, 50);

        List<int> ids;
        if (q.Latitude != null && q.Longitude != null)
        {
            var points = await baseQ.Select(c => new
            {
                c.Id,
                c.CreatedAt,
                Lat = c.YouthCenterActivity.YouthCenter.Latitude,
                Lng = c.YouthCenterActivity.YouthCenter.Longitude
            }).ToListAsync();

            ids = points
                .OrderBy(p => p.Lat == null || p.Lng == null
                    ? double.MaxValue
                    : Haversine(q.Latitude.Value, q.Longitude.Value, p.Lat.Value, p.Lng.Value))
                .ThenByDescending(p => p.CreatedAt)
                .Skip((page - 1) * size).Take(size)
                .Select(p => p.Id).ToList();
        }
        else
        {
            ids = await baseQ
                .OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id)
                .Skip((page - 1) * size).Take(size)
                .Select(c => c.Id).ToListAsync();
        }

        var items = await WithRelation().Where(c => ids.Contains(c.Id)).ToListAsync();
        var order = ids.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i);
        return (items.OrderBy(c => order[c.Id]).ToList(), total);
    }

    private static double Haversine(double lat1, double lon1, double lat2, double lon2)
    {
        const double R = 6371000;
        static double Rad(double d) => d * Math.PI / 180;
        var dLat = Rad(lat2 - lat1);
        var dLon = Rad(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) *
                Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * R * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }
    public async Task<int?> GetCupIdByTeamIdAsync(int teamId)
    {
        return await _context.CupTeams
            .AsNoTracking()
            .Where(t => t.Id == teamId)
            .Select(t => (int?)t.CupId)
            .FirstOrDefaultAsync();
    }

    public async Task<Cup?> GetByIdForUpdateAsync(int cupId)
    {
        return await _context.Cups
            .FromSqlInterpolated(
                $"SELECT * FROM [Cups] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {cupId}")
            .AsTracking()
            .SingleOrDefaultAsync();
    }

    public async Task ExecuteInTransactionAsync(Func<Task> operation)
    {
        await using var transaction =
            await _context.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted);

        try
        {
            await operation();
            await transaction.CommitAsync();
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }

    }

    public async Task UpdateMatchesAsync(IEnumerable<CupMatch> matches)
    {
        _context.CupMatches.UpdateRange(matches);
        await _context.SaveChangesAsync();
    }

    public Task<CupPlayer?> GetPlayerByIdAsync(int id) =>
        _context.CupPlayers.Include(p => p.Team).FirstOrDefaultAsync(p => p.Id == id);

    public Task<List<CupPlayer>> GetPlayersByTeamAsync(int teamId) =>
        _context.CupPlayers.AsNoTracking().Where(p => p.TeamId == teamId)
            .OrderBy(p => p.ShirtNumber == null).ThenBy(p => p.ShirtNumber).ThenBy(p => p.Name)
            .ToListAsync();

    public Task<List<CupPlayer>> GetPlayersByCupAsync(int cupId) =>
        _context.CupPlayers.AsNoTracking().Where(p => p.Team.CupId == cupId).ToListAsync();

    public async Task<CupPlayer> CreatePlayerAsync(CupPlayer p)
    {
        await _context.CupPlayers.AddAsync(p);
        await _context.SaveChangesAsync();
        return p;
    }

    public async Task UpdatePlayerAsync(CupPlayer p)
    {
        _context.CupPlayers.Update(p);
        await _context.SaveChangesAsync();
    }

    public async Task DeletePlayerAsync(int id)
    {
        var p = await _context.CupPlayers.FirstOrDefaultAsync(x => x.Id == id);
        if (p is null) return;
        _context.CupPlayers.Remove(p);
        await _context.SaveChangesAsync();
    }

    public Task<bool> PlayerHasEventsAsync(int playerId) =>
        _context.CupMatchEvents.AnyAsync(e => e.PlayerId == playerId || e.RelatedPlayerId == playerId);

    public Task<List<CupMatchEvent>> GetEventsByMatchAsync(int matchId) =>
        _context.CupMatchEvents.AsNoTracking()
            .Include(e => e.Player).Include(e => e.RelatedPlayer)
            .Where(e => e.MatchId == matchId)
            .OrderBy(e => e.Minute == null).ThenBy(e => e.Minute).ThenBy(e => e.Id)
            .ToListAsync();

    public async Task ReplaceMatchEventsAsync(int matchId, IEnumerable<CupMatchEvent> events)
    {
        var old = _context.CupMatchEvents.Where(e => e.MatchId == matchId);
        _context.CupMatchEvents.RemoveRange(old);
        await _context.CupMatchEvents.AddRangeAsync(events);
        await _context.SaveChangesAsync();
    }

    public async Task<List<TopScorerDto>> GetTopScorersAsync(int cupId, int take)
    {
        var rows = await _context.CupMatchEvents.AsNoTracking()
            .Where(e => e.Match.CupId == cupId && e.PlayerId != null &&
                        e.Type != CupEventType.OwnGoal &&
                        e.Match.Status == CupMatchStatus.Completed)
            .GroupBy(e => new { e.PlayerId, e.Player!.Name, e.TeamId, TeamName = e.Team.TeamName })
            .Select(g => new TopScorerDto
            {
                PlayerId = g.Key.PlayerId!.Value,
                PlayerName = g.Key.Name,
                TeamId = g.Key.TeamId,
                TeamName = g.Key.TeamName,
                Goals = g.Count(e => e.Type == CupEventType.Goal),
                Assists = g.Count(e => e.Type == CupEventType.Assist),
                YellowCards = g.Count(e => e.Type == CupEventType.YellowCard),
                RedCards = g.Count(e => e.Type == CupEventType.RedCard)
            })
            .Where(x => x.Goals > 0 || x.Assists > 0)
            .OrderByDescending(x => x.Goals).ThenByDescending(x => x.Assists)
            .ThenBy(x => x.YellowCards + x.RedCards * 3).ThenBy(x => x.PlayerName)
            .Take(take)
            .ToListAsync();
        return rows;
    }
}
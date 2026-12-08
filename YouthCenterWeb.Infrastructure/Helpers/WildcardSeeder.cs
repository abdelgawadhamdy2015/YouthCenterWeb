using YouthCenterWeb.YouthCenterWeb.Domain.Entities;

namespace YouthCenterWeb.YouthCenterWeb.Application.Common.Helpers;

public static class WildcardSeeder
{
    public record Qualifier(int TeamId, int GroupIndex, int Rank);

    /// ranked[g] = ترتيب فرق المجموعة g (من StandingsRanker).
    /// يرجع المتأهلين مرتبين من الأقوى للأضعف: كل الأوائل ثم الثواني ... ثم الـ wildcards.
    public static List<Qualifier> Pick(List<List<CupTeam>> ranked, int advancing, int wildcards)
    {
        var result = new List<Qualifier>();

        for (int rank = 0; rank < advancing; rank++)
        {
            var tier = ranked.Select((g, gi) => (T: g[rank], G: gi));
            result.AddRange(OrderTier(tier).Select(x => new Qualifier(x.T.Id, x.G, rank + 1)));
        }

        var wildTier = ranked.Select((g, gi) => (T: g[advancing], G: gi));
        result.AddRange(OrderTier(wildTier).Take(wildcards)
            .Select(x => new Qualifier(x.T.Id, x.G, advancing + 1)));

        return result;
    }

    private static IEnumerable<(CupTeam T, int G)> OrderTier(IEnumerable<(CupTeam T, int G)> tier) =>
        tier.OrderByDescending(x => x.T.Points)
            .ThenByDescending(x => x.T.GoalsFor - x.T.GoalsAgainst)
            .ThenByDescending(x => x.T.GoalsFor)
            .ThenBy(x => x.T.FairPlayPoints)
            .ThenBy(x => x.T.Id);

    /// يزوّج المتأهلين بترتيب الـ seeds، ويتفادى لقاء فريقين من نفس المجموعة في الدور الأول
    public static List<(Qualifier A, Qualifier B)> Pair(List<Qualifier> seeds)
    {
        var order = BracketHelper.SeedOrder(seeds.Count);
        var pairs = new List<(Qualifier A, Qualifier B)>();
        for (int i = 0; i < seeds.Count; i += 2)
            pairs.Add((seeds[order[i] - 1], seeds[order[i + 1] - 1]));

        for (int i = 0; i < pairs.Count; i++)
        {
            if (pairs[i].A.GroupIndex != pairs[i].B.GroupIndex) continue;

            for (int j = 0; j < pairs.Count; j++)
            {
                if (j == i) continue;
                // بدّل الفريق الأضعف بين المباراتين لو ده بيحل التعارض من غير ما يعمل غيره
                if (pairs[i].A.GroupIndex != pairs[j].B.GroupIndex &&
                    pairs[j].A.GroupIndex != pairs[i].B.GroupIndex)
                {
                    var bi = pairs[i].B;
                    var bj = pairs[j].B;
                    pairs[i] = (pairs[i].A, bj);
                    pairs[j] = (pairs[j].A, bi);
                    break;
                }
            }
        }
        return pairs;
    }
}
using League.Models;

namespace League.Controls;

public partial class PlayerCardControl
{
    private readonly Label _recentKda = new() { Text = "KDA  —", AutoEllipsis = true };
    private readonly Label _recentWinRate = new() { Text = "胜率  —", AutoEllipsis = true };
    private readonly Label _recentDamageRank = new() { Text = "友方伤排  —", AutoEllipsis = true };
    private ToolTip? _statisticsTips;

    public void ClearRecentStatistics()
    {
        _recentKda.Text = "KDA  —";
        _recentWinRate.Text = "胜率  —";
        _recentWinRate.ForeColor = Theme.Ink;
        _recentDamageRank.Text = "友方伤排  —";
        _recentDamageRank.ForeColor = Theme.Ink;
        _statisticsTips?.SetToolTip(_recentKda, "");
        _statisticsTips?.SetToolTip(_recentWinRate, "");
        _statisticsTips?.SetToolTip(_recentDamageRank, "");
        ReflowRanks();
    }

    public void SetRecentStatistics(PlayerMatchInfo info) => SetRecentStatistics(info, currentChampionOnly: false);

    public void SetRecentStatistics(PlayerMatchInfo info, bool currentChampionOnly)
    {
        var statistics = RoomRecentStatistics.From(info);
        _recentWinRate.Text =
            statistics.WinRate is not double rate ? "胜率  —"
            : currentChampionOnly ? $"胜率  {rate:0.#}%({statistics.Games}场)"
            : $"胜率  {rate:0.#}%";
        _recentWinRate.ForeColor =
            statistics.WinRate is not double shown ? Theme.Ink
            : shown >= 50 ? Theme.Win
            : Theme.Loss;
        var sample = currentChampionOnly
            ? $"当前英雄最近 {statistics.Games} 场（已拉取战绩内，不含重开）"
            : $"当前战绩列表最近 {statistics.Games} 场（最多 20 场，不含重开）";
        // ARAM: Mayhem games carry an estimated score, which says more than the KDA in a mode of constant fights.
        if (statistics.AverageScore is double score)
        {
            _recentKda.Text = $"评分  {score:0.0}";
            _statisticsTips?.SetToolTip(
                _recentKda,
                $"{sample}中 {statistics.ScoredGames} 场海克斯大乱斗的平均估算评分（不含重开）\n"
                    + "按 WeGame 海克斯大乱斗评分拟合的估算，不是 WeGame 的数据；单场平均相差约 0.7 分。"
            );
        }
        else
        {
            _recentKda.Text = statistics.Kda is double kda ? $"KDA  {kda:0.0}" : "KDA  —";
            _statisticsTips?.SetToolTip(
                _recentKda,
                sample + "\nKDA = 3 ×（总击杀 + 总助攻）/ 总死亡；零死亡按 1 计算。"
            );
        }
        _statisticsTips?.SetToolTip(_recentWinRate, sample + "\n胜率 = 胜场 / 总场次。");
        if (statistics.AverageDamageRank is double damageRank)
        {
            _recentDamageRank.Text = $"友方伤排  {damageRank:0.0}";
            _recentDamageRank.ForeColor =
                damageRank <= 2 ? Theme.Win
                : damageRank >= 4 ? Theme.Loss
                : Theme.Ink;
            string coverage =
                statistics.DamageRankedGames == statistics.Games
                    ? sample
                    : $"{sample}中 {statistics.DamageRankedGames} 场";
            _statisticsTips?.SetToolTip(
                _recentDamageRank,
                coverage + "\n按每场对英雄总伤害在同队内的名次取平均（1 为最高）。"
            );
        }
        else
        {
            _recentDamageRank.Text = "友方伤排  —";
            _recentDamageRank.ForeColor = Theme.Ink;
            _statisticsTips?.SetToolTip(_recentDamageRank, "");
        }
        // The rank on each line gets whatever the new text leaves.
        ReflowRanks();
    }
}

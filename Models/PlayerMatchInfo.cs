namespace League.Models
{
    public class PlayerMatchInfo
    {
        public PlayerMatchInfo CopyForChampion(int championId)
        {
            var copy = (PlayerMatchInfo)MemberwiseClone();
            copy.Player = Player.Copy();
            copy.Player.ChampionId = championId;
            return copy;
        }

        public PlayerInfo Player { get; set; }
        public List<ListViewItem> MatchItems { get; set; } = new List<ListViewItem>();
        public ImageList HeroIcons { get; set; } = new ImageList { ImageSize = new Size(20, 20) };

        //用于表示该对象是否来自缓存
        public bool IsFromCache { get; set; }

        // 新增：用于存储比赛的唯一标识（gameId + teamId）
        public List<string> MatchKeys { get; set; } = new List<string>();

        // 读取 MatchKeys 作为 Matches
        public IEnumerable<string> Matches => MatchKeys;

        public string PartyId { get; set; } // 加上这个字段用于判断组队身份

        public List<bool> WinHistory { get; set; } = new(); // 新增: 每场 true=胜利, false=失败

        public List<MatchStat> RecentMatches { get; set; } = new List<MatchStat>();

        public PlayerBehavior Behavior { get; set; } = new PlayerBehavior();

        /// <summary>
        /// Wins and counted games over the newest <paramref name="limit" /> entries. A remake is neither a win nor a
        /// loss, so it is left out of both numbers.
        /// </summary>
        public (int Wins, int Games) WinRecord(int limit = int.MaxValue)
        {
            int wins = 0,
                games = 0;
            for (int i = 0; i < Math.Min(limit, WinHistory.Count); i++)
            {
                if (IsRemake(i))
                {
                    continue;
                }

                games++;
                if (WinHistory[i])
                {
                    wins++;
                }
            }

            return (wins, games);
        }

        /// <summary>Whether the game at <paramref name="index" /> of the history was a remake.</summary>
        public bool IsRemake(int index) =>
            index < MatchItems.Count && MatchItems[index].ForeColor == MatchResult.RemakeColor
            || index < RecentMatches.Count && RecentMatches[index].GameEndedInEarlySurrender;

        /// <summary>
        /// Returns a view of this player's loaded history containing only games played on <paramref name="championId" />.
        /// Shares <see cref="HeroIcons" /> and <see cref="Player" /> without mutating the source instance.
        /// </summary>
        public PlayerMatchInfo FilterByChampion(int championId)
        {
            var filtered = new PlayerMatchInfo
            {
                Player = Player,
                HeroIcons = HeroIcons,
                IsFromCache = IsFromCache,
                PartyId = PartyId,
                Behavior = Behavior,
            };
            if (championId <= 0)
            {
                return filtered;
            }

            for (int i = 0; i < RecentMatches.Count; i++)
            {
                if (RecentMatches[i].ChampionId != championId)
                {
                    continue;
                }

                filtered.RecentMatches.Add(RecentMatches[i]);
                if (i < WinHistory.Count)
                {
                    filtered.WinHistory.Add(WinHistory[i]);
                }

                if (i < MatchItems.Count)
                {
                    filtered.MatchItems.Add(MatchItems[i]);
                }

                if (i < MatchKeys.Count)
                {
                    filtered.MatchKeys.Add(MatchKeys[i]);
                }
            }

            return filtered;
        }
    }

    public class MatchStat
    {
        public int ChampionId { get; set; }
        public int Kills { get; set; }
        public int Deaths { get; set; }
        public int Assists { get; set; }

        // 核心压力信号
        public int EnemyMissingPings { get; set; }
        public int EnemyVisionPings { get; set; }
        public int GetBackPings { get; set; }
        public int DangerPings { get; set; }

        public bool GameEndedInSurrender { get; set; }
        public bool GameEndedInEarlySurrender { get; set; }
        public int GameDurationMinutes { get; set; }

        /// <summary>1-based rank of this player's champion damage within their team; null when unavailable.</summary>
        public int? TeamDamageRank { get; set; }
    }
}

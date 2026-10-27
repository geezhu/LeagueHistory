using League.Infrastructure;
using League.Managers;
using League.Models;

namespace League.Parsers
{
    public class PlayerInfoFactory
    {
        private readonly PlayerCardFactory _failedCards;
        private readonly Func<IGameResources> _resources;

        // resources 用委托：未注入资源时调用方每次取当前的 Globals.resLoading。
        public PlayerInfoFactory(PlayerCardFactory failedCards, Func<IGameResources> resources)
        {
            _failedCards = failedCards;
            _resources = resources;
        }

        public PlayerMatchInfo CreateHiddenPlayerInfo(long summonerId, int championId)
        {
            string championName = _resources().GetChampionById(championId)?.Name ?? "Unknown";
            Image championIcon = LoadDefaultImage();

            return new PlayerMatchInfo
            {
                Player = new PlayerInfo
                {
                    SummonerId = summonerId,
                    ChampionId = championId,
                    ChampionName = championName,
                    Avatar = championIcon,
                    GameName = "隐藏玩家",
                    FullName = "隐藏玩家",
                    SoloRank = "隐藏",
                    FlexRank = "隐藏",
                    IsPublic = "隐藏",
                    NameColor = Color.Gray,
                },
                MatchItems = new List<ListViewItem>(),
                HeroIcons = new ImageList(),
            };
        }

        public PlayerMatchInfo CreateFailedPlayerInfo(long summonerId, int championId)
        {
            return _failedCards.CreateFailedPlayerInfo(summonerId, championId);
        }

        private Image LoadDefaultImage()
        {
            try
            {
                var path = AppDomain.CurrentDomain.BaseDirectory + "Assets\\Defaults\\Profile.png";
                if (File.Exists(path))
                {
                    return Image.FromFile(path);
                }
            }
            catch { }
            return new Bitmap(64, 64);
        }
    }
}

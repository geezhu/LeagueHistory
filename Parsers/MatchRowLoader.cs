using League.Infrastructure;
using League.Models;
using League.Services;
using Newtonsoft.Json.Linq;

namespace League.Parsers
{
    /// <summary>
    /// What only the full history row draws: summoner spells, runes, items, the player's own augments and both teams'
    /// champions. <see cref="MatchParserSgp"/> reads the compact row from the JSON alone; a row calls this the first
    /// time it paints in full, so the roughly 25 icons a game are not read for rows that never show.
    /// </summary>
    public class MatchRowLoader
    {
        private readonly IGameResources? _resources;

        public MatchRowLoader(IGameResources? resources = null)
        {
            _resources = resources;
        }

        // 未注入时每次取当前的 Globals.resLoading：客户端重连会换掉它。
        private IGameResources Resources => _resources ?? FormMain.Globals.resLoading;

        public async Task LoadAsync(MatchInfo info, string summonerId, string gameName, string tagLine)
        {
            var participants = info.AllParticipants;
            var self = participants?.FirstOrDefault(p => (string)p["puuid"] == info.CurrPuuid);
            if (participants == null || self == null)
            {
                return;
            }

            var resources = await LoadRowResourcesAsync(self);
            var augments = await LoadAugmentsAsync(ExtractAugments(self));
            info.SummonerSpells = new[] { resources.spellImg1, resources.spellImg2 };
            info.SpellNames[0] = resources.spellName1;
            info.SpellDescriptions[0] = resources.spellDesc1;
            info.SpellNames[1] = resources.spellName2;
            info.SpellDescriptions[1] = resources.spellDesc2;
            info.Items = resources.items ?? new Item[0];
            info.PrimaryRunes = resources.primaryRunes ?? new RuneInfo[0];
            info.SecondaryRunes = resources.secondaryRunes ?? new RuneInfo[0];
            info.StatRunes = resources.statRunes ?? new RuneInfo[3];
            lock (info.AllPlayersAugments)
            {
                // The detail view may have loaded them first; the table owns one copy, which MatchInfo disposes.
                if (info.AllPlayersAugments.TryGetValue(info.CurrPuuid, out var loaded))
                {
                    foreach (var augment in augments)
                    {
                        augment?.Icon?.Dispose();
                    }
                    augments = loaded;
                }
                else
                {
                    info.AllPlayersAugments[info.CurrPuuid] = augments;
                }
            }
            info.Augments = augments;
            await LoadTeamMembers(info, participants, summonerId, gameName, tagLine);
        }

        // 修改海克斯符文加载方法，确保正确处理空值
        private async Task<RuneInfo[]> LoadAugmentsAsync(int[] augmentIds)
        {
            if (augmentIds == null || augmentIds.Length == 0)
            {
                return Array.Empty<RuneInfo>();
            }

            using var semaphore = new SemaphoreSlim(3);
            var tasks = augmentIds
                .Where(id => id > 0)
                .Select(async id =>
                {
                    var rune = new RuneInfo
                    {
                        id = id,
                        name = $"海克斯 {id}",
                        longDesc = "图片加载失败，打开详情时将重试",
                    };
                    await semaphore.WaitAsync();
                    try
                    {
                        var (img, name, desc) = await Resources.GetAugmentInfoAsync(id);
                        rune.Icon = img;
                        rune.name = name;
                        rune.longDesc = img == null ? desc + "\n图片未加载，打开详情时将重试" : desc;
                    }
                    catch (Exception ex)
                    {
                        AppLog.Shared.Warn(LogCategory.Data, $"加载海克斯符文 {id} 失败", ex);
                    }
                    finally
                    {
                        semaphore.Release();
                    }
                    return rune; // Keep its ID and position even when the image is missing.
                });
            return await Task.WhenAll(tasks);
        }

        // 修改 ExtractAugments 方法，确保正确处理空值
        private int[] ExtractAugments(JObject participant)
        {
            if (participant == null)
            {
                return Array.Empty<int>();
            }

            int[] augIds = new int[]
            {
                participant["playerAugment1"]?.Value<int>() ?? 0,
                participant["playerAugment2"]?.Value<int>() ?? 0,
                participant["playerAugment3"]?.Value<int>() ?? 0,
                participant["playerAugment4"]?.Value<int>() ?? 0,
                participant["playerAugment5"]?.Value<int>() ?? 0,
                participant["playerAugment6"]?.Value<int>() ?? 0,
            };

            return augIds.Where(x => x > 0).ToArray();
        }

        private async Task<RuneInfo[]> LoadStatRunesAsync(JObject participant)
        {
            JToken perks = participant["perks"];
            if (perks == null)
            {
                return new RuneInfo[3];
            }
            JToken statPerks = perks["statPerks"];
            if (statPerks == null)
            {
                return new RuneInfo[3];
            }
            int[] statRuneIds = new int[3]
            {
                statPerks["offense"]?.Value<int>() ?? 0,
                statPerks["flex"]?.Value<int>() ?? 0,
                statPerks["defense"]?.Value<int>() ?? 0,
            };
            IEnumerable<Task<RuneInfo>> statRuneTasks = statRuneIds.Select(
                async delegate(int runeId, int index)
                {
                    if (runeId <= 0)
                    {
                        return new RuneInfo();
                    }
                    var (image, name, description) = await Resources.GetRuneInfoAsync(runeId);
                    return new RuneInfo
                    {
                        id = runeId, // 或 RuneId = runeId
                        RuneId = runeId,
                        Icon = image,
                        name = name, // 补上小写
                        Name = name,
                        longDesc = description,
                        Description = description,
                    };
                }
            );
            return await Task.WhenAll(statRuneTasks);
        }

        private async Task<(
            Image spellImg1,
            Image spellImg2,
            string spellName1,
            string spellDesc1,
            string spellName2,
            string spellDesc2,
            RuneInfo[] primaryRunes,
            RuneInfo[] secondaryRunes,
            RuneInfo[] statRunes,
            Item[] items
        )> LoadRowResourcesAsync(JObject participant)
        {
            int spell1Id = participant["spell1Id"]?.Value<int>() ?? 0;
            int spell2Id = participant["spell2Id"]?.Value<int>() ?? 0;
            Task<(Image image, string name, string description)> spell1Task = Resources.GetSpellInfoAsync(spell1Id);
            Task<(Image image, string name, string description)> spell2Task = Resources.GetSpellInfoAsync(spell2Id);
            Task<(RuneInfo[] Primary, RuneInfo[] Secondary)> runesTask = LoadRunesSimpleAsync(participant);
            Task<RuneInfo[]> statRunesTask = LoadStatRunesAsync(participant);
            Task<Item[]> itemsTask = LoadItemsSimpleAsync(participant);
            await Task.WhenAll(spell1Task, spell2Task, runesTask, statRunesTask, itemsTask);
            var (spellImg1, spellName1, spellDesc1) = await spell1Task;
            var (spellImg2, spellName2, spellDesc2) = await spell2Task;
            RuneInfo[] primaryRunes;
            RuneInfo[] secondaryRunes;
            (primaryRunes, secondaryRunes) = await runesTask;
            return (
                spellImg1,
                spellImg2,
                spellName1,
                spellDesc1,
                spellName2,
                spellDesc2,
                primaryRunes,
                secondaryRunes,
                statRunes: await statRunesTask,
                items: await itemsTask
            );
        }

        private async Task<(RuneInfo[] Primary, RuneInfo[] Secondary)> LoadRunesSimpleAsync(JObject participant)
        {
            JToken perks = participant["perks"];
            if (perks == null)
            {
                return (Primary: null, Secondary: null);
            }
            if (!(perks["styles"] is JArray styles))
            {
                return (Primary: null, Secondary: null);
            }
            JToken primaryStyle = styles.FirstOrDefault((s) => s["description"]?.ToString() == "primaryStyle");
            return new ValueTuple<RuneInfo[], RuneInfo[]>(
                item2: await LoadRuneStyleAsync(
                    styles.FirstOrDefault((s) => s["description"]?.ToString() == "subStyle"),
                    2
                ),
                item1: await LoadRuneStyleAsync(primaryStyle, 4)
            );
        }

        private async Task<RuneInfo[]> LoadRuneStyleAsync(JToken style, int maxCount)
        {
            if (style == null)
            {
                return null;
            }
            if (!(style["selections"] is JArray selections))
            {
                return null;
            }
            IEnumerable<Task<RuneInfo>> runeTasks = selections
                .Cast<JObject>()
                .Take(maxCount)
                .Select(
                    async delegate(JObject selection)
                    {
                        int runeId = selection["perk"]?.Value<int>() ?? 0;
                        if (runeId <= 0)
                        {
                            return null;
                        }
                        var (image, name, description) = await Resources.GetRuneInfoAsync(runeId);
                        return new RuneInfo
                        {
                            id = runeId, // 或 RuneId = runeId
                            RuneId = runeId,
                            Icon = image,
                            name = name, // 补上小写
                            Name = name,
                            longDesc = description,
                            Description = description,
                        };
                    }
                );
            return (await Task.WhenAll(runeTasks)).Where((r) => r != null).ToArray();
        }

        private async Task<Item[]> LoadItemsSimpleAsync(JObject participant)
        {
            IEnumerable<Task<Item>> itemTasks = Enumerable
                .Range(0, 6)
                .Select(
                    async delegate(int i)
                    {
                        int itemId = participant[$"item{i}"]?.Value<int>() ?? 0;
                        if (itemId <= 0)
                        {
                            return null;
                        }
                        var (image, name, desc) = await Resources.GetItemInfoAsync(itemId);
                        return new Item
                        {
                            Id = itemId,
                            Icon = image,
                            Name = name,
                            Description = desc,
                        };
                    }
                );
            return (await Task.WhenAll(itemTasks)).Where((item) => item != null).ToArray();
        }

        private async Task LoadTeamMembers(
            MatchInfo matchInfo,
            List<JObject> participants,
            string summonerId,
            string selfGameName,
            string selfTagLine
        )
        {
            List<PlayerInfo> blueTeam = new List<PlayerInfo>();
            List<PlayerInfo> redTeam = new List<PlayerInfo>();

            // The ten icons are looked up together rather than one after another; the results keep the roster order.
            var players = await Task.WhenAll(
                participants.Select(participant => CreatePlayerInfo(participant, summonerId, selfGameName, selfTagLine))
            );
            foreach (PlayerInfo player in players)
            {
                if (player != null)
                {
                    if (player.TeamId == 100)
                    {
                        blueTeam.Add(player);
                    }
                    else if (player.TeamId == 200)
                    {
                        redTeam.Add(player);
                    }
                }
            }

            matchInfo.BlueTeam = blueTeam.OrderBy((p) => p.FullName).ToList();
            matchInfo.RedTeam = redTeam.OrderBy((p) => p.FullName).ToList();
        }

        // 更新CreatePlayerInfo方法签名
        private async Task<PlayerInfo> CreatePlayerInfo(
            JObject participant,
            string summonerId,
            string selfGameName,
            string selfTagLine
        )
        {
            try
            {
                string fullName = GetDisplayNameFromParticipant(participant);
                int champId = participant["championId"]?.Value<int>() ?? 0;
                int teamId = participant["teamId"]?.Value<int>() ?? 100;
                long participantSummonerId = participant["summonerId"]?.Value<long>() ?? 0;

                var tuple = await Resources.GetChampionInfoAsync(champId);
                var (champIcon, _, _) = tuple;

                // 使用新的CheckIsSelf方法
                bool isSelf = CheckIsSelf(participant, summonerId, selfGameName, selfTagLine);

                return new PlayerInfo
                {
                    FullName = fullName,
                    Avatar = champIcon,
                    SummonerId = participantSummonerId,
                    TeamId = teamId,
                    IsSelf = isSelf,
                };
            }
            catch (Exception ex)
            {
                AppLog.Shared.Warn(LogCategory.Data, "创建玩家信息异常", ex);
                return null;
            }
        }

        private string GetDisplayNameFromParticipant(JObject p)
        {
            if (p == null)
            {
                return "Unknown";
            }
            string riotName = p["riotIdGameName"]?.ToString();
            string summonerName = p["summonerName"]?.ToString();
            if (!string.IsNullOrWhiteSpace(riotName))
            {
                return riotName;
            }
            if (!string.IsNullOrWhiteSpace(summonerName))
            {
                return summonerName;
            }
            return "Unknown";
        }

        private bool CheckIsSelf(JObject p, string summonerId, string gameName, string selfTagLine)
        {
            // 优先使用summonerId检查
            if (!string.IsNullOrEmpty(summonerId))
            {
                string participantSummonerId = p["summonerId"]?.ToString();
                if (!string.IsNullOrEmpty(participantSummonerId))
                {
                    return string.Equals(participantSummonerId, summonerId, StringComparison.OrdinalIgnoreCase);
                }
            }

            // 如果summonerId不可用，fallback到名称匹配
            string playerRiotName = p["riotIdGameName"]?.ToString();
            string playerSummoner = p["summonerName"]?.ToString();

            if (!string.IsNullOrEmpty(playerRiotName))
            {
                return string.Equals(playerRiotName, gameName, StringComparison.OrdinalIgnoreCase);
            }

            if (!string.IsNullOrEmpty(playerSummoner))
            {
                return string.Equals(playerSummoner, gameName, StringComparison.OrdinalIgnoreCase);
            }

            return false;
        }
    }
}

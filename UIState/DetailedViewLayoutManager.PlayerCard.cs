using League.Clients;
using League.Controls;
using League.Models;
using League.Services;
using Newtonsoft.Json.Linq;

namespace League.UIState
{
    public partial class DetailedViewLayoutManager
    {
        private PlayerHoverCard? _playerCard;
        private CancellationTokenSource? _cardMastery;
        private Control? _cardOwner;

        // The card replaces the avatar's plain tooltip; it shows while the pointer is on the avatar.
        private void AttachPlayerCard(PictureBox avatar, JObject player, string name, MatchInfo match)
        {
            _toolTip.SetToolTip(avatar, "");
            avatar.MouseEnter += (_, _) => ShowPlayerCard(avatar, player, name, match);
            avatar.MouseLeave += (_, _) => HidePlayerCard(avatar);
            avatar.Disposed += (_, _) => HidePlayerCard(avatar);
        }

        private void ShowPlayerCard(Control avatar, JObject player, string name, MatchInfo match)
        {
            int championId = player["championId"]?.Value<int>() ?? 0;
            int index = match.AllParticipants.IndexOf(player);
            double[]? estimates = AramMayhemScoreEstimator.Shared.Estimate(match);
            double? score = estimates != null && index >= 0 ? estimates[index] : null;
            var data = ScoreboardPlayerCard.From(player, match.AllParticipants, score, estimates?.Max());
            _cardMastery?.Cancel();
            _cardMastery?.Dispose();
            var cancellation = _cardMastery = new CancellationTokenSource();
            _cardOwner = avatar;
            _playerCard ??= new PlayerHoverCard();
            _playerCard.ShowFor(
                data,
                name,
                _championCache.TryGetValue(championId, out var icon) ? icon.Item1 : null,
                Cursor.Position
            );
            _ = ShowCardMasteryAsync(player["puuid"]?.ToString() ?? "", championId, cancellation.Token);
        }

        private void HidePlayerCard(Control avatar)
        {
            if (_cardOwner != avatar)
            {
                return;
            }

            _cardOwner = null;
            _cardMastery?.Cancel();
            _playerCard?.HideCard();
        }

        private async Task ShowCardMasteryAsync(string puuid, int championId, CancellationToken token)
        {
            if (puuid.Length == 0 || championId <= 0)
            {
                return;
            }

            try
            {
                var page = await ChampionMasteryService.Shared.GetAsync(puuid, token);
                if (token.IsCancellationRequested)
                {
                    return;
                }

                var mastery = page.ForChampion(championId);
                if (mastery.Available)
                {
                    _playerCard?.SetMastery(
                        mastery.Level is int level && mastery.Points is long points ? $"{level} 级 · {points:N0} 点"
                        : mastery.Points is long only ? $"{only:N0} 点"
                        : "无记录"
                    );
                }
            }
            catch (OperationCanceledException)
            {
                // The pointer left the avatar; the card shows the next player's figure or is hidden.
            }
            catch (Exception ex)
            {
                // The card keeps "--"; the reason is kept for diagnosis.
                AppLog.Shared.Warn(LogCategory.Data, "对局详情：读取英雄熟练度失败", ex);
            }
        }

        private void DisposePlayerCard()
        {
            _cardMastery?.Cancel();
            _cardMastery?.Dispose();
            _playerCard?.Dispose();
            _playerCard = null;
        }
    }
}

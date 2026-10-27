using League.Models;

namespace League.Infrastructure
{
    /// <summary>
    /// 战绩解析需要的游戏资源查询：名称、说明与图标。生产实现是 <see cref="ResourceLoading"/>，
    /// 测试可以换成不访问网络和客户端的替身。
    /// </summary>
    public interface IGameResources
    {
        Champion? GetChampionById(int champId);

        Task<Image?> GetChampionIconAsync(int champId);

        Task<(Image? image, string name, string description)> GetChampionInfoAsync(int champId);

        Task<(Image? image, string name, string description)> GetItemInfoAsync(int itemId);

        Task<(Image? image, string name, string description)> GetSpellInfoAsync(int spellId);

        Task<(Image? image, string name, string description)> GetRuneInfoAsync(int runeId);

        Task<(Image? image, string name, string description)> GetAugmentInfoAsync(int id);
    }
}

using League.Infrastructure;
using League.Models;

namespace League.Tests.Support;

/// <summary>
/// Answers every resource lookup with no image, a fixed champion name and spell and item names built from their ids, so a parser can run without
/// the main window's resources, a client or the network.
/// </summary>
public sealed class FakeGameResources : IGameResources
{
    private readonly string _championName;

    public FakeGameResources(string championName = "测试英雄") => _championName = championName;

    public Champion? GetChampionById(int champId) => null;

    public Task<Image?> GetChampionIconAsync(int champId) => Task.FromResult<Image?>(null);

    public Task<(Image? image, string name, string description)> GetChampionInfoAsync(int champId) =>
        Task.FromResult<(Image?, string, string)>((null, _championName, string.Empty));

    public Task<(Image? image, string name, string description)> GetItemInfoAsync(int itemId) =>
        Named("item-" + itemId);

    public Task<(Image? image, string name, string description)> GetSpellInfoAsync(int spellId) =>
        Named("spell-" + spellId);

    public Task<(Image? image, string name, string description)> GetRuneInfoAsync(int runeId) => Empty();

    public Task<(Image? image, string name, string description)> GetAugmentInfoAsync(int id) => Empty();

    private static Task<(Image? image, string name, string description)> Named(string name) =>
        Task.FromResult<(Image?, string, string)>((null, name, string.Empty));

    private static Task<(Image? image, string name, string description)> Empty() =>
        Task.FromResult<(Image?, string, string)>((null, string.Empty, string.Empty));
}

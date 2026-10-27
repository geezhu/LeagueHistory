using League.Models;

namespace League.Tests.Models;

public class RosterChampionLockTests
{
    private const int Neeko = 518;
    private const int Ahri = 103;

    [Fact]
    public void Apply_ChampionChangesMidGame_KeepsTheOneSeenFirst()
    {
        var gameLock = new RosterChampionLock();
        gameLock.Apply("game-1", RosterWith(Neeko), fromLiveGame: true);

        var later = gameLock.Apply("game-1", RosterWith(Ahri), fromLiveGame: true);

        Assert.Equal(Neeko, later.Players[0].ChampionId);
    }

    [Fact]
    public void Apply_ChampionChangesBackAndForth_NeverFlipsTheSlot()
    {
        var gameLock = new RosterChampionLock();
        int[] champions = new[] { Neeko, Ahri, Neeko, 99, Ahri };
        int[] seen = champions
            .Select(champion => gameLock.Apply("game-1", RosterWith(champion), true).Players[0].ChampionId)
            .ToArray();

        Assert.All(seen, champion => Assert.Equal(Neeko, champion));
    }

    [Fact]
    public void Apply_ChampionUnresolvedForAPoll_FillsItFromTheHeldOne()
    {
        var gameLock = new RosterChampionLock();
        gameLock.Apply("game-1", RosterWith(Neeko), fromLiveGame: true);

        var later = gameLock.Apply("game-1", RosterWith(0), fromLiveGame: true);

        Assert.Equal(Neeko, later.Players[0].ChampionId);
    }

    [Fact]
    public void Apply_NewMatch_ForgetsTheOldHolds()
    {
        var gameLock = new RosterChampionLock();
        gameLock.Apply("game-1", RosterWith(Neeko), fromLiveGame: true);

        var next = gameLock.Apply("game-2", RosterWith(Ahri), fromLiveGame: true);

        Assert.Equal(Ahri, next.Players[0].ChampionId);
    }

    [Fact]
    public void Apply_RosterNotFromTheLiveGame_HoldsNothing()
    {
        var gameLock = new RosterChampionLock();
        gameLock.Apply("game-1", RosterWith(Neeko), fromLiveGame: false);

        var later = gameLock.Apply("game-1", RosterWith(Ahri), fromLiveGame: true);

        Assert.Equal(Ahri, later.Players[0].ChampionId);
    }

    [Fact]
    public void Apply_TwoPlayers_HoldsEachSlotSeparately()
    {
        var gameLock = new RosterChampionLock();
        gameLock.Apply("game-1", Roster(Player("a", Neeko), Player("b", Ahri)), fromLiveGame: true);

        var later = gameLock.Apply("game-1", Roster(Player("a", Ahri), Player("b", Ahri)), fromLiveGame: true);

        Assert.Equal([Neeko, Ahri], later.Players.Select(p => p.ChampionId));
    }

    [Fact]
    public void Apply_NothingChanged_ReturnsTheSameRoster()
    {
        var gameLock = new RosterChampionLock();
        var roster = RosterWith(Neeko);
        gameLock.Apply("game-1", roster, fromLiveGame: true);

        var again = gameLock.Apply("game-1", roster, fromLiveGame: true);

        Assert.Same(roster, again);
    }

    private static LoadingRoster RosterWith(int champion) => Roster(Player("a", champion));

    private static LoadingRoster Roster(params LoadingPlayer[] players) => new("1", 450, "ARAM", players);

    private static LoadingPlayer Player(string key, int champion) => new(key, key, "", 0, champion, 200, false);
}

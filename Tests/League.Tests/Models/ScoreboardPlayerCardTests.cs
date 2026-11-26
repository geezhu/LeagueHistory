using League.Models;
using Newtonsoft.Json.Linq;

namespace League.Tests.Models;

/// <summary>
/// The card over a scoreboard avatar: a radar of the player against the rest of the game, and the table of raw
/// numbers beside it. Damage, damage taken and gold reach as far as the share of the game's best; kill
/// participation is already a share and reaches out by its own value.
/// </summary>
public class ScoreboardPlayerCardTests
{
    private static JObject Player(
        int team = 100,
        int kills = 0,
        int assists = 0,
        int damage = 0,
        int taken = 0,
        int gold = 0,
        double? participation = null
    )
    {
        var player = new JObject
        {
            ["teamId"] = team,
            ["kills"] = kills,
            ["assists"] = assists,
            ["totalDamageDealtToChampions"] = damage,
            ["totalDamageTaken"] = taken,
            ["goldEarned"] = gold,
        };
        if (participation is double share)
        {
            player["challenges"] = new JObject { ["killParticipation"] = share };
        }

        return player;
    }

    private static RadarAxis Axis(ScoreboardPlayerCard card, string label) => card.Axes.Single(a => a.Label == label);

    [Fact]
    public void From_WithAScore_HasFiveSpokesInTheOrderOfTheRadar()
    {
        var me = Player();

        var card = ScoreboardPlayerCard.From(me, [me], score: 8.8, bestScore: 9.5);

        Assert.Equal(["对英雄总伤害", "承伤", "评价", "金钱", "参团率"], card.Axes.Select(a => a.Label));
    }

    [Fact]
    public void From_WithoutAScore_HasFourSpokes()
    {
        var me = Player();

        var card = ScoreboardPlayerCard.From(me, [me]);

        Assert.Equal(["对英雄总伤害", "承伤", "金钱", "参团率"], card.Axes.Select(a => a.Label));
    }

    [Fact]
    public void From_Damage_ReachesTheShareOfTheGamesBest()
    {
        var me = Player(damage: 1000);
        var best = Player(team: 200, damage: 4000);

        var card = ScoreboardPlayerCard.From(me, [me, best]);

        Assert.Equal(0.25, Axis(card, "对英雄总伤害").Ratio, 3);
    }

    [Fact]
    public void From_TheBestInTheGame_ReachesTheEdge()
    {
        var me = Player(gold: 9000);
        var other = Player(team: 200, gold: 4500);

        var card = ScoreboardPlayerCard.From(me, [me, other]);

        Assert.Equal(1, Axis(card, "金钱").Ratio, 3);
    }

    [Fact]
    public void From_NobodyDealtAnyDamage_ReachesNothingInsteadOfDividingByZero()
    {
        var me = Player();

        var card = ScoreboardPlayerCard.From(me, [me]);

        Assert.Equal(0, Axis(card, "承伤").Ratio, 3);
    }

    [Theory]
    [InlineData(500, "500")]
    [InlineData(1300, "1.3k")]
    [InlineData(12_345, "12.3k")]
    public void From_DamageText_IsShortenedFromAThousand(int damage, string expected)
    {
        var me = Player(damage: damage);

        var card = ScoreboardPlayerCard.From(me, [me]);

        Assert.Equal(expected, Axis(card, "对英雄总伤害").Text);
    }

    [Fact]
    public void From_TheScore_ReachesItsShareOfTheBestScore()
    {
        var me = Player();

        var card = ScoreboardPlayerCard.From(me, [me], score: 5, bestScore: 10);

        Assert.Equal((0.5, "5.0"), (Axis(card, "评价").Ratio, Axis(card, "评价").Text));
    }

    [Fact]
    public void From_TheGamesOwnParticipation_IsUsedWhenItIsThere()
    {
        var me = Player(kills: 1, assists: 1, participation: 0.8);

        var card = ScoreboardPlayerCard.From(me, [me]);

        Assert.Equal((0.8, "80.0%"), (Axis(card, "参团率").Ratio, Axis(card, "参团率").Text));
    }

    [Fact]
    public void From_WithoutThatFigure_ParticipationIsKillsAndAssistsOverTheTeamsKills()
    {
        var me = Player(kills: 1, assists: 3);
        var mate = Player(kills: 4);
        var enemy = Player(team: 200, kills: 50);

        var card = ScoreboardPlayerCard.From(me, [me, mate, enemy]);

        Assert.Equal(0.8, Axis(card, "参团率").Ratio, 3);
    }

    [Fact]
    public void From_ATeamWithoutKills_HasNoParticipation()
    {
        var me = Player(assists: 2);

        var card = ScoreboardPlayerCard.From(me, [me]);

        Assert.Equal(0, Axis(card, "参团率").Ratio, 3);
    }

    [Fact]
    public void From_TheTable_ListsTheRawNumbersInOrder()
    {
        var me = Player(kills: 1, assists: 3);
        me["deaths"] = 1;
        me["totalMinionsKilled"] = 5;
        me["neutralMinionsKilled"] = 2;
        me["largestKillingSpree"] = 2;
        me["largestMultiKill"] = 1;
        me["turretKills"] = 1;
        me["inhibitorKills"] = 0;
        me["totalHeal"] = 139;
        me["physicalDamageDealtToChampions"] = 1330;
        me["magicDamageDealtToChampions"] = 0;

        var card = ScoreboardPlayerCard.From(me, [me]);

        Assert.Equal(
            [
                ("杀敌", "1"),
                ("死亡", "1"),
                ("助攻", "3"),
                ("补兵", "7"),
                ("最大连杀", "2"),
                ("最大多杀", "1"),
                ("推塔", "1"),
                ("兵营", "0"),
                ("总治疗", "139"),
                ("英雄物理伤害", "1,330"),
                ("英雄魔法伤害", "0"),
            ],
            card.Stats.Select(s => (s.Label, s.Text))
        );
    }

    [Fact]
    public void From_AMissingStat_ReadsAsZero()
    {
        var me = new JObject { ["teamId"] = 100 };

        var card = ScoreboardPlayerCard.From(me, [me]);

        Assert.All(card.Stats, stat => Assert.Equal("0", stat.Text));
    }

    [Fact]
    public void Vertex_TheFirstSpoke_PointsUp()
    {
        PointF point = RadarGeometry.Vertex(new PointF(0, 0), 10, 0, 5, 1);

        Assert.Equal((0f, -10f), (MathF.Round(point.X, 3), MathF.Round(point.Y, 3)));
    }

    [Fact]
    public void Vertex_ARatioOfZero_StaysAtTheCenter()
    {
        PointF point = RadarGeometry.Vertex(new PointF(7, 9), 10, 3, 5, 0);

        Assert.Equal((7f, 9f), (MathF.Round(point.X, 3), MathF.Round(point.Y, 3)));
    }

    [Fact]
    public void Vertex_TheSecondSpokeOfFour_PointsRight()
    {
        PointF point = RadarGeometry.Vertex(new PointF(100, 100), 50, 1, 4, 1);

        Assert.Equal((150f, 100f), (MathF.Round(point.X, 3), MathF.Round(point.Y, 3)));
    }

    [Fact]
    public void Vertex_ARatioAboveOne_StopsAtTheEdge()
    {
        PointF point = RadarGeometry.Vertex(new PointF(0, 0), 10, 1, 4, 3);

        Assert.Equal(10f, MathF.Round(point.X, 3));
    }
}

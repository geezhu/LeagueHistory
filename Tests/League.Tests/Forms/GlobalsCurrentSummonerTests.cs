using League.Tests.Support;
using static League.FormMain;

namespace League.Tests.Forms;

/// <summary>The current player's PUUID and name change together; each setter still works on its own.</summary>
[Collection(EnvironmentCollection.Name)]
public sealed class GlobalsCurrentSummonerTests : IDisposable
{
    private readonly string? _puuid = Globals.CurrentPuuid;
    private readonly string? _name = Globals.CurrentSummonerName;

    public void Dispose() => Globals.SetCurrentSummoner(_puuid, _name);

    [Fact]
    public void SetCurrentSummoner_ReplacesBothValues()
    {
        Globals.SetCurrentSummoner("old-puuid", "旧名字");

        Globals.SetCurrentSummoner("new-puuid", "新名字");

        Assert.Equal(("new-puuid", "新名字"), (Globals.CurrentPuuid, Globals.CurrentSummonerName));
    }

    [Fact]
    public void CurrentPuuid_SetAlone_KeepsTheName()
    {
        Globals.SetCurrentSummoner("old-puuid", "名字");

        Globals.CurrentPuuid = "other-puuid";

        Assert.Equal(("other-puuid", "名字"), (Globals.CurrentPuuid, Globals.CurrentSummonerName));
    }
}

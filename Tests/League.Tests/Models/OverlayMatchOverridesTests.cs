using League.Models;
using Xunit;

namespace League.Tests.Models;

public sealed class OverlayMatchOverridesTests
{
    [Fact]
    public void ToggleRespawnMark_ValidSlot_TogglesOnAndOff()
    {
        var overrides = new OverlayMatchOverrides();

        bool added = overrides.ToggleRespawnMark(5);
        bool removed = overrides.ToggleRespawnMark(5);

        Assert.True(added);
        Assert.False(removed);
        Assert.Empty(overrides.RespawnMarkedSlots);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(10)]
    public void ToggleRespawnMark_OutOfRangeSlot_IgnoresSlot(int slot)
    {
        var overrides = new OverlayMatchOverrides();

        bool result = overrides.ToggleRespawnMark(slot);

        Assert.False(result);
        Assert.Empty(overrides.RespawnMarkedSlots);
    }

    [Fact]
    public void ToggleAllySummonerTimer_SamePlayerAndSlot_StartsThenCancels()
    {
        var overrides = new OverlayMatchOverrides();

        bool started = overrides.ToggleAllySummonerTimer("ally-1", 0, 125.5);
        var active = overrides.GetAllySummonerTimers();
        bool cancelled = overrides.ToggleAllySummonerTimer("ally-1", 0, 130.0);

        Assert.True(started);
        Assert.Single(active);
        Assert.Equal("ally-1", active[0].Player);
        Assert.Equal(0, active[0].Slot);
        Assert.Equal(125.5, active[0].Time);
        Assert.False(cancelled);
        Assert.Empty(overrides.GetAllySummonerTimers());
    }

    [Fact]
    public void UpsertAugmentSelection_SamePlayerAndAugment_ReplacesExisting()
    {
        var overrides = new OverlayMatchOverrides();
        var first = new AugmentSelection("p1", TrackedAugment.TankEngine, new AugmentStackAnchor(120, 3));
        var updated = new AugmentSelection("p1", TrackedAugment.TankEngine, new AugmentStackAnchor(240, 7));

        overrides.UpsertAugmentSelection(first);
        overrides.UpsertAugmentSelection(updated);

        var items = overrides.GetAugmentSelections();
        Assert.Single(items);
        Assert.Equal(7, items[0].Anchor.Stacks);
        Assert.Equal(240, items[0].Anchor.Time);
    }

    [Fact]
    public void RemoveAugmentSelection_ExistingEntry_RemovesAndReturnsTrue()
    {
        var overrides = new OverlayMatchOverrides();
        overrides.UpsertAugmentSelection(
            new AugmentSelection("p1", TrackedAugment.TankEngine, new AugmentStackAnchor(60, 2))
        );

        bool removed = overrides.RemoveAugmentSelection("p1", TrackedAugment.TankEngine);

        Assert.True(removed);
        Assert.Empty(overrides.GetAugmentSelections());
    }

    [Fact]
    public void SetUltimateHaste_ClampsAndRemovesZero()
    {
        var overrides = new OverlayMatchOverrides();

        overrides.SetUltimateHaste("p1", 800);
        double clamped = overrides.GetUltimateHaste()["p1"];
        overrides.SetUltimateHaste("p1", 0);

        Assert.Equal(500, clamped);
        Assert.False(overrides.GetUltimateHaste().ContainsKey("p1"));
    }

    [Fact]
    public void Reset_WithPopulatedState_ClearsAllOverrides()
    {
        var overrides = new OverlayMatchOverrides();
        overrides.ToggleRespawnMark(2);
        overrides.ToggleAllySummonerTimer("p1", 1, 90);
        overrides.UpsertAugmentSelection(
            new AugmentSelection("p1", TrackedAugment.TankEngine, new AugmentStackAnchor(30, 1))
        );
        overrides.SetUltimateHaste("p1", 31);

        overrides.Reset();

        Assert.Empty(overrides.RespawnMarkedSlots);
        Assert.Empty(overrides.GetAllySummonerTimers());
        Assert.Empty(overrides.GetAugmentSelections());
        Assert.Empty(overrides.GetUltimateHaste());
    }
}

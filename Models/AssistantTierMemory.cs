namespace League.Models;

/// <summary>Remembers the tier chosen under each mode, so switching away and back finds it where it was left.</summary>
public sealed class AssistantTierMemory
{
    private readonly Dictionary<string, string> _tiers = new();

    /// <summary>Records <paramref name="currentTier"/> for the mode being left; returns the tier to show for the new one.</summary>
    public string SwitchMode(string fromMode, string currentTier, string toMode)
    {
        _tiers[fromMode] = currentTier;
        return _tiers.GetValueOrDefault(toMode, AssistantFilters.DefaultTier(toMode));
    }
}

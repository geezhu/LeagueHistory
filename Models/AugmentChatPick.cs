namespace League.Models;

/// <summary>A teammate the chat may name: the widget slot, the champion and its display name as the chat shows it.</summary>
public sealed record AugmentChatChampion(int Slot, int ChampionId, string Name);

/// <summary>An augment a teammate's chat line said they have, such as 「（镕铁少女）：回归基本功已可用」.</summary>
public sealed record AugmentChatPick(AugmentChatChampion Champion, AugmentNameMatch Augment);

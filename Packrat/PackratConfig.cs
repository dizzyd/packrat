using System.Collections.Generic;

namespace Packrat;

/// <summary>
/// Client-side configuration for Packrat mod
/// </summary>
public class PackratConfig
{
    /// <summary>
    /// The last-used sort mode in the storage browser
    /// </summary>
    public SortMode SortMode { get; set; } = SortMode.None;

    /// <summary>
    /// Container types to prefer when shift-clicking items into storage, highest priority
    /// first. Entries are block code tokens - "trunk", "chest", "labeledchest", "crate",
    /// "storagevessel", "barrel", "stationarybasket" - as reported by .packrat priority types.
    ///
    /// Types not listed here are neutral and rank below every listed type. Priority only
    /// orders otherwise-equivalent targets: merging into a container that already holds the
    /// item always beats claiming a new slot, whatever the order says.
    ///
    /// Empty means no preference, which is the default.
    /// </summary>
    public List<string> ContainerPriority { get; set; } = new();

    public const int MinOutdoorRange = 1;
    public const int MaxOutdoorRange = 30;

    /// <summary>
    /// How many blocks away containers are opened from when not in an enclosed room.
    /// Every block in reach is walked when the hotkey is pressed, hence the ceiling.
    /// </summary>
    public int OutdoorRange { get; set; } = 5;

    /// <summary>
    /// Whether quick stack takes items from the hotbar as well as from bags
    /// </summary>
    public bool QuickStackHotbar { get; set; } = true;

    /// <summary>
    /// Whether the settings of the compatibility mod Packrat's MoreInventorys support came
    /// from have been taken over. Once only, or they would undo what the player sets here.
    /// </summary>
    public bool PrmicompatSettingsImported { get; set; }
}

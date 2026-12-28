using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace Packrat;

/// <summary>
/// Support for InfantryMan's MoreInventorys: racks you mount chests on, cabinets, drawers,
/// closed crates and baskets, and the clothing rack.
///
/// Based on HeroSpoompls' "Packrat + MoreInventorys Compat" (prmicompat), folded into Packrat
/// with the author's permission.
///
/// None of these containers uses the vanilla open-inventory packet, so Packrat opens their
/// inventories directly, as it does for crates.
/// </summary>
public static class MoreInventorysCompat
{
    private const string Namespace = "MoreInventorys.src.BlockEntityFolder.";
    private const string ClothingRackName = Namespace + "BEClothingRack";

    private static readonly string[] _typeNames =
    {
        Namespace + "BERackVertical",
        Namespace + "BERackVertical1x2",
        Namespace + "BERackHorizontal",
        Namespace + "BERackHorizontal2x2",
        Namespace + "BERackHorizontalWood2x2",
        Namespace + "BERackHorizontalWood2x3",
        Namespace + "BERackStick",
        Namespace + "BERackStick1x2",
        Namespace + "BEDrawerTopped",
        Namespace + "BEOpenShelfDoorCabinet",
        Namespace + "BELargeOpenShelfDoorCabinet",
        Namespace + "BECrateClosed",
        Namespace + "BECrateClosedDouble",
        Namespace + "BEBasketClosed",
        ClothingRackName,
    };

    // The mod this replaces, and the id it went by before
    private static readonly string[] _replacedModIds = { "prmicompat", "packratmicompatv2" };

    private static readonly HashSet<Type> _types = new();
    private static Type _clothingRackType;

    // InventoryDynamic.MaxContainerBlockSlots: how many of a rack's leading slots hold the
    // mounted containers themselves. The mounted containers' contents follow.
    private static FieldInfo _mountSlotsField;

    /// <summary>
    /// Resolve the MoreInventorys container types and add them to Packrat's scan registry.
    /// </summary>
    public static void Register(ICoreAPI api, HashSet<Type> storageContainerTypes)
    {
        if (!api.ModLoader.IsModEnabled("moreinventorys")) return;

        // Ahead of the check for being registered already: these statics survive into the next
        // world, which may have prmicompat where the last one did not
        var replaced = InstalledReplacedMod(api);
        if (replaced != null)
        {
            storageContainerTypes.ExceptWith(_types);
            _types.Clear();
            // prmicompat leaves out a rack's mount slots itself; twice would hide what is stored
            _mountSlotsField = null;
            _clothingRackType = null;
            api.Logger.Warning("[PackRat] MoreInventorys support is now built in. It is off because " +
                               $"'Packrat + MoreInventorys Compat' ({replaced}) is still installed - remove that mod.");
            return;
        }

        if (_types.Count > 0) return;

        _mountSlotsField = AccessTools.TypeByName("MoreInventorys.src.InventoryFolder.InventoryDynamic")
            ?.GetField("MaxContainerBlockSlots");
        if (_mountSlotsField == null)
        {
            // Without it a rack's mounted containers would be shown as if they were its contents
            api.Logger.Warning("[PackRat] This version of MoreInventorys is not supported; its containers will not open in the browser");
            return;
        }

        foreach (var name in _typeNames)
        {
            var type = AccessTools.TypeByName(name);
            if (type == null)
            {
                api.Logger.Warning($"[PackRat] MoreInventorys has no {name}; it will not open in the browser");
                continue;
            }

            _types.Add(type);
            storageContainerTypes.Add(type);
            if (name == ClothingRackName) _clothingRackType = type;
        }

        api.Logger.Notification($"[PackRat] MoreInventorys: {_types.Count} container types supported");
    }

    private static string InstalledReplacedMod(ICoreAPI api) =>
        _replacedModIds.FirstOrDefault(api.ModLoader.IsModEnabled);

    /// <summary>
    /// Take over the outdoor range and hotbar choice made in prmicompat, the first time Packrat
    /// runs without it. Anything the player has already changed in Packrat stays as it is.
    /// </summary>
    /// <returns>Whether the import is done and the config needs saving, even if nothing was taken over.</returns>
    public static bool ImportSettings(ICoreClientAPI api, PackratConfig config)
    {
        if (config.PrmicompatSettingsImported || InstalledReplacedMod(api) != null) return false;

        bool changed = false;
        try
        {
            var theirs = api.LoadModConfig("prmicompat/settings.json");
            if (theirs == null) return false;

            var defaults = new PackratConfig();

            // 0 was its way of saying Packrat's own range
            int range = theirs["packratOutdoorRange"].AsInt();
            if (range > 0 && range != defaults.OutdoorRange && config.OutdoorRange == defaults.OutdoorRange)
            {
                config.OutdoorRange = range;
                changed = true;
            }

            bool hotbar = theirs["quickStackIncludeHotbar"].AsBool(defaults.QuickStackHotbar);
            if (hotbar != defaults.QuickStackHotbar && config.QuickStackHotbar == defaults.QuickStackHotbar)
            {
                config.QuickStackHotbar = hotbar;
                changed = true;
            }
        }
        catch (Exception e)
        {
            api.Logger.Warning($"[PackRat] Could not read the settings of 'Packrat + MoreInventorys Compat': {e.Message}");
            return false;
        }

        config.PrmicompatSettingsImported = true;
        if (changed) api.Logger.Notification("[PackRat] Took over the settings of 'Packrat + MoreInventorys Compat'");
        return true;
    }

    /// <summary>
    /// Close the windows MoreInventorys opens when one of its containers is right-clicked.
    /// Vanilla's windows close along with their inventory; these stay up. If the browser opened
    /// while one was showing, closing the browser would leave that window behind, unusable.
    /// </summary>
    /// <returns>Whether there were any.</returns>
    public static bool CloseOwnWindows(ICoreClientAPI api)
    {
        // A copy, since closing a window takes it out of OpenedGuis
        var windows = api.Gui.OpenedGuis.OfType<GuiDialogBlockEntity>()
            .Where(window => IsContainer(api.World.BlockAccessor.GetBlockEntity(window.BlockEntityPosition)))
            .ToList();

        foreach (var window in windows) window.TryClose();
        return windows.Count > 0;
    }

    public static bool IsContainer(BlockEntity be) => be != null && _types.Contains(be.GetType());

    /// <summary>
    /// The first slot of an inventory that is storage. Zero for everything but a rack.
    /// </summary>
    public static int FirstStorageSlot(InventoryBase inv) =>
        _mountSlotsField?.DeclaringType?.IsInstanceOfType(inv) == true
            ? (int)_mountSlotsField.GetValue(inv)
            : 0;

    /// <summary>
    /// What may go in which slot, or null for a container that does not care.
    /// </summary>
    public static System.Func<int, ItemStack, bool> PlacementRuleFor(BlockEntityContainer container) =>
        IsClothingRack(container) ? ClothingRackCanHold : null;

    private static bool IsClothingRack(BlockEntity be) =>
        _clothingRackType != null && be?.GetType() == _clothingRackType;

    /// <summary>
    /// The clothing rack enforces its layout when it is right-clicked, not in its inventory:
    /// slots 0-5 hang tops, 6-11 stand footwear, 12-17 hang bottoms.
    /// </summary>
    public static bool ClothingRackCanHold(int slotId, ItemStack stack)
    {
        var path = stack?.Item?.Code?.Path;
        if (path == null) return false;

        if (slotId is >= 6 and <= 11) return path.Contains("foot");
        if (!path.StartsWith("clothes") && !path.StartsWith("armor-body") && !path.StartsWith("armor-legs")) return false;

        return slotId < 6
            ? path.StartsWith("armor-body") || path.Contains("upperbody") || path.Contains("shoulder")
            : path.StartsWith("armor-legs") || path.Contains("lowerbody");
    }

    // The block entity behind each MoreInventorys inventory, which never changes hands. Only
    // hits are kept: any other container is looked up again on every suitability check.
    private static readonly ConditionalWeakTable<InventoryBase, BlockEntity> _owners = new();

    private static BlockEntity OwnerOf(InventoryBase inv)
    {
        if (_types.Count == 0 || inv.Pos == null) return null;
        if (_owners.TryGetValue(inv, out var known)) return known;

        var be = inv.Api?.World?.BlockAccessor?.GetBlockEntity(inv.Pos);
        if (!IsContainer(be)) return null;

        _owners.AddOrUpdate(inv, be);
        return be;
    }

    /// <summary>
    /// Put MoreInventorys' containers on the scale vanilla ones score on, which Packrat's
    /// ranking depends on: 1, plus 1 for a source in the player's inventory, plus 3 for a
    /// merge or 1 for a new slot.
    ///
    /// Left alone, a rack's base weight of 4 ranks its empty slots level with topping up a
    /// stack in a chest, and a closed crate's 0 ranks topping it up level with an empty slot
    /// in a chest.
    ///
    /// Also withholds clothing rack slots the item cannot go in.
    /// </summary>
    public static void AdjustSuitability(ItemSlot sourceSlot, InventoryBase inv, List<ItemSlot> skipSlots, ref WeightedSlot result)
    {
        var owner = OwnerOf(inv);
        if (owner == null) return;

        if (IsClothingRack(owner))
        {
            var fitting = FirstFittingClothingSlot(inv, sourceSlot, skipSlots);
            if (fitting == null)
            {
                result = new WeightedSlot();
                return;
            }
            result.slot = fitting;
        }

        if (inv is InventoryGeneric generic)
            result.weight += 1f - generic.BaseWeight + (sourceSlot.Inventory is InventoryBasePlayer ? 1f : 0f);
    }

    private static ItemSlot FirstFittingClothingSlot(InventoryBase inv, ItemSlot sourceSlot, List<ItemSlot> skipSlots)
    {
        for (int i = 0; i < inv.Count; i++)
        {
            if (skipSlots?.Contains(inv[i]) == true) continue;
            if (inv[i].Empty && ClothingRackCanHold(i, sourceSlot.Itemstack) && inv[i].CanTakeFrom(sourceSlot))
                return inv[i];
        }

        return null;
    }
}

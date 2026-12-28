using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace Packrat;

/// <summary>
/// Moves what a player is carrying into containers that already hold the same item. Runs on
/// the server; the moved slots reach the client through the normal inventory sync.
/// </summary>
public static class QuickStacker
{
    // Advanced Chests' sorting chest holds filter samples, not stock, and passes on what it is given
    private const string SortingChestInventory = "AdvancedChests.InventorySorting";

    /// <returns>How many items were moved</returns>
    public static int Run(IPlayer player, IEnumerable<BlockEntityContainer> containers, bool includeHotbar)
    {
        var targets = containers.Select(container => container.Inventory).Distinct()
            .Where(inv => inv.GetType().FullName != SortingChestInventory).ToList();
        return PlayerSlots(player, includeHotbar).Sum(slot => StackAway(player, slot, targets));
    }

    /// <summary>
    /// Bag contents, and the hotbar if asked for. Never the bags themselves, worn items or
    /// the off hand.
    /// </summary>
    private static List<ItemSlot> PlayerSlots(IPlayer player, bool includeHotbar)
    {
        var inventories = player.InventoryManager;
        var slots = new List<ItemSlot>();

        if (inventories.GetOwnInventory(GlobalConstants.backpackInvClassName) is { } bags)
            slots.AddRange(bags.Where(slot => slot is ItemSlotBagContent));

        if (includeHotbar && inventories.GetOwnInventory(GlobalConstants.hotBarInvClassName) is { } hotbar)
            slots.AddRange(hotbar.Where(slot => slot is not (ItemSlotOffhand or ItemSlotSkill)));

        return slots;
    }

    /// <summary>
    /// Empties one slot into the containers holding its item. Which of them, and which slot,
    /// is asked of GetBestSuitedSlot the way a shift-click does, so perish rates, container
    /// priority and each container's own restrictions apply here too.
    /// </summary>
    private static int StackAway(IPlayer player, ItemSlot source, IReadOnlyList<InventoryBase> targets)
    {
        if (source.Empty || source.Itemstack.Collectible.MaxStackSize <= 1) return 0;

        var world = player.Entity.World;
        var holders = targets.Where(inv => Holds(world, inv, source.Itemstack)).ToList();

        int moved = 0;
        var tried = new List<ItemSlot>();
        while (!source.Empty)
        {
            var op = new ItemStackMoveOperation(world, EnumMouseButton.Left, EnumModifierKey.SHIFT,
                EnumMergePriority.AutoMerge, source.StackSize) { ActingPlayer = player };

            ItemSlot best = null;
            float bestWeight = 0;
            foreach (var inv in holders)
            {
                var candidate = inv.GetBestSuitedSlot(source, op, tried);
                if (candidate.slot == null || (best != null && candidate.weight <= bestWeight)) continue;
                best = candidate.slot;
                bestWeight = candidate.weight;
            }

            // An inventory is free to ignore the slots it is told to skip (Advanced Chests has one
            // that does), and offering the same slot forever would hang the server
            if (best == null || tried.Contains(best)) break;

            tried.Add(best);
            moved += source.TryPutInto(best, ref op);
        }

        return moved;
    }

    // A chest mounted on a rack is part of the rack, not something the rack is storing
    private static bool Holds(IWorldAccessor world, InventoryBase inv, ItemStack stack) =>
        inv.Skip(MoreInventorysCompat.FirstStorageSlot(inv)).Any(slot => slot?.Itemstack != null &&
                        slot.Itemstack.Equals(world, stack, GlobalConstants.IgnoredStackAttributes));
}

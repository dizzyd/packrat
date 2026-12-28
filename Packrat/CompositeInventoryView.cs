using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace Packrat;

/// <summary>
/// A virtual inventory that wraps multiple real inventories and presents them as one.
/// When a slot is activated, it delegates to the real inventory so packets contain
/// the correct inventory ID for server synchronization.
/// </summary>
public class CompositeInventoryView : InventoryBase
{
    // Maps virtual slot index → (real inventory, real slot index)
    private readonly List<(InventoryBase inv, int slotId)> _slotMap = new();

    // Track which inventories we've added
    private readonly List<InventoryBase> _sourceInventories = new();

    // Track container boundaries: (startSlotIndex, slotCount) for each container
    private readonly List<(int startIndex, int count)> _containerBoundaries = new();

    // Track which inventories are crates (have special item type restrictions)
    private readonly HashSet<InventoryBase> _crateInventories = new();

    // Inventories that restrict what each slot may hold, checked before a click places anything
    private readonly Dictionary<InventoryBase, System.Func<int, ItemStack, bool>> _placementRules = new();

    // Dummy slot to return for out-of-bounds access (VS GUI expects non-null slots)
    private readonly DummySlot _emptySlot = new(null);

    public CompositeInventoryView(ICoreAPI api)
        : base("composite", "packrat-browser", api)
    {
    }

    /// <summary>
    /// Get the boundaries of each container's slots for rendering outlines
    /// </summary>
    public IReadOnlyList<(int startIndex, int count)> ContainerBoundaries => _containerBoundaries;

    /// <summary>
    /// Get the source inventories for subscribing to slot change events
    /// </summary>
    public IReadOnlyList<InventoryBase> SourceInventories => _sourceInventories;

    /// <summary>
    /// Add an inventory's slots to this composite view
    /// </summary>
    /// <param name="inv">The inventory to add</param>
    /// <param name="isCrate">If true, this inventory has crate-style item type restrictions</param>
    /// <param name="firstSlot">First slot to show, for inventories whose leading slots are not storage</param>
    /// <param name="canPlace">Given a slot of the inventory and a stack, whether the stack may go there</param>
    public void AddInventory(InventoryBase inv, bool isCrate = false, int firstSlot = 0,
        System.Func<int, ItemStack, bool> canPlace = null)
    {
        if (_sourceInventories.Contains(inv)) return;

        int startIndex = _slotMap.Count;
        _sourceInventories.Add(inv);
        if (isCrate)
        {
            _crateInventories.Add(inv);
        }
        if (canPlace != null)
        {
            _placementRules.Add(inv, canPlace);
        }
        for (int i = firstSlot; i < inv.Count; i++)
        {
            _slotMap.Add((inv, i));
        }
        _containerBoundaries.Add((startIndex, _slotMap.Count - startIndex));
    }

    /// <summary>
    /// Clear all inventories from the view
    /// </summary>
    public new void Clear()
    {
        _sourceInventories.Clear();
        _slotMap.Clear();
        _containerBoundaries.Clear();
        _crateInventories.Clear();
        _placementRules.Clear();
    }

    /// <summary>
    /// Check if a virtual slot is in a crate inventory
    /// </summary>
    public bool IsSlotInCrate(int virtualSlotId)
    {
        if (virtualSlotId < 0 || virtualSlotId >= _slotMap.Count) return false;
        var (inv, _) = _slotMap[virtualSlotId];
        return _crateInventories.Contains(inv);
    }

    /// <summary>
    /// Get the template item for a crate slot (what item type the crate holds).
    /// Returns null if the crate is empty or the slot isn't in a crate.
    /// </summary>
    public ItemStack GetCrateTemplateItem(int virtualSlotId)
    {
        if (virtualSlotId < 0 || virtualSlotId >= _slotMap.Count) return null;
        var (inv, _) = _slotMap[virtualSlotId];

        if (!_crateInventories.Contains(inv)) return null;

        // Find the first non-empty slot in this crate to determine the item type
        for (int i = 0; i < inv.Count; i++)
        {
            var stack = inv[i]?.Itemstack;
            if (stack != null)
            {
                return stack;
            }
        }

        return null;
    }

    /// <summary>
    /// Map a virtual slot ID to the real inventory and slot
    /// </summary>
    public (InventoryBase inv, int slotId) MapSlot(int virtualSlotId)
    {
        if (virtualSlotId < 0 || virtualSlotId >= _slotMap.Count)
            return (null, -1);
        return _slotMap[virtualSlotId];
    }

    public override int Count => _slotMap.Count;

    public override ItemSlot this[int slotId]
    {
        get
        {
            if (slotId < 0 || slotId >= _slotMap.Count)
                return _emptySlot; // Return empty slot instead of null (VS GUI expects non-null)
            var (inv, realSlot) = _slotMap[slotId];
            // A rack loses slots when someone unmounts a container from it
            return realSlot < inv.Count ? inv[realSlot] : _emptySlot;
        }
        set
        {
            // Read-only view - slots belong to real inventories
        }
    }

    /// <summary>
    /// Check if an item can be placed into a crate inventory based on what's already in it
    /// Crates only allow one item type - all slots must contain the same item or be empty
    /// </summary>
    private bool CanPlaceInCrate(InventoryBase crateInv, ItemStack itemToPlace)
    {
        if (itemToPlace == null) return true;

        // Find what item type is already in the crate (if any)
        for (int i = 0; i < crateInv.Count; i++)
        {
            var existingStack = crateInv[i]?.Itemstack;
            if (existingStack != null)
            {
                // Crate has items - check if the new item matches
                // Compare by item/block code (same type of item)
                return existingStack.Collectible?.Code?.Equals(itemToPlace.Collectible?.Code) == true;
            }
        }

        // Crate is empty - any item is allowed
        return true;
    }

    /// <summary>
    /// KEY METHOD: Delegate to the real inventory so the packet has the correct InventoryID
    /// </summary>
    public override object ActivateSlot(int slotId, ItemSlot sourceSlot, ref ItemStackMoveOperation op)
    {
        if (slotId < 0 || slotId >= _slotMap.Count) return null;

        var (realInv, realSlotId) = _slotMap[slotId];
        if (realSlotId >= realInv.Count) return null;

        // Check crate restrictions before allowing placement
        if (_crateInventories.Contains(realInv) && sourceSlot?.Itemstack != null)
        {
            if (!CanPlaceInCrate(realInv, sourceSlot.Itemstack))
            {
                return null;  // Block the operation - item type doesn't match crate contents
            }
        }

        // A shift-click only ever takes out of the slot, whatever is on the cursor
        if (!op.ShiftDown && sourceSlot?.Itemstack != null &&
            _placementRules.TryGetValue(realInv, out var canPlace) &&
            !canPlace(realSlotId, sourceSlot.Itemstack))
        {
            return null;
        }

        return realInv.ActivateSlot(realSlotId, sourceSlot, ref op);
    }

    // We don't persist anything - this is a transient view
    public override void FromTreeAttributes(ITreeAttribute tree) { }
    public override void ToTreeAttributes(ITreeAttribute tree) { }
}

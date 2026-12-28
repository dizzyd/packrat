using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using VsTestkit.Testing;
using static VsTestkit.Testing.Vs;

namespace Packrat.Tests
{
    /// <summary>
    /// Opens the storage browser and works it the way a player does. Needs a client.
    /// </summary>
    static class BrowserDriver
    {
        const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

        public static async Task<GuiDialogStorageBrowser> Open(SortMode sort = SortMode.None)
        {
            await Input.Hotkey(PackratModSystem.ModId + ".openall");
            var dialog = await Gui.WaitFor<GuiDialogStorageBrowser>();

            await OnClient();
            View(dialog).SortMode = sort;
            await OnServer();
            await Frames.Wait(3);
            return dialog;
        }

        public static async Task Close()
        {
            await Input.Hotkey(PackratModSystem.ModId + ".openall");
            await Ticks(10);
        }

        public static SortedInventoryView View(GuiDialogStorageBrowser dialog) =>
            (SortedInventoryView)typeof(GuiDialogStorageBrowser).GetField("_sortedInventory", Private).GetValue(dialog);

        /// <summary>A real click on a slot of the grid.</summary>
        public static async Task Click(GuiDialogStorageBrowser dialog, int slot, bool shift = false)
        {
            await OnClient();
            dialog.SingleComposer.GetSlotGrid("slotgrid").SlotClick(Capi, slot, EnumMouseButton.Left, shift, false, false);
            await OnServer();
            await Ticks(10);
        }

        public static async Task QuickStack(GuiDialogStorageBrowser dialog)
        {
            await OnClient();
            Assert.NotNull(dialog.SingleComposer.GetElement("quickstack"), "the quick stack button");
            typeof(GuiDialogStorageBrowser).GetMethod("OnQuickStackClicked", Private).Invoke(dialog, null);
            await OnServer();
            await Ticks(15);
        }

        /// <summary>Assert that what the grid draws is what a click on it would act on.</summary>
        public static async Task AssertGridMatchesView(GuiDialogStorageBrowser dialog)
        {
            await Frames.Wait(3);
            await OnClient();
            string mismatch = GridMismatch(dialog);
            await OnServer();
            Assert.Equal("", mismatch, "grid against view");
        }

        /// <summary>How the grid differs from the view, or an empty string. Call on the client.</summary>
        public static string GridMismatch(GuiDialogStorageBrowser dialog)
        {
            var view = View(dialog);
            var drawn = dialog.SingleComposer.GetSlotGrid("slotgrid").renderedSlots.Values.ToList();
            if (drawn.Count != view.Count) return $"{drawn.Count} slots drawn of {view.Count}";

            int stale = Enumerable.Range(0, view.Count).Count(i => !ReferenceEquals(view[i], drawn[i]));
            return stale == 0 ? "" : $"{stale} slots drawn that are not the ones a click would reach";
        }

        /// <summary>Empty the player's hotbar and put stacks in it, one per slot.</summary>
        public static async Task Carry(params ItemStack[] stacks)
        {
            var hotbar = Hotbar;
            for (int i = 0; i < 10; i++)
            {
                hotbar[i].Itemstack = i < stacks.Length ? stacks[i] : null;
                hotbar[i].MarkDirty();
            }
            await Ticks(10);
        }

        public static IInventory Hotbar => Player.Me.InventoryManager.GetOwnInventory("hotbar");

        public static InventoryBase Inventory(BlockPos pos) =>
            (InventoryBase)World.BE<BlockEntityContainer>(pos).Inventory;

        public static int CountOf(IEnumerable<ItemSlot> slots, string code) =>
            slots.Where(s => s.Itemstack?.Collectible.Code.ToString() == code).Sum(s => s.StackSize);

        public static async Task Fill(BlockPos pos, int slot, string code, int quantity)
        {
            var inv = Inventory(pos);
            inv[slot].Itemstack = World.Stack(code, quantity);
            inv[slot].MarkDirty();
            World.BE<BlockEntityContainer>(pos).MarkDirty(true);
            await Ticks(4);
        }
    }
}

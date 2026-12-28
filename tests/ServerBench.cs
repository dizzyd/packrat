using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Packrat.Tests
{
    /// <summary>
    /// The server's half of <see cref="PackratModRoundTrips"/>: put one container in front of
    /// the player with something in it, and report what the server holds.
    ///
    /// Kept to one file, strings in and a string out, because with --multiplayer the server is
    /// another process, which compiles this file for itself.
    /// </summary>
    public static class ServerBench
    {
        const string Platform = "game:rock-granite";
        const string Chest = "game:chest-north";
        const int Height = 180;

        static BlockPos stand;
        static BlockPos box;
        static BlockPos[] stocked;
        static string item;

        public static string Do(ICoreServerAPI sapi, string verb, string[] args)
        {
            var player = (IServerPlayer)sapi.World.AllOnlinePlayers[0];
            switch (verb)
            {
                case "place": return Place(sapi, player, args[0]);
                case "carve": return Carve(sapi);
                case "link":  return Link(sapi, player);
                case "linkcoffin": return LinkCoffin(sapi, player);
                case "state": return State(sapi, player);
                case "where": return Where(sapi, player);
                case "clear": Clear(sapi, player, EnumGameMode.Creative); return "ok";
                default: throw new ArgumentException(verb);
            }
        }

        /// <summary>Returns the slots that should be on show and where the item is among them, and the item.</summary>
        static string Place(ICoreServerAPI sapi, IServerPlayer player, string code)
        {
            Clear(sapi, player, EnumGameMode.Survival);
            Set(sapi, code, box);
            stocked = new[] { box };
            var be = Container(sapi, box);
            // A coffin has no slots until someone dies
            AccessTools.Method(be.Inventory.GetType(), "SetEmptySlots")?.Invoke(be.Inventory, new object[] { 4 });
            int mounts = Mounts(be.Inventory);
            if (mounts > 0) Mount(sapi, player, be);

            var clothes = be.GetType().Name == "BEClothingRack";
            item = clothes
                ? sapi.World.Items.First(i => i.Code?.Path.StartsWith("clothes-upperbody-") == true).Code.ToString()
                : "game:flint";
            // A sorting chest's sample slots hold one each
            Stock(sapi, be, mounts, clothes || code.Contains("sortingchest") ? 1 : 4);
            return $"{be.Inventory.Count - mounts}|{item}|{be.Inventory.PutLocked}|{be.GetType().FullName}";
        }

        static void Stock(ICoreServerAPI sapi, BlockEntityContainer be, int slot, int quantity)
        {
            if (be.Inventory.Count <= slot) throw new Exception($"{be.Block.Code} has {be.Inventory.Count} slots, no slot {slot} to stock");
            be.Inventory[slot].Itemstack = Stack(sapi, item, quantity);
            be.Inventory[slot].MarkDirty();
            be.MarkDirty(true);
        }

        /// <summary>
        /// A QP's Storage Controller in place of the container, linked to a chest beside it and
        /// to one well out of Packrat's own range. The item is in the far one.
        /// </summary>
        static string Link(ICoreServerAPI sapi, IServerPlayer player)
        {
            Clear(sapi, player, EnumGameMode.Survival);
            var near = box.EastCopy();
            var far = box.SouthCopy(9);
            Set(sapi, Chest, near);
            Set(sapi, Chest, far);
            var controller = Controller(sapi, near, far);

            item = "game:flint";
            stocked = new[] { near, far };
            Stock(sapi, Container(sapi, far), 0, 4);
            return $"{Container(sapi, near).Inventory.Count + Container(sapi, far).Inventory.Count}|{item}|False|{controller.GetType().FullName}";
        }

        /// <summary>A controller linked to nothing but a coffin, which has no slots yet.</summary>
        static string LinkCoffin(ICoreServerAPI sapi, IServerPlayer player)
        {
            Clear(sapi, player, EnumGameMode.Survival);
            var coffin = box.SouthCopy(9);
            Set(sapi, sapi.World.Blocks.First(b => b.Code?.Domain == "advancedchests" && b.FirstCodePart() == "coffin").Code.ToString(), coffin);
            Controller(sapi, coffin);

            stocked = new[] { coffin };
            int slots = Container(sapi, coffin).Inventory.Count;
            return slots == 0 ? "ok" : throw new Exception($"an unused coffin has {slots} slots");
        }

        static BlockEntityContainer Controller(ICoreServerAPI sapi, params BlockPos[] linked)
        {
            Set(sapi, "storagecontroller:storagecontrolleriron-north", box);
            var controller = Container(sapi, box);
            AccessTools.Method(controller.GetType(), "SetContainers")
                .Invoke(controller, new object[] { linked.ToList() });
            controller.MarkDirty(true);
            return controller;
        }

        /// <summary>Chisel it Everywhere: a slab over the container, through the mod's own API.</summary>
        static string Carve(ICoreServerAPI sapi)
        {
            var system = sapi.ModLoader.GetModSystem("ChiselEverywhere.ChiselEverywhereModSystem");
            var type = system.GetType().Assembly.GetType("ChiselEverywhere.ChiselOverlay");
            var overlay = Activator.CreateInstance(type);
            type.GetField("Cuboids").SetValue(overlay, new[] { BlockEntityMicroBlock.ToUint(0, 0, 0, 16, 2, 16, 0) });
            type.GetField("MaterialCodes").SetValue(overlay, new[] { Platform });
            system.GetType().GetMethod("SetOverlay").Invoke(system, new object[] { box, overlay });
            return "ok";
        }

        /// <summary>item in the container | item on the player | is the container open | mounted containers</summary>
        static string State(ICoreServerAPI sapi, IServerPlayer player)
        {
            var invs = stocked.Select(pos => Container(sapi, pos).Inventory).ToList();
            int held = new[] { "hotbar", "backpack" }
                .Sum(name => Count(player.InventoryManager.GetOwnInventory(name), 0));
            return $"{invs.Sum(inv => Count(inv, Mounts(inv)))}|{held}|{invs.Exists(inv => inv.HasOpened(player))}|" +
                   invs.Sum(inv => inv.Take(Mounts(inv)).Count(s => !s.Empty));
        }

        /// <summary>Everywhere the item is, for when it is not where it should be.</summary>
        static string Where(ICoreServerAPI sapi, IServerPlayer player) => string.Join(", ",
            player.InventoryManager.Inventories.Values.Where(inv => inv.ClassName != "creative")
                .Concat(stocked.Select(pos => (IInventory)Container(sapi, pos).Inventory)).Distinct()
                .Select(inv => (inv.InventoryID, count: Count(inv, 0))).Where(i => i.count > 0).Select(i => $"{i.count} in {i.InventoryID}")
                .Concat(sapi.World.GetEntitiesAround(stand.ToVec3d(), 20, 20, e => e is EntityItem)
                    .Select(e => $"{((EntityItem)e).Itemstack?.StackSize} on the ground")));

        static int Count(IInventory inv, int from) =>
            inv.Skip(from).Where(s => s.Itemstack?.Collectible.Code.ToString() == item).Sum(s => s.StackSize);

        /// <summary>
        /// Swept clean, on a platform in the sky over wherever the player is: the chunks are
        /// loaded there, and nothing else is in range.
        ///
        /// The tests play in survival: in creative, a shift-click with nowhere to go deletes
        /// the item, and a refusal looks like a loss.
        /// </summary>
        static void Clear(ICoreServerAPI sapi, IServerPlayer player, EnumGameMode mode)
        {
            if (player.WorldData.CurrentGameMode != mode)
            {
                player.WorldData.CurrentGameMode = mode;
                player.WorldData.FreeMove = false;
                player.BroadcastPlayerData();
            }

            if (stand == null || player.Entity.Pos.AsBlockPos.DistanceTo(stand) > 20)
            {
                stand = player.Entity.Pos.AsBlockPos;
                stand.Y = Height;
                box = stand.SouthCopy(3);
            }

            int stone = sapi.World.GetBlock(new AssetLocation(Platform)).Id;
            for (int x = -4; x <= 4; x++)
                for (int z = -4; z <= 14; z++)
                    for (int y = -1; y <= 4; y++)
                        sapi.World.BlockAccessor.SetBlock(y < 0 ? stone : 0, stand.AddCopy(x, y, z));

            foreach (var name in new[] { "hotbar", "backpack" })
                foreach (var slot in player.InventoryManager.GetOwnInventory(name))
                {
                    if (slot.Empty) continue;
                    slot.Itemstack = null;
                    slot.MarkDirty();
                }

            foreach (var drop in sapi.World.GetEntitiesAround(stand.ToVec3d(), 20, 20, e => e is EntityItem)) drop.Die();
            player.Entity.TeleportTo(stand.ToVec3d().Add(0.5, 0, 0.5));
        }

        static void Set(ICoreServerAPI sapi, string code, BlockPos pos)
        {
            var block = sapi.World.GetBlock(new AssetLocation(code)) ?? throw new Exception("no block " + code);
            sapi.World.BlockAccessor.SetBlock(block.Id, pos);
        }

        static BlockEntityContainer Container(ICoreServerAPI sapi, BlockPos pos) =>
            sapi.World.BlockAccessor.GetBlockEntity(pos) as BlockEntityContainer
            ?? throw new Exception($"no container at {pos}, but {sapi.World.BlockAccessor.GetBlock(pos).Code}");

        static ItemStack Stack(ICoreServerAPI sapi, string code, int quantity)
        {
            var loc = new AssetLocation(code);
            var found = sapi.World.GetItem(loc);
            return found != null ? new ItemStack(found, quantity) : new ItemStack(sapi.World.GetBlock(loc), quantity);
        }

        // ---------- MoreInventorys racks ----------

        // Read here rather than asked of Packrat, whose answer is under test
        static int Mounts(InventoryBase inv) =>
            (int?)inv.GetType().GetField("MaxContainerBlockSlots")?.GetValue(inv) ?? 0;

        /// <summary>Hang a container on a rack the way a right-click does: a chest, or a basket on a stick rack.</summary>
        static void Mount(ICoreServerAPI sapi, IServerPlayer player, BlockEntityContainer rack)
        {
            int bare = rack.Inventory.Count;
            var hand = player.InventoryManager.GetOwnInventory("hotbar")[0];
            player.InventoryManager.ActiveHotbarSlotNumber = 0;

            foreach (var code in new[] { Chest, "moreinventorys:mibasketclosed-north" })
            {
                hand.Itemstack = Stack(sapi, code, 1);
                hand.Itemstack.Attributes.SetString("type", "normal-generic");
                AccessTools.Method(rack.GetType(), "OnBlockInteract").Invoke(rack, new object[]
                {
                    player, new BlockSelection(box, BlockFacing.UP, rack.Block) { SelectionBoxIndex = 0 }
                });
                // Refusing an item opens the rack's own window
                player.InventoryManager.CloseInventory(rack.Inventory);
                hand.Itemstack = null;
                hand.MarkDirty();
                if (rack.Inventory.Count > bare) return;
            }

            throw new Exception($"{rack.Block.Code} took neither a chest nor a basket");
        }
    }
}

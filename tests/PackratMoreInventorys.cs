using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using VsTestkit.Testing;
using static VsTestkit.Testing.Vs;

namespace Packrat.Tests
{
    /// <summary>
    /// MoreInventorys, against the real mod. Everything Packrat knows about it is a type or
    /// field name in a string. Skipped without the mod loaded.
    /// </summary>
    public class PackratMoreInventorys
    {
        const string Rack    = "moreinventorys:rackvertical-oak-north";
        const string Crate   = "moreinventorys:micrateclosed-oak-north";
        const string Drawer  = "moreinventorys:drawertopped-oak-north";
        const string Clothes = "moreinventorys:clothingrack-iron-north";
        const string Chest   = "game:chest-north";
        const string Stick   = "game:stick";

        const int RackMounts = 3;

        static BlockPos Stand => P(8, 1, 8);
        static BlockPos A     => P(7, 1, 10);
        static BlockPos B     => P(9, 1, 10);

        [VsTest]
        public async Task EveryContainerTypeResolvesAndIsScanned()
        {
            Require();

            var names = (string[])AccessTools.Field(typeof(MoreInventorysCompat), "_typeNames").GetValue(null);
            var registry = (HashSet<Type>)AccessTools.Field(typeof(PackratModSystem), "_storageContainerTypes").GetValue(null);
            foreach (var name in names)
            {
                var type = AccessTools.TypeByName(name);
                Assert.NotNull(type, name);
                Assert.True(registry.Contains(type), $"{name} is in the scan registry");
            }

            Assert.Equal(15, names.Length, "container types");
            await Task.CompletedTask;
        }

        [VsTest]
        public async Task ToppingUpAStackBeatsAnEmptySlotWhicheverModOwnsTheContainer()
        {
            Require();

            World.SetBlock(Chest, A);
            World.SetBlock(Crate, B);
            await Ticks(4);

            // A closed crate's own base weight is 0, which put topping it up level with an
            // empty slot in a chest
            await BrowserDriver.Fill(B, 0, Stick, 8);
            Assert.Greater(Weight(B), Weight(A) + 1f, "a crate holding sticks over an empty chest");

            BrowserDriver.Inventory(B)[0].Itemstack = null;
            await BrowserDriver.Fill(A, 0, Stick, 8);
            Assert.Greater(Weight(A), Weight(B) + 1f, "a chest holding sticks over an empty crate");
        }

        [VsTest]
        public async Task ClothingRackSlotsTakeOnlyWhatHangsThere()
        {
            Require();

            World.SetBlock(Clothes, A);
            await Ticks(4);
            var inv = BrowserDriver.Inventory(A);

            Assert.Null(Best(inv, World.Stack(Stick, 1)).slot, "a stick has no place on a clothing rack");

            var shirt = Sapi.World.Items.First(i => i.Code?.Path.StartsWith("clothes-upperbody-") == true);
            var boots = Sapi.World.Items.First(i => i.Code?.Path.StartsWith("clothes-foot-") == true);
            Assert.Equal(0, inv.GetSlotId(Best(inv, new ItemStack(shirt)).slot), "the first slot for tops");
            Assert.Equal(6, inv.GetSlotId(Best(inv, new ItemStack(boots)).slot), "the first slot for footwear");
            Assert.Equal(1, inv.GetSlotId(Best(inv, new ItemStack(shirt), inv[0]).slot), "the next one, told to skip the first");
        }

        [VsTest]
        public async Task ItStandsDownForPrmicompatEvenAfterAWorldWithoutIt()
        {
            Require();
            var registry = (HashSet<Type>)AccessTools.Field(typeof(PackratModSystem), "_storageContainerTypes").GetValue(null);
            var rack = AccessTools.TypeByName("MoreInventorys.src.BlockEntityFolder.BERackVertical");
            Assert.True(registry.Contains(rack), "registered by this world");
            World.SetBlock(Rack, A);
            await Ticks(4);
            Assert.Equal(RackMounts, MoreInventorysCompat.FirstStorageSlot(BrowserDriver.Inventory(A)), "mount slots left out");
            // packratmicompatv2 is what prmicompat was called before
            foreach (var id in new[] { "prmicompat", "packratmicompatv2" })
            {
                try
                {
                    MoreInventorysCompat.Register(OnlyInstalled.Api<ICoreAPI>("moreinventorys", id), registry);
                    Assert.False(registry.Contains(rack), $"still registered beside {id}");
                    Assert.Equal(0, MoreInventorysCompat.FirstStorageSlot(BrowserDriver.Inventory(A)), $"slots left out beside {id}");
                }
                finally
                {
                    MoreInventorysCompat.Register(Sapi, registry);
                }
                Assert.True(registry.Contains(rack), $"registered again without {id}");
            }
        }

        [VsTest(TimeoutMs = 120000), RequiresClient]
        public async Task ARackBesidePrmicompatKeepsItsSlotsAfterAModSwitch()
        {
            if (!Sapi.ModLoader.IsModEnabled("prmicompat")) Skip("prmicompat is not loaded");
            await PlaceRackWithChest();
            await BrowserDriver.Carry();
            await BrowserDriver.Fill(A, RackMounts, Stick, 60);

            // A world without prmicompat, then this one. prmicompat adds its types after
            // Packrat has stood down, so they are put back here.
            var registry = (HashSet<Type>)AccessTools.Field(typeof(PackratModSystem), "_storageContainerTypes").GetValue(null);
            var theirs = registry.ToList();
            MoreInventorysCompat.Register(OnlyInstalled.Api<ICoreAPI>("moreinventorys"), registry);
            MoreInventorysCompat.Register(Sapi, registry);
            registry.UnionWith(theirs);

            var browser = await BrowserDriver.Open();
            await OnClient();
            var view = BrowserDriver.View(browser);
            int shown = view.Count, sticks = BrowserDriver.CountOf(view, Stick);
            await OnServer();
            await BrowserDriver.Close();
            Assert.Equal(BrowserDriver.Inventory(A).Count - RackMounts, shown, "slots shown");
            Assert.Equal(60, sticks, "sticks shown");
        }

        [VsTest, RequiresClient]
        public async Task PrmicompatsSettingsAreTakenOverOnce()
        {
            if (Sapi.ModLoader.IsModEnabled("prmicompat")) Skip("prmicompat is still installed");
            await OnClient();
            var file = Path.Combine(GamePaths.ModConfig, "prmicompat", "settings.json");
            string before = File.Exists(file) ? File.ReadAllText(file) : null;
            try
            {
                if (before != null) File.Delete(file);
                var config = new PackratConfig();
                Assert.False(MoreInventorysCompat.ImportSettings(Capi, config), "nothing to take over");
                Assert.Equal(5, config.OutdoorRange, "range of a player who never had it");

                Directory.CreateDirectory(Path.GetDirectoryName(file));
                const string saved = "{ \"quickStackIncludeHotbar\": false, \"packratOutdoorRange\": 12 }";
                File.WriteAllText(file, saved);
                var both = OnlyInstalled.Api<ICoreClientAPI>("prmicompat");
                Assert.False(MoreInventorysCompat.ImportSettings(both, config), "not while it is still installed");

                Assert.True(MoreInventorysCompat.ImportSettings(Capi, config), "taken over");
                Assert.Equal(12, config.OutdoorRange, "range");
                Assert.False(config.QuickStackHotbar, "hotbar");

                config.OutdoorRange = 5;
                config.QuickStackHotbar = true;
                Assert.False(MoreInventorysCompat.ImportSettings(Capi, config), "a second time");
                Assert.Equal(5, config.OutdoorRange, "range the player went back to");

                var chosen = new PackratConfig { OutdoorRange = 8 };
                MoreInventorysCompat.ImportSettings(Capi, chosen);
                Assert.Equal(8, chosen.OutdoorRange, "range already set in Packrat");

                File.WriteAllText(file, "{ \"packratOutdoorRange\": 0 }");
                var zero = new PackratConfig();
                MoreInventorysCompat.ImportSettings(Capi, zero);
                Assert.Equal(5, zero.OutdoorRange, "0 meant Packrat's own range");
                Assert.True(zero.QuickStackHotbar, "a setting the file lacks");

                File.WriteAllText(file, "{ not json");
                Assert.False(MoreInventorysCompat.ImportSettings(Capi, new PackratConfig()), "a broken file");
            }
            finally
            {
                Restore(file, before);
                await OnServer();
            }
        }

        [VsTest, RequiresClient]
        public async Task TakenOverSettingsAreClampedAndSavedOnLoad()
        {
            if (Sapi.ModLoader.IsModEnabled("prmicompat")) Skip("prmicompat is still installed");
            await OnClient();
            var theirs = Path.Combine(GamePaths.ModConfig, "prmicompat", "settings.json");
            var ours = Path.Combine(GamePaths.ModConfig, PackratModSystem.ModId + "-client.json");
            string theirsBefore = File.Exists(theirs) ? File.ReadAllText(theirs) : null;
            string oursBefore = File.Exists(ours) ? File.ReadAllText(ours) : null;
            var config = AccessTools.Field(typeof(PackratModSystem), "_config");
            var configBefore = config.GetValue(null);
            try
            {
                if (oursBefore != null) File.Delete(ours);
                Directory.CreateDirectory(Path.GetDirectoryName(theirs));
                File.WriteAllText(theirs, "{ \"quickStackIncludeHotbar\": false, \"packratOutdoorRange\": 99 }");
                AccessTools.Method(typeof(PackratModSystem), "LoadConfig").Invoke(null, new object[] { Capi });

                Assert.True(File.Exists(ours), "Packrat's settings were written");
                var saved = Capi.LoadModConfig<PackratConfig>(PackratModSystem.ModId + "-client.json");
                Assert.Equal(PackratConfig.MaxOutdoorRange, saved.OutdoorRange, "saved range");
                Assert.False(saved.QuickStackHotbar, "saved hotbar");
                Assert.True(saved.PrmicompatSettingsImported, "saved as done");
            }
            finally
            {
                config.SetValue(null, configBefore);
                Restore(theirs, theirsBefore);
                Restore(ours, oursBefore);
                await OnServer();
            }
        }

        [VsTest(TimeoutMs = 120000), RequiresClient]
        public async Task TheHotkeyClosesACratesOwnWindowBeforeItOpensTheBrowser()
        {
            Require();
            World.SetBlock(Crate, A);
            await Player.Teleport(Stand);
            await BrowserDriver.Carry();
            await HotkeyClosesTheOwnWindowOf(A);
        }

        [VsTest(TimeoutMs = 120000), RequiresClient]
        public async Task TheHotkeyClosesARacksOwnWindowBeforeItOpensTheBrowser()
        {
            Require();
            await PlaceRackWithChest();
            await BrowserDriver.Carry();
            await HotkeyClosesTheOwnWindowOf(A);
        }

        [VsTest(TimeoutMs = 120000), RequiresClient]
        public async Task QuickStackDoesNotCountTheMountedChestAsAChestInStorage()
        {
            Require();
            await PlaceRackWithChest();
            var inv = BrowserDriver.Inventory(A);
            var mounted = Enumerable.Range(0, RackMounts).Select(i => inv[i].Itemstack).First(s => s != null);

            var spare = mounted.Clone();
            spare.StackSize = 5;
            await BrowserDriver.Carry(spare);
            var browser = await BrowserDriver.Open();
            await BrowserDriver.QuickStack(browser);

            Assert.Equal(5, BrowserDriver.CountOf(BrowserDriver.Hotbar, spare.Collectible.Code.ToString()), "chests still carried");
            await BrowserDriver.Close();
        }

        [VsTest(TimeoutMs = 120000), RequiresClient]
        public async Task ARackOpensShowingTheMountedChestsContentsAndNotTheChest()
        {
            Require();
            await PlaceRackWithChest();
            var inv = BrowserDriver.Inventory(A);
            int storage = inv.Count - RackMounts;
            Assert.Greater(storage, 0, "the mounted chest added slots");
            await BrowserDriver.Fill(A, RackMounts, Stick, 60);

            // Rule 1 again, from the other end: a rack's base weight of 4 put its empty slots
            // level with topping up a chest
            World.SetBlock(Chest, B);
            await Ticks(4);
            Assert.Greater(Weight(A), Weight(B) + 1f, "the rack holding sticks over an empty chest");
            await BrowserDriver.Fill(B, 0, Stick, 8);
            inv[RackMounts].Itemstack = null;
            Assert.Greater(Weight(B), Weight(A) + 1f, "a chest holding sticks over the rack's empty slots");
            World.SetBlock("game:air", B);
            await BrowserDriver.Fill(A, RackMounts, Stick, 60);
            await Ticks(10);

            var browser = await BrowserDriver.Open();
            await OnClient();
            var view = BrowserDriver.View(browser);
            int shown = view.Count;
            string first = view[0].Itemstack?.Collectible.Code.ToString();
            await OnServer();
            Assert.Equal(storage, shown, "slots shown");
            Assert.Equal(Stick, first, "the first of them is the chest's first");

            // Take out by shift-click, then put back with quick stack
            await BrowserDriver.Carry();
            await BrowserDriver.Click(browser, 0, shift: true);
            Assert.True(inv[RackMounts].Empty, "shift-click emptied the slot on the server");
            await BrowserDriver.AssertGridMatchesView(browser);

            await BrowserDriver.Fill(A, RackMounts, Stick, 60);
            await BrowserDriver.Carry(World.Stack(Stick, 20));
            await BrowserDriver.QuickStack(browser);
            Assert.Equal(80, BrowserDriver.CountOf(inv, Stick), "sticks in the rack after quick stack");
            Assert.Equal(1, Enumerable.Range(0, RackMounts).Count(i => !inv[i].Empty), "the mounts are untouched");
            await BrowserDriver.AssertGridMatchesView(browser);

            await BrowserDriver.Close();
            Assert.False(inv.HasOpened(Player.Me), "closing the browser closed the rack");
        }

        [VsTest(TimeoutMs = 120000), RequiresClient]
        public async Task CabinetsAndCratesOpenInTheBrowserAndNotInTheirOwnWindow()
        {
            Require();
            World.SetBlock(Crate, A);
            World.SetBlock(Drawer, B);
            await BrowserDriver.Fill(A, 0, Stick, 5);
            await BrowserDriver.Carry();
            await Player.Teleport(Stand);
            await Ticks(10);

            int expected = BrowserDriver.Inventory(A).Count + BrowserDriver.Inventory(B).Count;
            var browser = await BrowserDriver.Open();

            await OnClient();
            int shown = BrowserDriver.View(browser).Count;
            await OnServer();
            Assert.Equal(expected, shown, "slots of the crate and the drawer");
            Assert.Equal(0, await OwnWindows(), "windows MoreInventorys opened by itself");

            // Whichever container came first, its sticks are the only thing in view
            await OnClient();
            var view = BrowserDriver.View(browser);
            int at = Enumerable.Range(0, view.Count).First(i => !view[i].Empty);
            await OnServer();
            await BrowserDriver.Click(browser, at, shift: true);
            Assert.True(BrowserDriver.Inventory(A).Empty, "shift-click reached the crate on the server");
            await BrowserDriver.AssertGridMatchesView(browser);
            await BrowserDriver.Close();
        }

        [VsTest(TimeoutMs = 120000), RequiresClient]
        public async Task ARackWithNothingMountedIsNotOpened()
        {
            Require();
            World.SetBlock(Rack, A);
            World.SetBlock(Chest, B);
            await Player.Teleport(Stand);
            await Ticks(10);

            await BrowserDriver.Open();
            Assert.True(BrowserDriver.Inventory(B).HasOpened(Player.Me), "the chest beside it");
            Assert.False(BrowserDriver.Inventory(A).HasOpened(Player.Me), "the bare rack");
            await BrowserDriver.Close();
        }

        // ---------- helpers ----------

        static void Require()
        {
            if (Sapi.ModLoader.IsModEnabled("prmicompat")) Skip("Packrat stands down for prmicompat");
            if (!Sapi.ModLoader.IsModEnabled("moreinventorys")) Skip("moreinventorys is not loaded");
        }

        /// <summary>An API that has just the given mods installed, and nothing else to it.</summary>
        public class OnlyInstalled : DispatchProxy
        {
            string[] _modIds;

            public static T Api<T>(params string[] modIds) where T : class
            {
                var api = Create<T, OnlyInstalled>();
                ((OnlyInstalled)(object)api)._modIds = modIds;
                return api;
            }

            protected override object Invoke(MethodInfo method, object[] args) => method.Name switch
            {
                "get_ModLoader" => Api<IModLoader>(_modIds),
                "get_Logger" => Sapi.Logger,
                "IsModEnabled" => _modIds.Contains((string)args[0]),
                _ => throw new NotSupportedException(method.Name)
            };
        }

        static void Restore(string file, string before)
        {
            if (before != null) File.WriteAllText(file, before);
            else if (File.Exists(file)) File.Delete(file);
        }

        static async Task HotkeyClosesTheOwnWindowOf(BlockPos pos)
        {
            await RightClick(pos);
            Assert.Equal(1, await OwnWindows(), "opened by hand");
            Assert.True(BrowserDriver.Inventory(pos).HasOpened(Player.Me), "open on the server");

            await Input.Hotkey(PackratModSystem.ModId + ".openall");
            await Ticks(20);
            Assert.Equal(0, await OwnWindows(), "windows after the hotkey");
            Assert.False(BrowserDriver.Inventory(pos).HasOpened(Player.Me), "still open on the server");
            await OnClient();
            int browsers = Capi.Gui.OpenedGuis.OfType<GuiDialogStorageBrowser>().Count();
            await OnServer();
            Assert.Equal(0, browsers, "browsers opened by the same press");

            await BrowserDriver.Open();
            Assert.True(BrowserDriver.Inventory(pos).HasOpened(Player.Me), "the next press opens the browser");
            await BrowserDriver.Close();
        }

        static async Task<int> OwnWindows()
        {
            await OnClient();
            int open = Capi.Gui.OpenedGuis.Count(g => g.GetType().Namespace?.StartsWith("MoreInventorys") == true);
            await OnServer();
            return open;
        }

        static async Task RightClick(BlockPos pos)
        {
            var be = World.BE<BlockEntityContainer>(pos);
            var interact = AccessTools.Method(be.GetType(), "OnBlockInteract") ?? AccessTools.Method(be.GetType(), "OnInteract");
            interact.Invoke(be, new object[] { Player.Me, new BlockSelection(pos, BlockFacing.UP, be.Block) { SelectionBoxIndex = 0 } });
            await Ticks(15);
        }

        /// <summary>Hang a chest on a rack the way a right-click does.</summary>
        static async Task PlaceRackWithChest()
        {
            World.SetBlock(Rack, A);
            await Player.Teleport(Stand);
            await Ticks(10);

            var chest = World.Stack(Chest, 1);
            chest.Attributes.SetString("type", "normal-generic");
            await BrowserDriver.Carry(chest);
            Player.Me.InventoryManager.ActiveHotbarSlotNumber = 0;

            await RightClick(A);
        }

        static WeightedSlot Best(InventoryBase inv, ItemStack stack, params ItemSlot[] skip)
        {
            var holder = new DummyInventory(Sapi, 1);
            holder[0].Itemstack = stack;
            return inv.GetBestSuitedSlot(holder[0],
                new ItemStackMoveOperation(Sapi.World, EnumMouseButton.Left, EnumModifierKey.SHIFT,
                    EnumMergePriority.AutoMerge, stack.StackSize), skip.ToList());
        }

        static float Weight(BlockPos pos)
        {
            var best = Best(BrowserDriver.Inventory(pos), World.Stack(Stick, 4));
            return best.slot == null ? float.NegativeInfinity : best.weight;
        }
    }
}

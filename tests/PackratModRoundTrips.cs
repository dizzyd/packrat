using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent;
using VsTestkit.Testing;
using static VsTestkit.Testing.Vs;

namespace Packrat.Tests
{
    /// <summary>
    /// Every container of every mod Packrat supports, used through the browser: open it, find
    /// the item, shift-click it out and back in, close it, with the server and the client
    /// agreeing at each step.
    ///
    /// Runs against one process (--client) or a real server and client (--multiplayer), so
    /// the body stays on the client and asks <see cref="ServerBench"/> for the server's half.
    /// Each test hops to the client itself: a hop made inside a helper does not outlive it.
    /// Skipped for a mod that is not loaded.
    /// </summary>
    [RequiresClient]
    public class PackratModRoundTrips
    {
        // The containers each mod is expected to have, by the first part of the block code. A
        // block missing from the game or new to it fails the test: both want a look.

        [VsTest(TimeoutMs = 300000)]
        public Task ContainersBundle() => EveryContainerOf("containersbundle", new[]
        {
            "bamboochest", "cupboardnolabel", "cupboardwithlabel", "exquisitechest", "foodcupboard", "foodcupboardwall",
            "linencrate", "longcrate", "metalcabinetnolabel", "stonecasket", "strongbox", "wickerbasket", "woodenbox"
        });

        [VsTest(TimeoutMs = 300000)]
        public Task BetterCrates() => EveryContainerOf("bettercrates", new[] { "bettercrate", "bettercrate2sided" });

        [VsTest(TimeoutMs = 300000)]
        public Task PrimitiveSurvival() => EveryContainerOf("primitivesurvival", new[] { "treehollowgrown", "treehollowplaced" });

        [VsTest(TimeoutMs = 300000)]
        public Task MoreInventorys() => EveryContainerOf("moreinventorys", new[]
        {
            "clothingrack", "drawertopped", "largeopenshelfdoorcabinet", "mibasketclosed", "micrateclosed",
            "micratecloseddouble", "openshelfdoorcabinet", "rackhorizontal", "rackhorizontal2x2",
            "rackhorizontalframecorner", "rackhorizontalframecorner2x2", "rackhorizontalframeline",
            "rackhorizontalframeline2x2", "rackhorizontalwood2x2", "rackhorizontalwood2x3", "rackstick",
            "rackstick1x2", "rackvertical", "rackvertical1x2", "rackverticalframecorner",
            "rackverticalframecorner1x2", "rackverticalframeline", "rackverticalframeline1x2"
        });

        [VsTest(TimeoutMs = 300000)]
        public Task EternalSeraph() => EveryContainerOf("eternalschests", new[]
        {
            "eternalcabinet", "eternalschest", "eternalscrate", "eternalsmallcabinet", "eternalstrunk"
        });

        [VsTest(TimeoutMs = 300000)]
        public Task AdvancedChests() => EveryContainerOf("advancedchests", new[]
        {
            "coffin", "filterchest", "infinitychest", "sharedchest", "sortingchest"
        });

        [VsTest(TimeoutMs = 120000)]
        public async Task StorageControllerOpensWhatItIsLinkedToHoweverFar()
        {
            await OnClient();
            Require("storagecontroller");
            var opened = await RoundTrip("a linked chest out of range", await Server("link"));
            await Server("clear");
            AssertCovers(new[] { opened }, nameof(StorageControllerOpensWhatItIsLinkedToHoweverFar));
        }

        [VsTest(TimeoutMs = 120000)]
        public async Task ALinkedContainerWithNoSlotsIsNotLeftOpen()
        {
            await OnClient();
            Require("storagecontroller");
            Require("advancedchestsforked");
            await Server("linkcoffin");
            await Ticks(20);

            await Input.Hotkey(PackratModSystem.ModId + ".openall");
            await Ticks(40);
            Assert.False((await State()).open, "a coffin nobody has died near, open with no browser to close it");
            await Server("clear");
        }

        [VsTest(TimeoutMs = 120000)]
        public async Task ChiselItEverywhereOverlaysDoNotGetInTheWay()
        {
            await OnClient();
            Require("chiseleverywhere");
            var placed = await Server("place", "game:chest-north");
            await Server("carve");
            await RoundTrip("a chest under an overlay", placed);
            await Server("clear");
        }

        [VsTest(TimeoutMs = 120000)]
        public async Task SortableStorageKeepsItsButtonAndDoesNotOpenItsWindow()
        {
            await OnClient();
            Require("sortablestorage");
            await RoundTrip("a chest", await Server("place", "game:chest-north"));

            // It adds the button to the chest's own window, which Packrat holds back while the
            // browser opens. A chest opened by hand afterwards must still get it.
            var chest = Capi.World.BlockAccessor.GetBlockEntity(Capi.World.Player.Entity.Pos.AsBlockPos.SouthCopy(3));
            Assert.True(chest is BlockEntityGenericTypedContainer, "the chest");
            var window = new GuiDialogBlockEntityInventory("chest", ((BlockEntityContainer)chest).Inventory, chest.Pos, 4, Capi);
            Assert.NotNull(window.SingleComposer.GetElement("sortButton"), "Sortable Storage's button");
            window.Dispose();
            await Server("clear");
        }

        // ---------- the round trip ----------

        static async Task EveryContainerOf(string domain, string[] expected, [CallerMemberName] string test = null)
        {
            await OnClient();
            Require(domain == "advancedchests" ? "advancedchestsforked" : domain);

            var blocks = Capi.World.Blocks
                .Where(b => b?.Code?.Domain == domain && IsStorage(b))
                .GroupBy(b => b.Code.FirstCodePart())
                .ToDictionary(g => g.Key, g => (g.FirstOrDefault(b => b.Code.Path.EndsWith("-north")) ?? g.First()).Code.ToString());
            Assert.Equal(string.Join(" ", expected.OrderBy(c => c, StringComparer.Ordinal)),
                string.Join(" ", blocks.Keys.OrderBy(c => c, StringComparer.Ordinal)), "container blocks");

            var opened = new HashSet<string>();
            var failures = new List<string>();
            foreach (var code in blocks.Values)
            {
                try
                {
                    opened.Add(await RoundTrip(code, await Server("place", code)));
                }
                catch (Exception e)
                {
                    failures.Add($"{code}: {e.Message}");
                    await Gui.CloseDialogs();
                    await Ticks(10);
                }
            }
            await Server("clear");
            Log($"{blocks.Count - failures.Count} of {blocks.Count} containers");
            Assert.True(failures.Count == 0, "\n" + string.Join("\n", failures));

            AssertCovers(opened, test);
        }

        /// <summary>An entry in Packrat's list that no block uses any more is an entry for nothing.</summary>
        static void AssertCovers(ICollection<string> opened, string test)
        {
            foreach (var name in PackratModCompat.CoveredHere.Where(c => c.Value == test).Select(c => c.Key))
                Assert.True(opened.Contains(name), $"{name} was one of those opened");
        }

        /// <summary>Returns the block entity type that was opened.</summary>
        static async Task<string> RoundTrip(string what, string placed)
        {
            var facts = placed.Split('|');
            int slots = int.Parse(facts[0]);
            string item = facts[1];
            bool takeOnly = bool.Parse(facts[2]);

            var before = await State();
            int total = before.boxed;
            Assert.Greater(total, 0, "stocked");
            await Ticks(20);

            // Left by hanging the container on a rack; the hotkey would go to closing it
            foreach (var window in Capi.Gui.OpenedGuis.OfType<GuiDialogBlockEntity>().ToList()) window.TryClose();
            await Ticks(10);
            var windows = OtherWindows();

            await Input.Hotkey(PackratModSystem.ModId + ".openall");
            var browser = await Gui.WaitFor<GuiDialogStorageBrowser>();
            var view = BrowserDriver.View(browser);
            view.SortMode = SortMode.None;
            await Frames.Wait(3);

            Assert.True((await State()).open, "open on the server");
            Assert.Equal(slots, view.Count, "slots shown");
            Assert.Equal("", string.Join(",", OtherWindows().Except(windows)), "windows other than the browser");
            int at = Find(view, item);
            Assert.True(at >= 0, "the item is on show");
            Assert.Equal(total, view[at].StackSize, "how many of it");

            browser.SingleComposer.GetSlotGrid("slotgrid").SlotClick(Capi, at, EnumMouseButton.Left, true, false, false);
            await Settle("taken out", 0, total, view, item, before.mounted);

            var hotbar = Capi.World.Player.InventoryManager.GetOwnInventory("hotbar");
            // More than one stack, from a filter chest: it holds the last item back for a second go
            var sources = hotbar.Where(s => s.Itemstack?.Collectible.Code.ToString() == item).ToList();
            Assert.Greater(sources.Count, 0, "stacks of it on the client's hotbar");
            foreach (var source in sources) ShiftClick(hotbar, source);

            if (takeOnly) await Settle("refused", 0, total, view, item, before.mounted);
            else await Settle("put back", total, 0, view, item, before.mounted);

            await Input.Hotkey(PackratModSystem.ModId + ".openall");
            await Gui.WaitGone<GuiDialogStorageBrowser>();
            for (int i = 0; i < 40 && (await State()).open; i++) await Ticks(2);
            Assert.False((await State()).open, "still open on the server after closing");
            return facts[3];
        }

        /// <summary>What the inventory window does with a shift-click on one of the player's own slots.</summary>
        static void ShiftClick(IInventory inv, ItemSlot source)
        {
            var op = new ItemStackMoveOperation(Capi.World, EnumMouseButton.Left, EnumModifierKey.SHIFT,
                EnumMergePriority.AutoMerge, source.StackSize) { ActingPlayer = Capi.World.Player };
            var packet = inv.ActivateSlot(inv.GetSlotId(source), source, ref op);
            if (packet is object[] several) foreach (var one in several) Capi.Network.SendPacketClient(one);
            else if (packet != null) Capi.Network.SendPacketClient(packet);
        }

        /// <summary>Wait for the server to reach a count, then hold the client and the grid to it.</summary>
        static async Task Settle(string step, int boxed, int held, SortedInventoryView view, string item, int mounted)
        {
            var now = await State();
            for (int i = 0; i < 40 && (now.boxed != boxed || now.held != held); i++)
            {
                await Ticks(2);
                now = await State();
            }
            // Long enough for a rejected move to come back
            await Ticks(15);
            now = await State();

            var pockets = new[] { "hotbar", "backpack" }.Select(Capi.World.Player.InventoryManager.GetOwnInventory);
            Assert.Equal($"{boxed} in, {held} held", $"{now.boxed} in, {now.held} held",
                $"{step}: the server ({await Server("where")})");
            Assert.Equal($"{boxed} in, {held} held", $"{BrowserDriver.CountOf(view, item)} in, {pockets.Sum(p => BrowserDriver.CountOf(p, item))} held",
                $"{step}: the client");
            Assert.Equal(mounted, now.mounted, $"{step}: containers mounted on the rack");

            var browser = await Gui.Require<GuiDialogStorageBrowser>();
            Assert.Equal("", BrowserDriver.GridMismatch(browser), $"{step}: grid against view");
        }

        // ---------- helpers ----------

        static void Require(string modid)
        {
            if (!Capi.ModLoader.IsModEnabled(modid)) Skip($"{modid} is not loaded");
        }

        static async Task<(int boxed, int held, bool open, int mounted)> State()
        {
            var s = (await Server("state")).Split('|');
            return (int.Parse(s[0]), int.Parse(s[1]), bool.Parse(s[2]), int.Parse(s[3]));
        }

        static async Task<string> Server(string verb, params string[] args)
        {
            if (!Remote.Available)
            {
                await OnServer();
                return ServerBench.Do(Sapi, verb, args);
            }

            string answer = await Remote.Eval($@"
                var suite = (System.Reflection.Assembly)AppDomain.CurrentDomain.GetData(""{Session}"");
                if (suite == null)
                {{
                    var image = SourceSuite.Compile(new List<string> {{ @""{BenchFile()}"" }}, out _);
                    suite = System.Reflection.Assembly.Load(image);
                    AppDomain.CurrentDomain.SetData(""{Session}"", suite);
                }}
                try
                {{
                    return ""ok:"" + suite.GetType(""Packrat.Tests.ServerBench"").GetMethod(""Do"")
                        .Invoke(null, new object[] {{ sapi, ""{verb}"", new string[] {{ {string.Join(", ", args.Select(a => $"\"{a}\""))} }} }});
                }}
                catch (System.Reflection.TargetInvocationException e) {{ return ""failed:"" + e.InnerException; }}");
            Assert.True(answer.StartsWith("ok:"), $"{verb} on the server: {answer}");
            return answer.Substring(3);
        }

        // One compile per run of the suite, so an edited bench is not mistaken for the old one
        static readonly string Session = "packrat-bench-" + Guid.NewGuid().ToString("N");

        static string BenchFile([CallerFilePath] string here = null) =>
            Path.Combine(Path.GetDirectoryName(here), "ServerBench.cs");

        static bool IsStorage(Block block)
        {
            if (block.EntityClass == null) return false;
            var type = Capi.ClassRegistry.GetBlockEntity(block.EntityClass);
            if (type == null || !typeof(BlockEntityContainer).IsAssignableFrom(type)) return false;
            return (bool)AccessTools.Method(typeof(PackratModSystem), "IsStorageContainer")
                .Invoke(null, new[] { RuntimeHelpers.GetUninitializedObject(type) });
        }

        static List<string> OtherWindows() => Capi.Gui.OpenedGuis
            .Where(g => g.DialogType == EnumDialogType.Dialog && g is not GuiDialogStorageBrowser)
            .Select(g => g.GetType().Name).ToList();

        static int Find(IEnumerable<ItemSlot> slots, string item) =>
            slots.ToList().FindIndex(s => s.Itemstack?.Collectible.Code.ToString() == item);
    }
}

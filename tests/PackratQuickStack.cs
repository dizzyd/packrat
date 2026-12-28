using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using VsTestkit.Testing;
using static VsTestkit.Testing.Vs;

namespace Packrat.Tests
{
    /// <summary>
    /// The quick stack button, the grid staying in step with what is under it, and who is
    /// allowed to open what. All of it goes through the browser, so it needs a client.
    /// </summary>
    public class PackratQuickStack
    {
        const string Chest = "game:chest-north";
        const string Stick = "game:stick";
        const string Grass = "game:drygrass";

        static BlockPos Stand => P(8, 1, 8);
        static BlockPos A     => P(7, 1, 10);
        static BlockPos B     => P(9, 1, 10);

        [VsTest(TimeoutMs = 120000), RequiresClient]
        public async Task ItTopsUpThenSpillsIntoTheSameChestAndLeavesTheRest()
        {
            World.SetBlock(Chest, A);
            World.SetBlock(Chest, B);
            await BrowserDriver.Fill(A, 0, Stick, 60);
            await BrowserDriver.Fill(B, 0, "game:flint", 1);
            await BrowserDriver.Carry(World.Stack(Stick, 20), World.Stack(Grass, 5));
            await Player.Teleport(Stand);
            await Ticks(10);

            var browser = await BrowserDriver.Open();
            await BrowserDriver.QuickStack(browser);

            Assert.Equal(80, BrowserDriver.CountOf(BrowserDriver.Inventory(A), Stick), "sticks in the chest that held them");
            Assert.Equal(64, BrowserDriver.Inventory(A)[0].StackSize, "the partial stack was topped up first");
            Assert.Equal(0, BrowserDriver.CountOf(BrowserDriver.Inventory(B), Stick), "sticks in the chest that held none");
            Assert.Equal(0, BrowserDriver.CountOf(BrowserDriver.Hotbar, Stick), "sticks still carried");
            Assert.Equal(5, BrowserDriver.CountOf(BrowserDriver.Hotbar, Grass), "grass nobody stocks stays put");

            await OnClient();
            var clientHotbar = Capi.World.Player.InventoryManager.GetOwnInventory("hotbar");
            int clientSticks = BrowserDriver.CountOf(clientHotbar, Stick);
            await OnServer();
            Assert.Equal(0, clientSticks, "and the client agrees");

            await BrowserDriver.AssertGridMatchesView(browser);
            await BrowserDriver.Close();
        }

        [VsTest(TimeoutMs = 120000), RequiresClient]
        public async Task AFullChestTakesWhatFitsAndTheRestIsNotLost()
        {
            World.SetBlock(Chest, A);
            await Ticks(4);
            var inv = BrowserDriver.Inventory(A);
            for (int i = 0; i < inv.Count; i++)
                inv[i].Itemstack = World.Stack(Stick, i == 0 ? 60 : 64);
            await BrowserDriver.Fill(A, 0, Stick, 60);
            await BrowserDriver.Carry(World.Stack(Stick, 20));
            await Player.Teleport(Stand);
            await Ticks(10);

            var browser = await BrowserDriver.Open();
            await BrowserDriver.QuickStack(browser);

            Assert.Equal(64, inv[0].StackSize, "the chest is topped up");
            Assert.Equal(16, BrowserDriver.CountOf(BrowserDriver.Hotbar, Stick), "what did not fit is still carried");
            await BrowserDriver.Close();
        }

        [VsTest(TimeoutMs = 120000), RequiresClient]
        public async Task OnlyContainersThePlayerHasOpenAreStackedInto()
        {
            // The positions arrive in a packet, so the server cannot take them on trust
            World.SetBlock(Chest, A);
            await BrowserDriver.Fill(A, 0, Stick, 10);
            await BrowserDriver.Carry(World.Stack(Stick, 20));

            await OnClient();
            Capi.Network.GetChannel(PackratModSystem.ModId).SendPacket(new QuickStackMessage
            {
                Positions = new List<BlockPos> { A },
                IncludeHotbar = true
            });
            await OnServer();
            await Ticks(15);

            Assert.Equal(10, BrowserDriver.CountOf(BrowserDriver.Inventory(A), Stick), "a chest that was never opened is untouched");
        }

        [VsTest(TimeoutMs = 120000), RequiresClient]
        public async Task ASortedGridFollowsAReorderThatKeepsTheSlotCount()
        {
            // The grid keeps the slot objects it was composed with. Swapping what two slots
            // hold reorders the A-Z view without changing its length, which used to leave
            // the grid drawing one item and clicking another.
            World.SetBlock(Chest, A);
            await BrowserDriver.Fill(A, 0, Stick, 3);
            await BrowserDriver.Fill(A, 1, Grass, 3);
            await BrowserDriver.Carry();
            await Player.Teleport(Stand);
            await Ticks(10);

            var browser = await BrowserDriver.Open(SortMode.Alphabetical);
            await BrowserDriver.AssertGridMatchesView(browser);

            await BrowserDriver.Fill(A, 0, Grass, 3);
            await BrowserDriver.Fill(A, 1, Stick, 3);
            await Ticks(10);
            await BrowserDriver.AssertGridMatchesView(browser);
            await BrowserDriver.Close();
        }

        [VsTest(TimeoutMs = 120000), RequiresClient]
        public async Task AContainerInSomeoneElsesClaimIsNotOpened()
        {
            // Issue #8. A right-click is refused in a claim by the block interaction code,
            // which opening an inventory directly never goes through.
            World.SetBlock(Chest, A);
            World.SetBlock("game:crate", B);
            await BrowserDriver.Fill(A, 0, Stick, 3);
            await BrowserDriver.Carry();
            await Player.Teleport(Stand);

            var claim = new LandClaim
            {
                OwnedByPlayerUid = "packrat-test-someone-else",
                LastKnownOwnerName = "Someone Else",
                ProtectionLevel = 1000,
                Areas = new List<Cuboidi> { new Cuboidi(P(0, 0, 0), P(15, 10, 15)) }
            };
            await Player.SetGameMode(EnumGameMode.Survival);
            Sapi.World.Claims.Add(claim);
            try
            {
                await Input.Hotkey(PackratModSystem.ModId + ".openall");
                await Ticks(60);

                Assert.False(BrowserDriver.Inventory(A).HasOpened(Player.Me), "the claimed chest");
                Assert.False(BrowserDriver.Inventory(B).HasOpened(Player.Me), "the claimed crate");

                await OnClient();
                bool open = Capi.Gui.OpenedGuis.Any(g => g is GuiDialogStorageBrowser);
                await OnServer();
                Assert.False(open, "no browser for containers that were all refused");
            }
            finally
            {
                Sapi.World.Claims.Remove(claim);
                await Player.SetGameMode(EnumGameMode.Creative);
            }

            var browser = await BrowserDriver.Open();
            Assert.True(BrowserDriver.Inventory(A).HasOpened(Player.Me), "without the claim the same chest opens");
            await BrowserDriver.Close();
        }

        [VsTest(TimeoutMs = 120000), RequiresClient]
        public async Task AContainerAnotherModDeniesUseOfIsNotOpened()
        {
            // Only the server's world asks these handlers, and in singleplayer the client's
            // is within reach to be asked by mistake
            World.SetBlock(Chest, A);
            World.SetBlock(Chest, B);
            await Player.Teleport(Stand);
            await Ticks(10);

            var denied = A;
            CanUseDelegate deny = (_, selection) => !selection.Position.Equals(denied);
            Sapi.Event.CanUseBlock += deny;
            try
            {
                await BrowserDriver.Open();
                Assert.True(BrowserDriver.Inventory(B).HasOpened(Player.Me), "the chest nobody objects to");
                Assert.False(BrowserDriver.Inventory(A).HasOpened(Player.Me), "the denied chest");
                await BrowserDriver.Close();
            }
            finally
            {
                Sapi.Event.CanUseBlock -= deny;
            }
        }
    }
}

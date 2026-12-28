using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using Vintagestory.API.MathTools;
using VsTestkit.Testing;
using static VsTestkit.Testing.Vs;

namespace Packrat.Tests
{
    /// <summary>
    /// Packrat's support for other storage mods, which is a few type names in a string
    /// array resolved with AccessTools.TypeByName.
    ///
    /// Every one of them is a silent failure by design: a mod that renames or moves
    /// its block entity does not break Packrat, it just stops being supported, and
    /// the only sign is a missing Notification line in a log nobody reads. That
    /// tradeoff is right - Packrat must not hard-depend on optional mods - but it
    /// means nothing tells you when a lookup goes stale except a test that loads the
    /// mod and checks.
    ///
    /// Only the lookups are here; PackratModRoundTrips uses the containers. Each test is
    /// skipped when its mod is not loaded: see tests/fixtures/fetch.sh.
    /// </summary>
    public class PackratModCompat
    {
        /// <summary>Packrat's compat list, and the round trip that opens each type.</summary>
        public static readonly Dictionary<string, string> CoveredHere = new()
        {
            ["ContainersBundle.BlockEntityCBContainer"] = nameof(PackratModRoundTrips.ContainersBundle),
            ["BetterCratesNamespace.BetterCrateBlockEntity"] = nameof(PackratModRoundTrips.BetterCrates),
            ["storagecontroller.BlockEntityStorageController"] = nameof(PackratModRoundTrips.StorageControllerOpensWhatItIsLinkedToHoweverFar),
            ["PrimitiveSurvival.ModSystem.BETreeHollowPlaced"] = nameof(PackratModRoundTrips.PrimitiveSurvival),
            ["PrimitiveSurvival.ModSystem.BETreeHollowGrown"] = nameof(PackratModRoundTrips.PrimitiveSurvival),
            ["EternalSChests.BlockEntityEternalLargeCabinet"] = nameof(PackratModRoundTrips.EternalSeraph),
        };

        [VsTest]
        public async Task PrimitiveSurvivalTreeHollowsAreDiscovered()
        {
            Require("primitivesurvival");

            // Placed and grown hollows are different base classes - one extends
            // BlockEntityOpenableContainer, the other BlockEntityDisplayCase - which is
            // why Packrat lists them separately with different patch requirements.
            AssertDiscovered("PrimitiveSurvival.ModSystem.BETreeHollowPlaced");
            AssertDiscovered("PrimitiveSurvival.ModSystem.BETreeHollowGrown");

            await Task.CompletedTask;
        }

        [VsTest]
        public async Task StorageControllerIsDiscovered()
        {
            Require("storagecontroller");

            AssertDiscovered("storagecontroller.BlockEntityStorageController");
            await Task.CompletedTask;
        }

        [VsTest]
        public async Task StorageControllerStillExposesContainerList()
        {
            // Packrat reads the controller's linked containers through a property found
            // by name, and returns null - quietly ignoring every linked container - if
            // it is not there.
            Require("storagecontroller");

            var type = AccessTools.TypeByName("storagecontroller.BlockEntityStorageController");
            Assert.NotNull(type, "the storage controller type resolves");

            var prop = type.GetProperty("ContainerList", BindingFlags.Public | BindingFlags.Instance);
            Assert.NotNull(prop, "storagecontroller ContainerList property");
            Assert.Equal(typeof(List<BlockPos>), prop.PropertyType, "ContainerList is a List<BlockPos>");

            await Task.CompletedTask;
        }

        [VsTest]
        public async Task EternalSeraphsLargeCabinetIsDiscoveredAndItsSafeIsNot()
        {
            Require("eternalschests");

            AssertDiscovered("EternalSChests.BlockEntityEternalLargeCabinet");
            AssertExcluded("EternalSChests.BlockEntityEternalSafe");
            await Task.CompletedTask;
        }

        [VsTest]
        public async Task AdvancedChestsVoidChestIsExcluded()
        {
            Require("advancedchestsforked");

            AssertExcluded("AdvancedChests.BlockEntityVoidContainer");
            await Task.CompletedTask;
        }

        [VsTest]
        public async Task AModTheLastWorldLackedIsPickedUp()
        {
            // The registries are static and outlive a world, and the next one can have more
            // mods. Forgetting a type stands in for a first world that did not have it.
            Require("primitivesurvival");
            const string name = "PrimitiveSurvival.ModSystem.BETreeHollowPlaced";

            var registry = (HashSet<Type>)AccessTools.Field(typeof(PackratModSystem), "_storageContainerTypes").GetValue(null);
            registry.Remove(AccessTools.TypeByName(name));
            AccessTools.Method(typeof(PackratModSystem), "InitializeContainerTypeRegistry")
                .Invoke(Sapi.ModLoader.GetModSystem<PackratModSystem>(), null);

            AssertDiscovered(name);
            await Task.CompletedTask;
        }

        [VsTest]
        public async Task EveryNameInTheCompatListIsCheckedByThisSuite()
        {
            // Guards the guard: a new entry in _modContainerTypes fails this until it is
            // listed in CoveredHere. Listing it there means naming a round trip that exists,
            // and that round trip fails unless it opened a container of the type.
            var declared = DeclaredCompatTypeNames();
            Log($"declared: {declared.Count} — {string.Join(", ", declared.Select(Short))}");

            Assert.Equal(string.Join("\n", CoveredHere.Keys.OrderBy(n => n)), string.Join("\n", declared.OrderBy(n => n)),
                "compat entries known to this suite");

            await Task.CompletedTask;
        }

        // ---------- helpers ----------

        static void Require(string modid)
        {
            if (!Sapi.ModLoader.IsModEnabled(modid)) Skip($"{modid} is not loaded");
        }

        /// <summary>
        /// Assert the name resolves *and* that Packrat actually put it in the registry
        /// the scan consults. Resolving alone would not prove discovery ran.
        /// </summary>
        static void AssertDiscovered(string typeName)
        {
            var type = AccessTools.TypeByName(typeName);
            Assert.NotNull(type, $"{typeName} resolves");

            var registry = (HashSet<Type>)typeof(PackratModSystem)
                .GetField("_storageContainerTypes", BindingFlags.NonPublic | BindingFlags.Static)
                .GetValue(null);

            Assert.NotNull(registry, "Packrat's _storageContainerTypes registry");
            Assert.True(registry.Contains(type), $"{Short(typeName)} is in Packrat's scan registry");
        }

        /// <summary>
        /// Assert the name resolves to something Packrat would otherwise open, and that it
        /// refuses to - an exclusion for a type that was renamed protects nothing.
        /// </summary>
        static void AssertExcluded(string typeName)
        {
            var type = AccessTools.TypeByName(typeName);
            Assert.NotNull(type, $"{typeName} resolves");
            Assert.True(typeof(Vintagestory.GameContent.BlockEntityGenericTypedContainer).IsAssignableFrom(type),
                $"{Short(typeName)} is still a generic typed container");

            var be = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);
            var isStorage = (bool)AccessTools.Method(typeof(PackratModSystem), "IsStorageContainer")
                .Invoke(null, new[] { be });
            Assert.False(isStorage, $"{Short(typeName)} stays out of the browser");
        }

        static List<string> DeclaredCompatTypeNames()
        {
            var field = typeof(PackratModSystem)
                .GetField("_modContainerTypes", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(field, "_modContainerTypes still exists");

            var names = new List<string>();
            foreach (var entry in (System.Collections.IEnumerable)field.GetValue(null))
            {
                names.Add((string)entry.GetType().GetField("Item1").GetValue(entry));
            }
            return names;
        }

        static string Short(string typeName) => typeName.Substring(typeName.LastIndexOf('.') + 1);
    }
}

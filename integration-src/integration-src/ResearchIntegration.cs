using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using LudeonTK;
using Verse;

namespace ProgressionIntegration
{
    [StaticConstructorOnStartup]
    internal static class ResearchIntegration
    {
        private static readonly Dictionary<string, string[]> Vehicles = new Dictionary<string, string[]>
        {
            { "PI_PrimitiveTransport", new[] { "Wheelbarrow", "Rickshaw", "Palanquin" } },
            { "PI_AnimalTransport", new[] { "OxCart", "CoveredCarriage", "DogSled", "Chariot", "WarChariot" } },
            { "PI_PrimitiveBoats", new[] { "RowBoat", "OutriggerCanoe" } },
            { "PI_EarlyBallooning", new[] { "Balloon" } }
        };

        private static readonly ConditionalWeakTable<ResearchManager, Dictionary<string, float>> Pending =
            new ConditionalWeakTable<ResearchManager, Dictionary<string, float>>();

        internal const string BionicsPackage = "ferny.progressionbionics";
        private static readonly bool bionicsActive = ModsConfig.IsActive(BionicsPackage) &&
            IntegrationMod.StartupSettings?.ArchiveMissingBionicsProgress != false;
        private static AccessTools.FieldRef<bool> suppressGroupedUnlocks;

        internal static bool GroupedUnlocksReady { get; private set; }

        static ResearchIntegration()
        {
            const string owner = "local.progressionintegration.research";
            bool vehicles = ModsConfig.IsActive("sarg.alphavehiclesneolithic") &&
                ModsConfig.IsActive("smashphil.vehicleframework");
            if (vehicles)
            {
                Install(owner + ".unlocks", harmony =>
                {
                    var method = AccessTools.PropertyGetter(typeof(ResearchProjectDef), "UnlockedDefs");
                    if (method?.ReturnType != typeof(List<Def>))
                        throw new InvalidOperationException("UnlockedDefs contract");
                    harmony.Patch(method, postfix: new HarmonyMethod(typeof(ResearchIntegration), nameof(AppendVehicles)));
                });
                if (IntegrationMod.StartupSettings?.Brm != false && ModsConfig.IsActive("ferny.noderesearch"))
                    GroupedUnlocksReady = Install(owner + ".groups", InstallGroupedUnlocks);
            }

            Install(owner, harmony =>
            {
                var method = AccessTools.Method(typeof(ResearchManager), nameof(ResearchManager.ExposeData), Type.EmptyTypes);
                if (method?.ReturnType != typeof(void))
                    throw new InvalidOperationException("ResearchManager.ExposeData contract");
                harmony.Patch(method, prefix: new HarmonyMethod(typeof(ResearchIntegration), nameof(FilterRetired)),
                    finalizer: new HarmonyMethod(typeof(ResearchIntegration), nameof(RestoreNodes)));
            });
        }

        private static bool Install(string owner, Action<Harmony> install)
        {
            var harmony = new Harmony(owner);
            try
            {
                install(harmony);
                return true;
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(owner);
                Log.Warning("[Progression Integration] " + owner + " disabled: " + error.Message);
                return false;
            }
        }

        private static void InstallGroupedUnlocks(Harmony harmony)
        {
            var menu = AccessTools.TypeByName("BetterResearchMenu.MainTabWindow_BetterResearch");
            var flag = menu == null ? null : AccessTools.DeclaredField(menu, "SuppressUnlockedWithGroups");
            var groups = AccessTools.DeclaredMethod(typeof(ResearchPrerequisitesUtility),
                "UnlockedDefsGroupedByPrerequisites", new[] { typeof(ResearchProjectDef) });
            if (flag?.FieldType != typeof(bool) || !flag.IsStatic || flag.IsInitOnly || groups == null || !groups.IsStatic)
                throw new InvalidOperationException("Better Research Menu grouped unlocks contract");
            suppressGroupedUnlocks = AccessTools.StaticFieldRefAccess<bool>(flag);
            harmony.Patch(groups,
                prefix: new HarmonyMethod(typeof(ResearchIntegration), nameof(ShowTransportGroups)),
                finalizer: new HarmonyMethod(typeof(ResearchIntegration), nameof(RestoreGroupOption)));
        }

        private static void ShowTransportGroups(ResearchProjectDef __0, out bool __state)
        {
            __state = __0 != null && Vehicles.ContainsKey(__0.defName) && suppressGroupedUnlocks();
            if (__state)
                suppressGroupedUnlocks() = false;
        }

        private static void RestoreGroupOption(bool __state)
        {
            if (__state)
                suppressGroupedUnlocks() = true;
        }

        [DebugAction("Progression Integration", "Log transport research")]
        internal static void LogTransportResearch()
        {
            var report = new System.Text.StringBuilder("[Progression Integration] Transport research");
            foreach (var key in Vehicles.Keys)
            {
                var project = DefDatabase<ResearchProjectDef>.GetNamedSilentFail(key);
                if (project == null)
                    continue;
                report.AppendLine().Append(key).Append(" tab=").Append(project.tab?.defName)
                    .Append(" era=").Append(project.techLevel).Append(" baseCost=").Append(project.baseCost)
                    .Append(" unlocks=").Append(project.UnlockedDefs?.Count ?? 0);
            }
            var hwacha = DefDatabase<ThingDef>.GetNamedSilentFail("AV_Hwacha_Blueprint");
            report.AppendLine().Append("Hwacha prerequisites (finished):");
            if (hwacha?.researchPrerequisites != null)
                foreach (var requirement in hwacha.researchPrerequisites)
                    report.Append(' ').Append(requirement.defName).Append('=').Append(requirement.IsFinished);
            DiagnosticReports.Write("transport-research", report.ToString());
        }

        private static void AppendVehicles(ResearchProjectDef __instance, ref List<Def> __result)
        {
            if (__result == null || !Vehicles.TryGetValue(__instance.defName, out var names))
                return;

            List<Def> list = null;
            foreach (string name in names)
            {
                var vehicle = DefDatabase<ThingDef>.GetNamedSilentFail("AV_" + name + "_Blueprint");
                if (vehicle?.researchPrerequisites == null || !vehicle.researchPrerequisites.Contains(__instance)
                    || __result.Contains(vehicle))
                    continue;
                if (list == null)
                    list = new List<Def>(__result);
                list.Add(vehicle);
            }
            if (list != null)
                __result = list;
        }

        private static void FilterRetired(ResearchManager __instance, out RetiredResearchFilter __state)
        {
            __state = null;
            if (Scribe.mode != LoadSaveMode.LoadingVars)
                return;

            var pending = Pending.GetOrCreateValue(__instance);
            __state = RetiredResearchFilter.Apply(Scribe.loader.curXmlParent, pending,
                bionicsActive ? MissingBionicsResearch : null);
        }

        private static bool MissingBionicsResearch(string name) =>
            name.StartsWith("Ferny_Bionics_", StringComparison.Ordinal) &&
            DefDatabase<ResearchProjectDef>.GetNamedSilentFail(name) == null;

        private static Exception RestoreNodes(Exception __exception, RetiredResearchFilter __state)
        {
            __state?.Restore();
            return __exception;
        }

        internal static void CollectArchive(ResearchManager manager, ref Dictionary<string, float> archive)
        {
            if (manager == null || !Pending.TryGetValue(manager, out var pending))
                return;
            if (archive == null)
                archive = new Dictionary<string, float>(StringComparer.Ordinal);
            foreach (var entry in pending)
                if (!archive.TryGetValue(entry.Key, out var previous) || entry.Value > previous)
                    archive[entry.Key] = entry.Value;
            Pending.Remove(manager);
        }


    }

    public sealed class RetiredResearchArchive : GameComponent
    {
        private readonly Game game;
        private Dictionary<string, float> archive;

        public RetiredResearchArchive(Game game) => this.game = game;

        public override void FinalizeInit() => ResearchIntegration.CollectArchive(game.researchManager, ref archive);

        public override void ExposeData()
        {
            if (Scribe.mode == LoadSaveMode.Saving)
                ResearchIntegration.CollectArchive(game.researchManager, ref archive);
            Scribe_Collections.Look(ref archive, "PI_RetiredResearchProgress", LookMode.Value, LookMode.Value);
        }
    }
}


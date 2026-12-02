using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using LudeonTK;
using RimWorld;
using UnityEngine;
using Verse;

namespace ProgressionIntegration
{
    public sealed class IntegrationSettings : ModSettings
    {
        public bool ShowUncategorized = true;
        public bool MedievalBoiler = true;
        public bool GuardLeadershipFaction = true;
        public bool GuardFleetWithoutWorld = true;
        public bool ProtectEducationGatherings = true;
        public bool ArchiveMissingBionicsProgress = true;

        public bool MedievalMaterials = true, DarkAgesFacilities = true, Brm = true, Refinery = true;

        public override void ExposeData()
        {
            Scribe_Values.Look(ref ArchiveMissingBionicsProgress, "archiveMissingBionicsProgress", true);
            Scribe_Values.Look(ref ProtectEducationGatherings, "protectEducationGatherings", true);
            Scribe_Values.Look(ref GuardFleetWithoutWorld, "guardFleetWithoutWorld", true);
            Scribe_Values.Look(ref GuardLeadershipFaction, "guardLeadershipFactionDef", true);
            Scribe_Values.Look(ref MedievalBoiler, "enableMedievalBoilerHeating", true);
            Scribe_Values.Look(ref ShowUncategorized, "showUncategorized", true);
            Scribe_Values.Look(ref MedievalMaterials, "enableMedievalMaterials", true);
            Scribe_Values.Look(ref DarkAgesFacilities, "enableDarkAgesFacilities", true);
            Scribe_Values.Look(ref Brm, "enableBrmGroups", true);
            Scribe_Values.Look(ref Refinery, "enableRefineryCompatibility", true);
        }
    }

    public sealed class IntegrationMod : Mod
    {
        internal static IntegrationSettings Settings { get; private set; }
        internal static IntegrationSettings StartupSettings { get; private set; }
        private string[] tabs;
        private Vector2 scroll;
        private int tab;

        public IntegrationMod(ModContentPack content) : base(content)
        {
            Settings = GetSettings<IntegrationSettings>();
            StartupSettings = new IntegrationSettings
            {
                GuardLeadershipFaction = Settings.GuardLeadershipFaction,
                GuardFleetWithoutWorld = Settings.GuardFleetWithoutWorld,
                ProtectEducationGatherings = Settings.ProtectEducationGatherings,
                ArchiveMissingBionicsProgress = Settings.ArchiveMissingBionicsProgress,
                MedievalBoiler = Settings.MedievalBoiler,
                MedievalMaterials = Settings.MedievalMaterials,
                DarkAgesFacilities = Settings.DarkAgesFacilities,
                Brm = Settings.Brm,
                Refinery = Settings.Refinery
            };
        }

        public override string SettingsCategory() => "Progression Integration";

        public override void DoSettingsWindowContents(Rect area)
        {
            tabs ??= new[] { "General", "Integrations", "Diagnostics" };
            const float gap = 4f;
            int columns = Mathf.Clamp(Mathf.FloorToInt((area.width + gap) / 140f), 1, tabs.Length);
            int rows = (tabs.Length + columns - 1) / columns;
            float width = (area.width - (columns - 1) * gap) / columns;
            float rowHeight = 34f;
            foreach (string key in tabs)
                rowHeight = Mathf.Max(rowHeight, Text.CalcHeight(("PI.Tab." + key).Translate(), Mathf.Max(1f, width - 16f)) + 10f);
            for (int index = 0; index < tabs.Length; index++)
            {
                var button = new Rect(area.x + index % columns * (width + gap),
                    area.y + index / columns * (rowHeight + gap), width, rowHeight);
                var previous = GUI.color;
                if (index == tab)
                    GUI.color = new Color(0.68f, 0.86f, 1f);
                bool selected = Widgets.ButtonText(button, ("PI.Tab." + tabs[index]).Translate());
                GUI.color = previous;
                if (selected && index != tab)
                {
                    tab = index;
                    scroll = Vector2.zero;
                }
            }
            area.yMin += rows * (rowHeight + gap) + 8f;
            if (area.height <= 0f)
                return;

            var content = new Rect(0, 0, Mathf.Max(1, area.width - 20), tab == 1 ? 650f : 310f);
            Widgets.BeginScrollView(area, ref scroll, content);
            var listing = new Listing_Standard();
            listing.Begin(content);
            switch (tab)
            {
                case 0:
                    listing.CheckboxLabeled("PI.Architect.Uncategorized.Show".Translate(), ref Settings.ShowUncategorized,
                        "PI.Settings.UncategorizedTip".Translate());
                    break;
                case 1:
                    if (ModsConfig.IsActive("dankpyon.medieval.overhaul") &&
                        (ModsConfig.IsActive("solaris.ratkinracemod") || ModsConfig.IsActive("smashphil.vehicleframework")))
                    {
                        listing.CheckboxLabeled("PI.Settings.Medieval".Translate(), ref Settings.MedievalMaterials,
                            "PI.Settings.Restart".Translate());
                        listing.Label("PI.Settings.MedievalTip".Translate());
                    }
                    if (ModsConfig.IsActive("van.datools") &&
                        (ModsConfig.IsActive("dankpyon.medieval.overhaul") || ModsConfig.IsActive("solaris.ratkinracemod")))
                    {
                        listing.CheckboxLabeled("PI.Settings.DarkAges".Translate(), ref Settings.DarkAgesFacilities,
                            "PI.Settings.Restart".Translate());
                        listing.Label("PI.Settings.DarkAgesTip".Translate());
                    }
                    var vehicle = new[] { "ferny.noderesearch", "smashphil.vehicleframework", "sarg.alphavehiclesneolithic" };
                    var refinery = new[] { "dubwise.rimefeller", "kahirdragoon.rimefellercompatpatch11111", "oskarpotocki.vanillafactionsexpanded.core" };
                    if (Array.TrueForAll(vehicle, ModsConfig.IsActive))
                    {
                        listing.CheckboxLabeled("PI.Settings.Brm".Translate(), ref Settings.Brm, "PI.Settings.Restart".Translate());
                        listing.Label("PI.Settings.BrmTip".Translate());
                    }
                    if (Array.TrueForAll(refinery, ModsConfig.IsActive))
                    {
                        listing.CheckboxLabeled("PI.Settings.Refinery".Translate(), ref Settings.Refinery, "PI.Settings.Restart".Translate());
                        listing.Label("PI.Settings.RefineryTip".Translate());
                    }
                    if (Array.TrueForAll(MedievalBoiler.Dependencies, ModsConfig.IsActive))
                    {
                        listing.CheckboxLabeled("PI.Settings.MedievalBoiler".Translate(), ref Settings.MedievalBoiler,
                            "PI.Settings.Restart".Translate());
                        listing.Label("PI.Settings.MedievalBoilerTip".Translate());
                        if (StartupSettings.MedievalBoiler && !MedievalBoiler.Ready && !MedievalBoiler.ProvidedByAnotherMod)
                            listing.Label("PI.Settings.MedievalBoilerUnavailable".Translate());
                    }
                    if (ModsConfig.IsActive(ResearchIntegration.BionicsPackage))
                        listing.CheckboxLabeled("PI.Settings.ArchiveMissingBionics".Translate(),
                            ref Settings.ArchiveMissingBionicsProgress, "PI.Settings.Restart".Translate());
                    if (ModsConfig.IsActive(TemporaryCompatibilityFixes.FleetPackage))
                        listing.CheckboxLabeled("PI.Settings.FleetGuard".Translate(),
                            ref Settings.GuardFleetWithoutWorld, "PI.Settings.Restart".Translate());
                    if (ModsConfig.IsActive(TemporaryCompatibilityFixes.LeadershipPackage))
                        listing.CheckboxLabeled("PI.Settings.LeadershipGuard".Translate(),
                            ref Settings.GuardLeadershipFaction, "PI.Settings.Restart".Translate());
                    if (Array.TrueForAll(vehicle, ModsConfig.IsActive) && !ResearchIntegration.GroupedUnlocksReady)
                        listing.Label(IntegrationAvailability.Describe("Transport research unlocks", false, StartupSettings.Brm, vehicle));
                    if (Array.TrueForAll(refinery, ModsConfig.IsActive) && (!RefineryInputGuard.Ready || !RefineryCapacityGuard.Ready))
                        listing.Label(IntegrationAvailability.Describe("Rimefeller processing", false, StartupSettings.Refinery, refinery));
                    break;
                case 2:
                    if (ModsConfig.IsActive(DpaContract.Package) && listing.ButtonText("PI.DPA.Title".Translate()))
                        DpaSession.Open();
                    if (listing.ButtonText("PI.Settings.LogStatus".Translate()))
                        IntegrationStatus.LogStatus();
                    if (Find.CurrentMap != null && listing.ButtonText("PI.Settings.LogArchitect".Translate()))
                        ArchitectAudit.LogArchitectAudit();
                    if (Array.TrueForAll(MedievalBoiler.Dependencies, ModsConfig.IsActive) &&
                        listing.ButtonText("PI.Diagnostics.MedievalBoiler".Translate()))
                        MedievalBoiler.SaveReport();
                    if (Array.TrueForAll(new[] { "smashphil.vehicleframework", "sarg.alphavehiclesneolithic" }, ModsConfig.IsActive) &&
                        listing.ButtonText("PI.Diagnostics.Research".Translate()))
                        ResearchIntegration.LogTransportResearch();
                    DiagnosticReports.DrawStatus(listing);
                    break;
            }
            listing.End();
            Widgets.EndScrollView();
        }

    }

    public sealed class UncategorizedRecoveryExtension : DefModExtension
    {
        public string originalCategory;
        public string proposedCategory;
    }

    [StaticConstructorOnStartup]
    internal static class ArchitectAudit
    {
        private const string RecoveryCategory = "PI_Uncategorized";
        private static readonly FieldInfo parentField;
        private static readonly Func<BuildableDef, bool> isVefHidden;
        private static readonly FieldInfo categoryOverrides;
        private static readonly FieldInfo removedBuildables;
        private static List<Designator_Build> recovered;
        private static FieldInfo panelsField, selectedField, tabDefField;
        private static readonly Func<BuildableDef, bool> experimentalTransport;
        private static readonly Func<bool> transportEnabled;
        private static readonly ConditionalWeakTable<MainTabWindow_Architect, DetachedTab> detached =
            new ConditionalWeakTable<MainTabWindow_Architect, DetachedTab>();

        private sealed class DetachedTab
        {
            internal object Panel;
            internal int Index;
        }

        static ArchitectAudit()
        {
            if (ModsConfig.IsActive("drati.ab2vehicles"))
            {
                var type = AccessTools.TypeByName("AB2VehicleLiftsCompat.ExperimentalTransport");
                if (type != null)
                {
                    var applies = AccessTools.DeclaredMethod(type, "IsExperimentalBuilding", new[] { typeof(BuildableDef) });
                    var enabled = AccessTools.DeclaredPropertyGetter(type, "Enabled");
                    if (applies?.ReturnType == typeof(bool) && applies.IsStatic &&
                        enabled?.ReturnType == typeof(bool) && enabled.IsStatic)
                    {
                        experimentalTransport = applies.CreateDelegate<Func<BuildableDef, bool>>();
                        transportEnabled = enabled.CreateDelegate<Func<bool>>();
                    }
                }
            }
            if (ModsConfig.IsActive("ferny.betterarchitect"))
            {
                var nested = AccessTools.TypeByName("BetterArchitect.NestedCategoryExtension");
                if (nested != null)
                    parentField = AccessTools.DeclaredField(nested, "parentCategory");
                var settings = AccessTools.TypeByName("BetterArchitect.BetterArchitectSettings");
                var overrides = AccessTools.TypeByName("BetterArchitect.CategoryOverride");
                if (settings != null && overrides != null)
                {
                    categoryOverrides = AccessTools.DeclaredField(settings, "categoryOverrides");
                    removedBuildables = AccessTools.DeclaredField(overrides, "removedBuildableDefNames");
                }
                var hidden = AccessTools.TypeByName("BetterArchitect.VefHiddenDesignatorCache");
                var method = hidden == null ? null : AccessTools.DeclaredMethod(hidden, "IsHidden", new[] { typeof(BuildableDef) });
                if (method?.ReturnType == typeof(bool) && method.IsStatic)
                    isVefHidden = method.CreateDelegate<Func<BuildableDef, bool>>();
            }
            var visible = AccessTools.DeclaredPropertyGetter(typeof(DesignationCategoryDef), "Visible");
            var designators = AccessTools.DeclaredPropertyGetter(typeof(DesignationCategoryDef), "ResolvedAllowedDesignators");
            if (visible?.ReturnType != typeof(bool) || designators?.ReturnType != typeof(IEnumerable<Designator>))
                return;
            var harmony = new Harmony("local.progressionintegration.architect");
            harmony.Patch(visible, postfix: new HarmonyMethod(typeof(ArchitectAudit), nameof(RecoveryVisibility)));
            harmony.Patch(designators, postfix: new HarmonyMethod(typeof(ArchitectAudit), nameof(RecoveryDesignators)));

            var architect = typeof(MainTabWindow_Architect);
            var tab = AccessTools.TypeByName("RimWorld.ArchitectCategoryTab");
            panelsField = AccessTools.DeclaredField(architect, "desPanelsCached");
            selectedField = AccessTools.DeclaredField(architect, "selectedDesPanel");
            tabDefField = tab == null ? null : AccessTools.DeclaredField(tab, "def");
            var cache = AccessTools.DeclaredMethod(architect, "CacheDesPanels", Type.EmptyTypes);
            var draw = AccessTools.DeclaredMethod(architect, "DoWindowContents", new[] { typeof(Rect) });
            if (cache != null && draw != null && panelsField != null &&
                selectedField?.FieldType == tab && tabDefField?.FieldType == typeof(DesignationCategoryDef))
            {
                harmony.Patch(cache, postfix: new HarmonyMethod(typeof(ArchitectAudit), nameof(AfterCachePanels))
                {
                    priority = Priority.Last
                });
                harmony.Patch(draw, prefix: new HarmonyMethod(typeof(ArchitectAudit), nameof(UpdateRecoveryPanel))
                {
                    priority = Priority.First
                });
            }
        }

        private static void AfterCachePanels(MainTabWindow_Architect __instance)
        {
            detached.Remove(__instance);
            UpdateRecoveryPanel(__instance);
        }

        private static void UpdateRecoveryPanel(MainTabWindow_Architect __instance)
        {
            if (!(panelsField.GetValue(__instance) is IList panels))
                return;

            var state = detached.GetValue(__instance, _ => new DetachedTab());
            if (state.Panel == null)
            {
                for (int i = 0; i < panels.Count; i++)
                {
                    if (panels[i] == null)
                        continue;
                    var def = tabDefField.GetValue(panels[i]) as DesignationCategoryDef;
                    if (def?.defName != RecoveryCategory)
                        continue;
                    state.Panel = panels[i];
                    state.Index = i;
                    break;
                }
            }
            if (state.Panel == null)
                return;

            bool show = HasVisibleRecovery();
            int current = panels.IndexOf(state.Panel);
            if (show && current < 0)
                panels.Insert(Math.Min(state.Index, panels.Count), state.Panel);
            if (!show && current >= 0)
            {
                if (ReferenceEquals(selectedField.GetValue(__instance), state.Panel))
                    selectedField.SetValue(__instance, null);
                panels.RemoveAt(current);
            }
        }

        private static bool HasVisibleRecovery()
        {
            if (IntegrationMod.Settings?.ShowUncategorized != true || Find.CurrentMap == null)
                return false;
            foreach (var command in IncludeRecovered(Array.Empty<Designator>()))
                if (command.Visible)
                    return true;
            return false;
        }

        private static void RecoveryVisibility(DesignationCategoryDef __instance, ref bool __result)
        {
            if (__instance.defName != RecoveryCategory)
                return;
            __result = HasVisibleRecovery();
        }

        private static void RecoveryDesignators(DesignationCategoryDef __instance, ref IEnumerable<Designator> __result)
        {
            if (__instance.defName == RecoveryCategory && IntegrationMod.Settings?.ShowUncategorized == true &&
                Find.CurrentMap != null)
                __result = IncludeRecovered(__result);
        }

        private static IEnumerable<Designator> IncludeRecovered(IEnumerable<Designator> original)
        {
            foreach (var command in original)
                yield return command;
            foreach (var command in Recovered())
                if (isVefHidden?.Invoke(command.PlacingDef) != true &&
                    !IntentionallyDisabled(command.PlacingDef) && !IsTechnical(command.PlacingDef) &&
                    !ExplicitlyHidden(command.PlacingDef, RecoveryCategory) &&
                    !ExplicitlyHidden(command.PlacingDef, command.PlacingDef.GetModExtension<UncategorizedRecoveryExtension>().originalCategory))
                    yield return command;
        }

        private static List<Designator_Build> Recovered()
        {
            if (recovered != null)
                return recovered;
            recovered = new List<Designator_Build>();
            // This extension is only assigned after checking original intent and specialized routes.
            foreach (var def in DefDatabase<ThingDef>.AllDefsListForReading)
                ConsiderRecovery(def);
            foreach (var def in DefDatabase<TerrainDef>.AllDefsListForReading)
                ConsiderRecovery(def);
            return recovered;
        }

        private static void ConsiderRecovery(BuildableDef def)
        {
            var proof = def.GetModExtension<UncategorizedRecoveryExtension>();
            if (string.IsNullOrEmpty(proof?.originalCategory) || def.blueprintDef == null ||
                def.designationCategory != null || def.designatorDropdown != null ||
                isVefHidden?.Invoke(def) == true || IntentionallyDisabled(def) || IsTechnical(def))
                return;
            foreach (var category in DefDatabase<DesignationCategoryDef>.AllDefsListForReading)
                foreach (var command in category.AllResolvedAndIdeoDesignators)
                    if (Includes(command, def))
                        return;
            recovered.Add(new Designator_Build(def));
        }

        private static bool IntentionallyDisabled(BuildableDef def) =>
            transportEnabled?.Invoke() == false && experimentalTransport?.Invoke(def) == true;

        private static bool IsTechnical(BuildableDef def) =>
            def is ThingDef thing && !thing.selectable && !thing.destroyable &&
            thing.building?.isInert == true && thing.building.isEdifice == false;

        private static bool ExplicitlyHidden(BuildableDef def, string category)
        {
            if (string.IsNullOrEmpty(category) || !(categoryOverrides?.GetValue(null) is IDictionary entries))
                return false;
            var entry = entries[category];
            return entry != null && removedBuildables?.GetValue(entry) is List<string> removed &&
                removed.Contains(def.defName);
        }

        private static bool Includes(Designator command, BuildableDef def)
        {
            if (command is Designator_Place place && place.PlacingDef == def)
                return true;
            if (command is Designator_Dropdown group)
                foreach (var child in group.Elements)
                    if (Includes(child, def))
                        return true;
            return false;
        }

        [DebugAction("Progression Integration", "Log architect audit", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        internal static void LogArchitectAudit()
        {
            var options = new List<FloatMenuOption>
            {
                new FloatMenuOption("PI.Architect.Audit.Summary".Translate(), () => RunAudit("summary")),
                new FloatMenuOption("PI.Architect.Audit.Lost".Translate(), () => RunAudit("lost")),
                new FloatMenuOption("PI.Architect.Audit.Candidates".Translate(), () => RunAudit("candidates")),
                new FloatMenuOption("PI.Architect.Audit.Def".Translate(), () => Find.WindowStack.Add(new DefAuditDialog())),
                new FloatMenuOption("PI.Architect.Audit.Full".Translate(), () => RunAudit("all"))
            };
            foreach (string group in Groups)
                options.Add(new FloatMenuOption(("PI.Architect.Group." + group).Translate(), () => RunAudit(group)));
            Find.WindowStack.Add(new FloatMenu(options));
        }

        private static readonly string[] Groups =
        {
            "building", "worktable", "engineering", "transport", "terrain", "ideology", "race", "specialized", "technical"
        };

        private sealed class DefAuditDialog : Window
        {
            private string defName = "";
            public override Vector2 InitialSize => new Vector2(460f, 145f);

            public override void DoWindowContents(Rect rect)
            {
                Widgets.Label(new Rect(0f, 0f, rect.width, 25f), "PI.Architect.Audit.Def".Translate());
                defName = Widgets.TextField(new Rect(0f, 28f, rect.width, 28f), defName);
                if (Widgets.ButtonText(new Rect(0f, 62f, rect.width, 28f), "PI.Architect.Audit.Log".Translate()))
                {
                    if (!string.IsNullOrWhiteSpace(defName))
                        RunAudit("def", defName.Trim());
                    Close();
                }
            }
        }

        private static void RunAudit(string mode, string requested = null)
        {
            var categoryPaths = new Dictionary<BuildableDef, Route>();
            int specializedCommands = 0;
            foreach (var category in DefDatabase<DesignationCategoryDef>.AllDefsListForReading)
            {
                var path = GetPath(category);
                foreach (var command in category.AllResolvedAndIdeoDesignators)
                    AddRoute(categoryPaths, command, path, false, ref specializedCommands);
                if (category.defName == RecoveryCategory && IntegrationMod.Settings?.ShowUncategorized == true)
                    foreach (var command in IncludeRecovered(Array.Empty<Designator>()))
                        AddRoute(categoryPaths, command, path, false, ref specializedCommands);
            }

            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            var report = new StringBuilder("[Progression Integration] Architect audit\n");
            report.AppendLine("defName,label,packageId,defType,group,originalCategory,resolvedCategory,dropdown,path,structural,visibleNow,godMode,researchReady,requires,classification,reason,proposedCategory");
            var ideologyPaths = IdeologyPaths();
            foreach (var def in DefDatabase<ThingDef>.AllDefsListForReading)
            {
                if (def.category == ThingCategory.Building || def.blueprintDef != null ||
                    def.designationCategory != null || categoryPaths.ContainsKey(def))
                    Append(report, counts, categoryPaths, ideologyPaths, def, mode, requested);
            }
            foreach (var def in DefDatabase<TerrainDef>.AllDefsListForReading)
            {
                if (def.blueprintDef != null || def.designationCategory != null || categoryPaths.ContainsKey(def))
                    Append(report, counts, categoryPaths, ideologyPaths, def, mode, requested);
            }

            int total = 0;
            var summary = new StringBuilder("[Progression Integration] Architect audit totals");
            foreach (var entry in counts)
            {
                total += entry.Value;
                summary.Append(' ').Append(entry.Key).Append('=').Append(entry.Value);
            }
            int restored = 0;
            if (IntegrationMod.Settings?.ShowUncategorized == true)
                foreach (var command in IncludeRecovered(Array.Empty<Designator>()))
                    restored++;
            summary.Append(" checked=").Append(total).Append(" specializedUnmapped=").Append(specializedCommands)
                .Append(" confirmedLost=").Append(Recovered().Count)
                .Append(" restored=").Append(restored);
            if (mode != "summary")
                summary.AppendLine().Append(report);
            DiagnosticReports.Write("building-menu", summary.ToString());
        }

        private sealed class Route
        {
            internal string Path;
            internal bool Dropdown;
            internal bool Specialized;
            internal bool Visible;
            internal bool Connected;
        }

        private static (string path, bool connected) GetPath(DesignationCategoryDef category)
        {
            var seen = new HashSet<DesignationCategoryDef>();
            var labels = new List<string>();
            for (var current = category; current != null;)
            {
                if (!seen.Add(current))
                    return ("", false);
                labels.Add(current.defName);
                DesignationCategoryDef parent = null;
                if (parentField != null && current.modExtensions != null)
                {
                    foreach (var extension in current.modExtensions)
                    {
                        if (!parentField.DeclaringType.IsInstanceOfType(extension))
                            continue;
                        parent = parentField.GetValue(extension) as DesignationCategoryDef;
                        if (parent == null || DefDatabase<DesignationCategoryDef>.GetNamedSilentFail(parent.defName) != parent)
                            return ("", false);
                        break;
                    }
                }
                current = parent;
            }
            labels.Reverse();
            return (string.Join(" / ", labels), true);
        }

        private static void AddRoute(Dictionary<BuildableDef, Route> paths, Designator command,
            (string path, bool connected) path, bool dropdown, ref int specializedCommands)
        {
            if (command is Designator_Dropdown group)
            {
                foreach (var child in group.Elements)
                    AddRoute(paths, child, path, true, ref specializedCommands);
                return;
            }
            if (!(command is Designator_Place place) || place.PlacingDef == null)
            {
                specializedCommands++;
                return;
            }
            bool visible = command.Visible;
            if (paths.TryGetValue(place.PlacingDef, out var previous) &&
                ((previous.Connected && !path.connected) || (previous.Visible && !visible && previous.Connected == path.connected)))
                return;
            paths[place.PlacingDef] = new Route
            {
                Path = path.path,
                Connected = path.connected,
                Dropdown = dropdown,
                Specialized = command.GetType() != typeof(Designator_Build),
                Visible = visible
            };
        }

        private static Dictionary<BuildableDef, string> IdeologyPaths()
        {
            var paths = new Dictionary<BuildableDef, string>();
            if (!ModsConfig.IdeologyActive)
                return paths;
            foreach (var meme in DefDatabase<MemeDef>.AllDefsListForReading)
                Add(meme.addDesignators, "meme", meme.defName);
            foreach (var style in DefDatabase<StyleCategoryDef>.AllDefsListForReading)
                Add(style.addDesignators, "style", style.defName);
            return paths;

            void Add(IEnumerable<BuildableDef> definitions, string kind, string name)
            {
                if (definitions == null)
                    return;
                foreach (var def in definitions)
                {
                    if (def == null)
                        continue;
                    string entry = kind + ":" + name;
                    paths[def] = paths.TryGetValue(def, out var previous) ? previous + "|" + entry : entry;
                }
            }
        }

        private static void Append(StringBuilder report, Dictionary<string, int> counts,
            Dictionary<BuildableDef, Route> paths, Dictionary<BuildableDef, string> ideologyPaths,
            BuildableDef def, string mode, string requested)
        {
            paths.TryGetValue(def, out var route);
            string classification, reason;
            var proof = def.GetModExtension<UncategorizedRecoveryExtension>();
            if (isVefHidden?.Invoke(def) == true)
                (classification, reason) = ("excluded", "VEF hidden designator");
            else if (IntentionallyDisabled(def))
                (classification, reason) = ("excluded", "AB2 Vehicles experimental transport disabled");
            else if (IsTechnical(def))
                (classification, reason) = ("excluded", "non-selectable indestructible inert non-edifice");
            else if (ExplicitlyHidden(def, def.designationCategory?.defName ?? proof?.originalCategory))
                (classification, reason) = ("excluded", "explicit Better Architect edit-mode removal");
            else if (route?.Path == RecoveryCategory)
                (classification, reason) = ("restored", "confirmed lost default route");
            else if (route?.Connected == true)
            {
                classification = route.Specialized ? "specialized" : route.Dropdown ? "dropdown" : "assigned";
                reason = route.Visible ? "" : "command hidden by current map, research or mod rules";
            }
            else if (ideologyPaths.TryGetValue(def, out string conditional))
                (classification, reason) = ("conditional", "source addDesignators: " + conditional);
            else if (def.blueprintDef == null)
                (classification, reason) = ("excluded", "no standard construction blueprint");
            else
                (classification, reason) = ("candidate", def.canGenerateDefaultDesignator ?
                    "no connected designator recorded" : "source disables default designator; inspect custom placement");

            counts.TryGetValue(classification, out int count);
            counts[classification] = count + 1;
            string group = GroupOf(def, route);
            if (!(mode == "all" || mode == group ||
                (mode == "lost" && classification == "restored") ||
                (mode == "candidates" && classification == "candidate" &&
                    (group == "building" || group == "engineering" || group == "worktable")) ||
                (mode == "def" && def.defName.Equals(requested, StringComparison.OrdinalIgnoreCase))))
                return;
            var requirements = new List<string>();
            bool researchReady = true;
            if (def.researchPrerequisites != null)
                foreach (var project in def.researchPrerequisites)
                {
                    bool finished = project.IsFinished;
                    researchReady &= finished;
                    requirements.Add(project.defName + (finished ? "=finished" : "=unfinished"));
                }
            string resolved = def.designationCategory?.defName;
            Csv(report, def.defName, def.label, def.modContentPack?.PackageId, def.GetType().Name, group,
                proof?.originalCategory ?? (def.defName == "SolarGenerator" ? "Power" : ""), resolved, def.designatorDropdown?.defName,
                route?.Path, (route?.Connected == true).ToString(), route?.Visible.ToString(),
                DebugSettings.godMode.ToString(), researchReady.ToString(), string.Join("|", requirements), classification, reason,
                proof?.proposedCategory ?? (def.defName == "SolarGenerator" ? "Power" : ""));
        }

        private static string GroupOf(BuildableDef def, Route route)
        {
            if (def is TerrainDef) return "terrain";
            if (!(def is ThingDef thing) || thing.blueprintDef == null || IsTechnical(def)) return "technical";
            if (thing.GetType().FullName == "Vehicles.VehicleBuildDef" ||
                thing.modContentPack?.PackageId == "drati.ab2vehicles") return "transport";
            if (route?.Specialized == true) return "specialized";
            string package = thing.modContentPack?.PackageId ?? "";
            string category = thing.designationCategory?.defName ?? "";
            if (category == "Ideology" || package == "ludeon.rimworld.ideology") return "ideology";
            if (category == "PI_Races" || category.StartsWith("PI_Milira", StringComparison.Ordinal) ||
                (route?.Path?.StartsWith("PI_Races", StringComparison.Ordinal) ?? false)) return "race";
            if (thing.thingClass != null && typeof(Building_WorkTable).IsAssignableFrom(thing.thingClass)) return "worktable";
            if (category == "Power" || (thing.comps?.Exists(comp =>
                comp.compClass != null && typeof(CompPower).IsAssignableFrom(comp.compClass)) ?? false)) return "engineering";
            return "building";
        }

        private static void Csv(StringBuilder output, params string[] values)
        {
            for (int i = 0; i < values.Length; i++)
            {
                if (i != 0)
                    output.Append(',');
                output.Append('"').Append((values[i] ?? "").Replace("\r", " ").Replace("\n", " ").Replace("\"", "\"\"")).Append('"');
            }
            output.AppendLine();
        }
    }
}


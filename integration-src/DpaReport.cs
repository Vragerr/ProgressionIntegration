using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace ProgressionIntegration
{
    internal sealed class DpaContract
    {
        internal const string Package = "dubwise.dubsperformanceanalyzer.steam";
        private static DpaContract bound;
        private static string unavailable;
        private readonly Type windowType;
        private readonly FieldInfo tabEntries, firstOpen, enginePatched, profiling, entryName, entryCategory,
            loading, patched, profileKey, profileLabel, profileMethod, profileType, guiEntry, guiTab, guiCategory, guiProfiler,
            savedPatchesTick, savedPatchesUpdate;
        private readonly MethodInfo initialize, setActive, collect, spikes, preOpen;
        internal readonly Action<string> Select;
        internal readonly Action Cleanup, ResetSamples, StopNative;
        internal readonly Func<bool> Cleaning, IsPaused;
        internal readonly Action<bool> Pause;
        internal readonly Func<int> SampleCount;
        private readonly MethodInfo profiles, tabs;
        internal readonly MethodInfo RootUpdate, AddWindow, PatchWorker, JobGiverName;
        internal readonly FieldInfo WorkerEntry;
        internal bool IsAnalyzerWindow(Window window) => windowType.IsInstanceOfType(window);

        internal sealed record Category(object Entry, string Name, string Group)
        {
            internal string Unit => Group == "Tick" ? "tick" : "frame";
        }

        internal static DpaContract Get()
        {
            if (bound != null || unavailable != null || !ModsConfig.IsActive(Package))
                return bound;
            try { return bound = new DpaContract(); }
            catch (Exception error)
            {
                unavailable = error.GetBaseException().Message;
                IntegrationStatus.NoteFailure("DPA report", "native contract", error);
                return null;
            }
        }

        private DpaContract()
        {
            windowType = AccessTools.TypeByName("Analyzer.Window_Analyzer") ?? throw new TypeLoadException("DPA window");
            var asm = windowType.Assembly;
            Type Get(string shortName) => asm.GetType("Analyzer.Profiling." + shortName, true);
            var controller = Get("GUIController");
            var analyzer = Get("Analyzer");
            var entry = Get("Entry");
            var profiler = Get("Profiler");
            FieldInfo Field(Type type, string name, Type expected = null)
            {
                var field = AccessTools.DeclaredField(type, name);
                if (field == null || expected != null && field.FieldType != expected)
                    throw new MissingFieldException(type.FullName, name);
                return field;
            }
            MethodInfo Method(Type type, string name, Type returns, params Type[] parameters)
            {
                var method = AccessTools.DeclaredMethod(type, name, parameters);
                if (method == null || returns != null && method.ReturnType != returns)
                    throw new MissingMethodException(type.FullName, name);
                return method;
            }
            T Bind<T>(Type type, string name, Type returns, params Type[] parameters) where T : Delegate =>
                Method(type, name, returns, parameters).CreateDelegate<T>();

            tabEntries = Field(Get("Tab"), "entries");
            tabs = Method(controller, "get_Tabs", null);
            entryName = Field(entry, "name", typeof(string));
            entryCategory = Field(entry, "category", Get("Category"));
            loading = Field(entry, "isLoading", typeof(bool));
            patched = Field(entry, "isPatched", typeof(bool));
            initialize = Method(windowType, "LoadEntries", typeof(void));
            firstOpen = Field(windowType, "firstOpen", typeof(bool));
            enginePatched = Field(asm.GetType("Analyzer.Modbase", true), "isPatched", typeof(bool));
            profiling = Field(analyzer, "currentlyProfiling", typeof(bool));
            preOpen = Method(windowType, "PreOpen", typeof(void));
            var settings = asm.GetType("Analyzer.Settings", true);
            savedPatchesTick = Field(settings, "SavedPatches_Tick");
            savedPatchesUpdate = Field(settings, "SavedPatches_Update");
            if (!savedPatchesTick.IsStatic || !savedPatchesUpdate.IsStatic || savedPatchesTick.FieldType.IsValueType ||
                savedPatchesUpdate.FieldType.IsValueType)
                throw new InvalidOperationException("DPA saved patch settings changed.");
            var end = Bind<Action>(analyzer, "EndProfiling", typeof(void));
            var reset = Bind<Action>(controller, "ResetToSettings", typeof(void));
            StopNative = () => { end(); reset(); };
            setActive = Method(entry, "SetActive", typeof(void), typeof(bool));
            Select = Bind<Action<string>>(controller, "SwapToEntry", typeof(void), typeof(string));
            Cleanup = Bind<Action>(analyzer, "Cleanup", typeof(void));
            ResetSamples = Bind<Action>(controller, "ResetProfilers", typeof(void));
            Cleaning = Bind<Func<bool>>(analyzer, "get_CurrentlyCleaningUp", typeof(bool));
            IsPaused = Bind<Func<bool>>(analyzer, "get_CurrentlyPaused", typeof(bool));
            Pause = Bind<Action<bool>>(analyzer, "set_CurrentlyPaused", typeof(void), typeof(bool));
            SampleCount = Bind<Func<int>>(analyzer, "get_GetCurrentLogCount", typeof(int));
            guiEntry = Field(controller, "currentEntry", entry);
            guiCategory = Field(controller, "currentCategory", Get("Category"));
            guiTab = Field(controller, "currentTab");
            guiProfiler = Field(controller, "currentProfiler", profiler);
            profiles = Method(Get("ProfileController"), "get_Profiles", null);
            profileKey = Field(profiler, "key", typeof(string));
            profileLabel = Field(profiler, "label", typeof(string));
            profileMethod = Field(profiler, "meth");
            profileType = Field(profiler, "type", typeof(Type));
            var d = typeof(double).MakeByRefType();
            var f = typeof(float).MakeByRefType();
            collect = Method(profiler, "CollectStatistics", typeof(void), typeof(int), d, d, d, f, f);
            spikes = Method(profiler, "FindSpikes", typeof(int), typeof(int), typeof(string),
                typeof(string).MakeByRefType(), typeof(int).MakeByRefType());
            RootUpdate = Method(typeof(Root), "Update", typeof(void));
            AddWindow = Method(typeof(WindowStack), "Add", typeof(void), typeof(Window));
            PatchWorker = analyzer.GetNestedTypes(BindingFlags.NonPublic)
                .SelectMany(t => t.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
                .Single(m => m.Name == "<PatchEntry>b__0" && m.ReturnType == typeof(void) &&
                    m.GetParameters().Length == 0 && AccessTools.DeclaredField(m.DeclaringType, "entry")?.FieldType == entry);
            WorkerEntry = Field(PatchWorker.DeclaringType, "entry", entry);
            var jobGivers = asm.GetType("Analyzer.Profiling.H_JobGivers");
            JobGiverName = jobGivers == null ? null : AccessTools.DeclaredMethod(jobGivers, "GetName",
                new[] { typeof(Verse.AI.ThinkNode_JobGiver), typeof(Pawn) });
            if (JobGiverName?.IsStatic != true || JobGiverName.ReturnType != typeof(string))
                JobGiverName = null;
            if (!typeof(IEnumerable).IsAssignableFrom(profiles.ReturnType) ||
                !typeof(IDictionary).IsAssignableFrom(tabEntries.FieldType) ||
                !typeof(IEnumerable).IsAssignableFrom(tabs.ReturnType) || !typeof(Window).IsAssignableFrom(windowType))
                throw new InvalidOperationException("DPA collections changed.");
        }

        internal bool CanStart => !Cleaning() && !(bool)profiling.GetValue(null) && !(bool)enginePatched.GetValue(null);

        internal Category[] Categories()
        {
            if ((bool)firstOpen.GetValue(null))
            {
                initialize.Invoke(null, null);
                firstOpen.SetValue(null, false);
            }
            // Window_Analyzer.LoadEntries registers attributed built-ins straight in Tab.entries.
            // GUIController.EntryByName also resolves names from exactly these dictionaries.
            return DpaReport.ReadCategories((IEnumerable)tabs.Invoke(null, null), tab => (IDictionary)tabEntries.GetValue(tab),
                entry => new Category(entry, (string)entryName.GetValue(entry), entryCategory.GetValue(entry).ToString()),
                category => category.Name, category => category.Group);
        }

        internal void CompletePatch(Category c) => loading.SetValue(c.Entry, false);
        internal bool Patched(Category c) => (bool)patched.GetValue(c.Entry);
        internal void SetActive(Category c, bool value) => setActive.Invoke(c.Entry, new object[] { value });
        internal void StartNative()
        {
            var tick = savedPatchesTick.GetValue(null);
            var update = savedPatchesUpdate.GetValue(null);
            try
            {
                // Native PreOpen reapplies saved custom profiles. The recorder owns one category.
                savedPatchesTick.SetValue(null, null);
                savedPatchesUpdate.SetValue(null, null);
                preOpen.Invoke(Activator.CreateInstance(windowType), null);
            }
            finally
            {
                savedPatchesTick.SetValue(null, tick);
                savedPatchesUpdate.SetValue(null, update);
            }
        }
        internal object[] SaveUi() => new[] { guiEntry.GetValue(null), guiTab.GetValue(null),
            guiCategory.GetValue(null), guiProfiler.GetValue(null), IsPaused() };
        internal void RestoreUi(object[] state)
        {
            guiEntry.SetValue(null, state[0]);
            guiTab.SetValue(null, state[1]);
            guiCategory.SetValue(null, state[2]);
            guiProfiler.SetValue(null, state[3]);
            Pause((bool)state[4]);
        }

        internal List<DpaReport.Row> Read(Category category, int samples, Dictionary<Assembly, string> owners)
        {
            var rows = new List<DpaReport.Row>();
            if (samples < 1)
                return rows;
            var statArgs = new object[] { samples, 0d, 0d, 0d, 0f, 0f };
            var spikeArgs = new object[] { samples, category.Unit, null, 0 };
            bool spikeTextUnavailable = false;
            // The installed Profiles container is concurrent; samples are read on the game thread while paused.
            foreach (var item in (IEnumerable)profiles.Invoke(null, null))
            {
                var p = item.GetType().GetProperty("Value")?.GetValue(item);
                if (p == null) continue;
                collect.Invoke(p, statArgs);
                double average = (double)statArgs[1], max = (double)statArgs[2], total = (double)statArgs[3];
                float calls = (float)statArgs[4];
                if (calls == 0 && total == 0)
                    continue;
                int? spikeCount = null;
                if (!spikeTextUnavailable)
                    try
                    {
                        spikes.Invoke(p, spikeArgs);
                        spikeCount = (int)spikeArgs[3];
                    }
                    catch (TargetInvocationException) { spikeTextUnavailable = true; }
                var method = profileMethod.GetValue(p) as MethodBase;
                var type = method?.DeclaringType ?? profileType.GetValue(p) as Type;
                var assembly = type?.Assembly;
                string methodName = method == null ? null : type?.FullName + "." + method;
                string label = (string)profileLabel.GetValue(p), key = (string)profileKey.GetValue(p);
                var patches = method == null ? null : Harmony.GetPatchInfo(method);
                string[] harmonyOwners = patches?.Owners.OrderBy(v => v, StringComparer.Ordinal).ToArray() ?? Array.Empty<string>();
                string flag = !double.IsFinite(average) || !double.IsFinite(max) || !double.IsFinite(total) ||
                    !float.IsFinite(calls) || average < 0 || max < 0 || total < 0 || calls < 0 ? "invalid" :
                    (label + key + methodName).Contains("HarmonyIdentityMap", StringComparison.OrdinalIgnoreCase) ||
                    (label + key + methodName).Contains("WorldPathGrid", StringComparison.OrdinalIgnoreCase)
                    ? "check_attribution" : method == null ? "method_unresolved" : "";
                if (calls > 0 && calls < 10)
                    flag = (flag.Length == 0 ? "" : flag + ";") + "low_call_count";
                rows.Add(new DpaReport.Row(label, key, methodName, assembly?.GetName().Name,
                    assembly == typeof(Thing).Assembly ? "ludeon.rimworld" :
                    assembly != null && owners.TryGetValue(assembly, out var owner) ? owner : null, harmonyOwners,
                    Finite(average), Finite(max), Finite(total), Finite(calls),
                    calls > 0 ? Finite(total * 1000 / calls) : null, spikeCount, spikeCount == null ? (flag.Length == 0 ? "spikes_unavailable" : flag + ";spikes_unavailable") : flag));
            }
            return rows;
        }

        private static double? Finite(double number) => double.IsFinite(number) ? number : null;
    }

}

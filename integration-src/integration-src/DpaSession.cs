using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace ProgressionIntegration
{
    internal sealed class DpaSession
    {
        private const string Owner = "local.progressionintegration.dpa-report";
        private static DpaSession active;
        private static readonly Harmony Hooks = new Harmony(Owner);
        private static Task<string> writing;
        private static bool writingPartial;
        private static readonly int[] Durations = { 5, 10, 15, 30, 60 };
        private static string status;
        private readonly DpaContract api;
        private readonly DpaContract.Category[] queue;
        private readonly int duration;
        private readonly Game game;
        private readonly object[] originalUi;
        private readonly Dictionary<Assembly, string> owners = new();
        private readonly DpaReport.ModVersion[] mods;
        private readonly Dictionary<string, object> settings;
        private readonly List<DpaReport.Stage> stages = new();
        private readonly HashSet<string> speeds = new();
        private readonly string startedUtc = DateTime.UtcNow.ToString("O");
        private int index, ticks, frames, lastTick, lastFrame;
        private long lastTime;
        private double elapsed;
        private bool collecting, paused = true, finishing;
        private volatile bool patchFinished;
        private int namingFallbacks;
        private bool save, failedStage;
        private Map map;
        private int? floors;
        private DpaContract.Category CurrentCategory => queue[index];

        internal static bool Running => active != null;
        internal static string Progress => active == null ? status : active.finishing ? "PI.DPA.Finishing".Translate().ToString() :
            $"{active.index + 1}/{active.queue.Length}  {active.CurrentCategory.Name}  {active.elapsed:F1}/{active.duration} s";

        internal static void Open()
        {
            var api = DpaContract.Get();
            if (api == null)
            {
                Messages.Message("PI.DPA.Unavailable".Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }
            try { Find.WindowStack.Add(new DpaReportWindow(api, api.Categories())); }
            catch (Exception error) { RecordError(error); }
        }

        internal static bool Start(DpaContract api, DpaContract.Category[] categories, int seconds)
        {
            if (categories.Length == 0 || Running || writing != null ||
                Current.ProgramState != ProgramState.Playing || !api.CanStart)
            {
                status = "PI.DPA.Busy".Translate();
                return false;
            }
            try
            {
                active = new DpaSession(api, categories, seconds);
                Hooks.Patch(api.AddWindow, prefix: new HarmonyMethod(typeof(DpaSession), nameof(GuardOpen)));
                Hooks.Patch(api.PatchWorker, postfix: new HarmonyMethod(typeof(DpaSession), nameof(OnPatchFinished)));
                if (api.JobGiverName != null)
                    Hooks.Patch(api.JobGiverName, finalizer: new HarmonyMethod(typeof(DpaSession), nameof(JobGiverLabelFallback)));
                // This early gate runs before the normal Root update and the game draws its next frame.
                Hooks.Patch(api.RootUpdate, prefix: new HarmonyMethod(typeof(DpaSession), nameof(Tick)));
                active.api.StartNative();
                active.Select();
                Notify("PI.DPA.Started".Translate(categories.Length));
                return true;
            }
            catch (Exception error)
            {
                active?.Finish(false, notifyCancellation: false);
                RecordError(error);
                return false;
            }
        }

        private DpaSession(DpaContract api, DpaContract.Category[] categories, int seconds)
        {
            this.api = api;
            queue = categories;
            duration = seconds;
            game = Current.Game;
            originalUi = api.SaveUi();
            mods = LoadedModManager.RunningModsListForReading.Select(mod =>
            {
                foreach (var asm in mod.assemblies.loadedAssemblies)
                    owners.TryAdd(asm, mod.PackageId);
                return new DpaReport.ModVersion(mod.PackageId,
                    ModLister.GetModWithIdentifier(mod.PackageId, false)?.ModVersion);
            }).ToArray();
            settings = SnapshotSettings();
        }

        private static bool GuardOpen(Window __0)
        {
            if (active == null || !active.api.IsAnalyzerWindow(__0))
                return true;
            Messages.Message("PI.DPA.Busy".Translate(), MessageTypeDefOf.RejectInput, false);
            return false;
        }

        private static void OnPatchFinished(object __instance)
        {
            var session = active;
            if (session == null)
                return;
            var category = session.CurrentCategory;
            if (ReferenceEquals(category.Entry, session.api.WorkerEntry.GetValue(__instance)))
            {
                // In the installed DPA the failed worker path leaves isLoading set.
                session.api.CompletePatch(category);
                session.patchFinished = true;
            }
        }

        private static Exception JobGiverLabelFallback(Verse.AI.ThinkNode_JobGiver __0, Pawn __1,
            ref string __result, Exception __exception)
        {
            var session = active;
            if (session == null || __exception is not NullReferenceException)
                return __exception;
            // Only DPA's label builder is recovered. JobGiver still executes normally.
            System.Threading.Interlocked.Increment(ref session.namingFallbacks);
            __result = (__0?.GetType().Name ?? "JobGiver") + " / " + (__1?.kindDef?.defName ?? "unknown pawn kind");
            return null;
        }

        private void Select()
        {
            api.Pause(true);
            api.ResetSamples();
            patchFinished = api.Patched(CurrentCategory);
            api.Select(CurrentCategory.Name);
            collecting = false;
            paused = true;
            map = Find.CurrentMap;
            floors = ReadFloors(map);
            ticks = frames = 0;
            elapsed = 0;
            speeds.Clear();
            namingFallbacks = 0;
            lastTime = Stopwatch.GetTimestamp();
            lastTick = Find.TickManager.TicksGame;
            lastFrame = Time.frameCount;
        }

        private static void Tick()
        {
            var session = active;
            if (session == null)
            {
                PollWrite();
                return;
            }
            try { session.Update(); }
            catch (Exception error)
            {
                if (active == session)
                    session.Finish(session.stages.Count > 0, notifyCancellation: false, incomplete: true);
                RecordError(error);
            }
        }

        private void Update()
        {
            if (Current.Game != game || Current.ProgramState != ProgramState.Playing)
            {
                finishing = true;
                save = false;
            }
            if (!patchFinished)
                return;
            if (finishing)
            {
                if (save && collecting)
                    Capture(true);
                Finish(save);
                return;
            }
            if (!api.Patched(CurrentCategory))
            {
                failedStage = true;
                Capture(false, "patch_failed");
                Advance();
                return;
            }
            int tick = Find.TickManager.TicksGame, frame = Time.frameCount;
            long time = Stopwatch.GetTimestamp();
            if (collecting && !paused)
            {
                elapsed += (time - lastTime) / (double)Stopwatch.Frequency;
                ticks += Math.Max(0, tick - lastTick);
                frames += Math.Max(0, frame - lastFrame);
            }
            lastTime = time;
            lastTick = tick;
            lastFrame = frame;
            if (elapsed >= duration)
            {
                Capture(false);
                Advance();
                return;
            }

            var manager = Find.TickManager;
            bool nextPaused = manager.Paused;
            if (!collecting || nextPaused != paused)
            {
                api.Pause(nextPaused);
                api.SetActive(CurrentCategory, !nextPaused);
            }
            if (!nextPaused)
                speeds.Add(manager.CurTimeSpeed.ToString());
            paused = nextPaused;
            collecting = true;
        }

        private void Capture(bool partial, string error = null)
        {
            api.Pause(true);
            api.SetActive(CurrentCategory, false);
            int nativeSamples = api.SampleCount();
            var activeMap = Find.CurrentMap;
            string sampleFlag = error ?? (nativeSamples == 0 ? "no_native_samples" :
                (CurrentCategory.Unit == "tick" ? ticks : frames) > nativeSamples + 1 ? "native_window_shorter_than_session" : "");
            if (nativeSamples > 0 && (nativeSamples < 100 || elapsed < duration))
                sampleFlag = (sampleFlag.Length == 0 ? "" : sampleFlag + ";") + "short_sample";
            if (error == null && nativeSamples == 0)
                failedStage = true;
            if (activeMap != map)
                sampleFlag = sampleFlag.Length == 0 ? "map_changed" : sampleFlag + ";map_changed";
            if (namingFallbacks != 0)
                sampleFlag = (sampleFlag.Length == 0 ? "" : sampleFlag + ";") + "jobgiver_label_fallback=" + namingFallbacks;
            var rows = api.Read(CurrentCategory, nativeSamples, owners);
            if (nativeSamples > 0 && rows.Count == 0)
                sampleFlag = (sampleFlag.Length == 0 ? "" : sampleFlag + ";") + "no_profile_rows";
            stages.Add(new DpaReport.Stage(CurrentCategory.Name, CurrentCategory.Group, CurrentCategory.Unit,
                nativeSamples, ticks, frames, elapsed, elapsed > 0 ? ticks / elapsed : 0,
                elapsed > 0 ? frames / elapsed : 0, string.Join(";", speeds.OrderBy(x => x)), partial || error != null || nativeSamples == 0,
                map?.Size.x ?? 0, map?.Size.z ?? 0, floors, map?.mapPawns?.AllPawnsSpawned.Count ?? 0, sampleFlag,
                rows));
        }

        private void Advance()
        {
            string next = index + 1 < queue.Length ? queue[index + 1].Name : "PI.DPA.NoNext".Translate().ToString();
            Notify("PI.DPA.StageEnded".Translate(CurrentCategory.Name, index + 1, queue.Length, next));
            if (index + 1 == queue.Length)
                Finish(true);
            else
            {
                index++;
                Select();
            }
        }

        internal static void RequestStop(bool savePartial)
        {
            if (active != null)
            {
                active.save = savePartial;
                active.finishing = true;
            }
        }

        private void Finish(bool export, bool notifyCancellation = true, bool incomplete = false)
        {
            try
            {
                try
                {
                    api.Pause(true);
                    if (api.Patched(CurrentCategory))
                        api.SetActive(CurrentCategory, false);
                }
                finally
                {
                    try { api.StopNative(); }
                    finally
                    {
                        try { api.Cleanup(); }
                        finally { api.RestoreUi(originalUi); }
                    }
                }
            }
            catch (Exception error)
            {
                incomplete = true;
                RecordError(error);
            }
            finally
            {
                active = null;
                Hooks.Unpatch(api.AddWindow, HarmonyPatchType.Prefix, Owner);
                Hooks.Unpatch(api.PatchWorker, HarmonyPatchType.Postfix, Owner);
                if (api.JobGiverName != null)
                    Hooks.Unpatch(api.JobGiverName, HarmonyPatchType.Finalizer, Owner);
            }

            if (export && stages.Count > 0)
            {
                writingPartial = incomplete || failedStage || finishing || stages.Count != queue.Length;
                try
                {
                    writing = DpaReport.Write(new DpaReport.Export(VersionControl.CurrentVersionStringWithRev,
                        mods.FirstOrDefault(m => m.PackageId == DpaContract.Package)?.Version,
                        startedUtc, writingPartial, mods, settings, stages));
                    status = "PI.DPA.Writing".Translate();
                }
                catch (Exception error)
                {
                    Hooks.Unpatch(api.RootUpdate, HarmonyPatchType.Prefix, Owner);
                    RecordError(error);
                }
            }
            else
            {
                Hooks.Unpatch(api.RootUpdate, HarmonyPatchType.Prefix, Owner);
                if (notifyCancellation && !incomplete)
                {
                    status = "PI.DPA.Cancelled".Translate();
                    Notify(status);
                }
            }
        }

        // Root.Update remains patched only until the background write has finished.
        private static void PollWrite()
        {
            if (writing?.IsCompleted != true)
                return;
            var completed = writing;
            writing = null;
            Hooks.UnpatchAll(Owner);
            if (completed.IsCompletedSuccessfully)
            {
                status = completed.Result;
                Notify((writingPartial ? "PI.DPA.PartialSaved" : "PI.DPA.Saved").Translate());
            }
            else
                RecordError(completed.Exception?.GetBaseException() ?? new IOException("DPA report write failed"));
        }

        private static void Notify(string message) => Messages.Message(message, MessageTypeDefOf.NeutralEvent, false);

        private static void RecordError(Exception error)
        {
            status = "PI.DPA.Failed".Translate(error.GetBaseException().Message);
            Messages.Message(status, MessageTypeDefOf.RejectInput, false);
            IntegrationStatus.NoteFailure("DPA report", "session", error);
        }

        private static Dictionary<string, object> SnapshotSettings()
        {
            var result = new Dictionary<string, object>();
            Capture("PI", IntegrationMod.Settings);
            var ab = AccessTools.TypeByName("AASB2ExtendedCompatibility.CompatibilityStatus");
            if (ab != null)
                Capture("AASB2", AccessTools.PropertyGetter(ab, "FloorSettings")?.Invoke(null, null)
                    ?? AccessTools.Field(ab, "FloorSettings")?.GetValue(null));
            return result;

            void Capture(string name, object value)
            {
                if (value == null) return;
                foreach (var f in value.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public))
                    if (f.FieldType == typeof(bool) || f.FieldType == typeof(int) || f.FieldType == typeof(float))
                    {
                        var item = f.GetValue(value);
                        if (item is not float number || float.IsFinite(number))
                            result[name + "." + f.Name] = item;
                    }
            }
        }

        private static int? ReadFloors(Map map)
        {
            if (map == null) return null;
            if (!ModsConfig.IsActive("astryl.asabovesobelow2")) return 1;
            var type = AccessTools.TypeByName("AsAboveSoBelow.ABBands");
            var comp = type == null ? null : AccessTools.DeclaredMethod(type, "CompOf", new[] { typeof(Map) })?.Invoke(null, new object[] { map });
            if (comp == null) return null;
            var exists = AccessTools.DeclaredMethod(comp.GetType(), "BandExists", new[] { typeof(int) });
            if (exists?.ReturnType != typeof(bool)) return null;
            // Publish only the bounded value from the actual packed-layout descriptor.
            var size = AccessTools.DeclaredField(comp.GetType(), "bandCount");
            if (size?.FieldType != typeof(int)) return null;
            int count = (int)size.GetValue(comp);
            if (count < 1 || count > 128) return null;
            return Enumerable.Range(0, count).Count(i => (bool)exists.Invoke(comp, new object[] { i }));
        }

        private sealed class DpaReportWindow : Window
        {
            private readonly DpaContract api;
            private readonly DpaContract.Category[] categories;
            private readonly bool[] selected;
            private Vector2 scroll;
            private int duration = 10;
            public override Vector2 InitialSize => new(570, 600);

            internal DpaReportWindow(DpaContract api, DpaContract.Category[] categories)
            {
                this.api = api;
                this.categories = categories;
                selected = new bool[categories.Length];
                for (int i = 0; i < selected.Length; i++)
                    selected[i] = categories[i].Name.Replace(" ", "").Contains("HarmonyPatches", StringComparison.OrdinalIgnoreCase);
                doCloseX = true;
            }

            private static bool IsTpsCategory(DpaContract.Category category)
            {
                if (category.Group is "Tick" or "Patches")
                    return true;
                var type = category.Entry.GetType();
                var profiler = AccessTools.DeclaredField(type, "type")?.GetValue(category.Entry) as Type;
                var name = (profiler?.Name ?? category.Name).Replace(" ", "").Replace("_", "");
                return new[] { "Pathfind", "WorkGiver", "JobGiver", "JobDriver", "ThinkNode" }
                    .Any(part => name.Contains(part, StringComparison.OrdinalIgnoreCase));
            }

            public override void DoWindowContents(Rect rect)
            {
                var layout = new Listing_Standard();
                layout.Begin(rect);
                layout.Label("PI.DPA.Title".Translate());
                layout.Label(Progress ?? "PI.DPA.Hint".Translate().ToString());
                if (Running)
                {
                    if (layout.ButtonText("PI.DPA.Stop".Translate())) RequestStop(true);
                    if (layout.ButtonText("PI.DPA.Cancel".Translate())) RequestStop(false);
                }
                else
                {
                    foreach (int value in Durations)
                        if (layout.RadioButton("PI.DPA.Duration".Translate(value), duration == value))
                            duration = value;
                    if (layout.ButtonText("PI.DPA.TpsPreset".Translate()))
                        for (int i = 0; i < selected.Length; i++)
                            selected[i] = IsTpsCategory(categories[i]);
                    var area = layout.GetRect(Math.Max(60f, rect.height - 328f));
                    int groupCount = categories.Select(category => category.Group).Distinct().Count();
                    var inner = new Rect(0, 0, area.width - 22f, Math.Max(area.height, selected.Length * 27f + groupCount * 32f));
                    Widgets.BeginScrollView(area, ref scroll, inner);
                    var items = new Listing_Standard();
                    items.Begin(inner);
                    for (int first = 0; first < categories.Length;)
                    {
                        string group = categories[first].Group;
                        int limit = first + 1;
                        while (limit < categories.Length && categories[limit].Group == group)
                            limit++;
                        bool all = true;
                        for (int i = first; i < limit; i++)
                            all &= selected[i];
                        bool toggle = all;
                        items.CheckboxLabeled("PI.DPA.SelectGroup".Translate(("PI.DPA.Group." + group).Translate()), ref toggle);
                        if (toggle != all)
                            for (int i = first; i < limit; i++)
                                selected[i] = toggle;
                        for (; first < limit; first++)
                            items.CheckboxLabeled("    " + categories[first].Name, ref selected[first]);
                        items.GapLine(2f);
                    }
                    items.End();
                    Widgets.EndScrollView();
                    layout.Label("PI.DPA.Estimate".Translate(selected.Count(value => value) * duration));
                    if (layout.ButtonText("PI.DPA.Start".Translate()) &&
                        Start(api, categories.Where((_, i) => selected[i]).ToArray(), duration))
                        Close(false);
                }
                if (layout.ButtonText("PI.Diagnostics.Open".Translate()))
                {
                    try
                    {
                        Directory.CreateDirectory(DpaReport.Folder);
                        Application.OpenURL(new Uri(DpaReport.Folder + Path.DirectorySeparatorChar).AbsoluteUri);
                    }
                    catch (Exception error) { RecordError(error); }
                }
                layout.End();
            }
        }
    }
}

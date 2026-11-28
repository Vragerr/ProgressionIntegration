using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;
using RimWorld;
using Verse;

namespace ProgressionIntegration
{
    [StaticConstructorOnStartup]
    internal static class MedievalBoiler
    {
        internal static readonly string[] Dependencies =
        {
            "dankpyon.medieval.overhaul", "ferny.progressiontemperature",
            "dubwise.dubsbadhygiene", "dubwise.dubscentralheating"
        };

        private const string DefName = "DankPyon_LogBoiler";
        private const string Owner = "local.progressionintegration.medieval-boiler";
        private static readonly List<System.WeakReference<CompMedievalHeatingSource>> Sources = new();
        private static Type dbhBoiler, dbhPipe, dchPipe;
        private static MethodInfo dbhNet, dchNet, dbhCapacity;
        private static FieldInfo dbhStores, dchStores, dchCapacitySum;
        private static MethodInfo dbhStoreCapacity, dchStoreCapacity;
        [ThreadStatic] private static bool readingNativeCapacity;
        internal static bool Ready { get; }
        internal static bool ProvidedByAnotherMod { get; }

        static MedievalBoiler()
        {
            if (!Array.TrueForAll(Dependencies, ModsConfig.IsActive) ||
                IntegrationMod.StartupSettings?.MedievalBoiler == false)
                return;

            var harmony = new Harmony(Owner);
            try
            {
                var def = DefDatabase<ThingDef>.GetNamedSilentFail(DefName);
                dbhBoiler = AccessTools.TypeByName("DubsBadHygiene.CompBoiler");
                dchPipe = AccessTools.TypeByName("DubsCentralHeating.CompPipe");
                dbhPipe = dbhBoiler?.Assembly.GetType("DubsBadHygiene.CompPipe");
                var dchBoiler = dchPipe?.Assembly.GetType("DubsCentralHeating.CompBoiler");
                var pipeProps = dchPipe?.Assembly.GetType("DubsCentralHeating.CompProperties_Pipe");
                if (def?.comps == null || dbhBoiler == null || dbhPipe == null || dchPipe == null ||
                    dchBoiler == null || pipeProps == null)
                    throw new InvalidOperationException("Medieval boiler or a native heating contract is unavailable.");

                var hasPipe = def.comps.Any(comp => dchPipe.IsAssignableFrom(comp.compClass));
                if (hasPipe && def.comps.Any(comp => dchBoiler.IsAssignableFrom(comp.compClass)))
                {
                    ProvidedByAnotherMod = true;
                    return;
                }
                if (hasPipe || def.comps.Any(comp => dchBoiler.IsAssignableFrom(comp.compClass)) ||
                    def.comps.Count(comp => comp.compClass == dbhBoiler) != 1 ||
                    def.comps.Count(comp => comp.compClass == dbhPipe) != 1 ||
                    def.comps.OfType<CompProperties_Refuelable>().Count() != 1 || def.tickerType != TickerType.Normal)
                    throw new InvalidOperationException("The loaded boiler has an unexpected pipe, producer or fuel setup.");

                dbhNet = AccessTools.PropertyGetter(dbhPipe, "pipeNet");
                dchNet = AccessTools.PropertyGetter(dchPipe, "pipeNet");
                dbhCapacity = AccessTools.PropertyGetter(dbhBoiler, "Capacity");
                var nativeTick = dchNet == null ? null : AccessTools.DeclaredMethod(dchNet.ReturnType, "TickHeating", Type.EmptyTypes);
                var nativeDbhTick = dbhNet == null ? null : AccessTools.DeclaredMethod(dbhNet.ReturnType, "TickHeating", Type.EmptyTypes);
                var mode = AccessTools.Field(pipeProps, "mode");
                dbhStores = dbhNet == null ? null : AccessTools.Field(dbhNet.ReturnType, "HeatStores");
                dchStores = dchNet == null ? null : AccessTools.Field(dchNet.ReturnType, "HeatStores");
                dbhStoreCapacity = StoreCapacity(dbhStores);
                dchStoreCapacity = StoreCapacity(dchStores);
                dchCapacitySum = dchNet == null ? null : AccessTools.Field(dchNet.ReturnType, "BoilerCapacitySum");
                if (nativeTick?.ReturnType != typeof(void) || nativeDbhTick?.ReturnType != typeof(void) ||
                    dbhCapacity?.ReturnType != typeof(float) || dchCapacitySum?.FieldType != typeof(float) ||
                    dbhStoreCapacity?.ReturnType != typeof(float) || dchStoreCapacity?.ReturnType != typeof(float) ||
                    mode?.FieldType.IsEnum != true || !Enum.IsDefined(mode.FieldType, "Heating") ||
                    !PatchProcessor.GetOriginalInstructions(nativeDbhTick).Any(op => op.Calls(dbhCapacity)))
                    throw new InvalidOperationException("The native boiler capacity calculation changed.");

                var connection = (CompProperties)Activator.CreateInstance(pipeProps);
                mode.SetValue(connection, Enum.Parse(mode.FieldType, "Heating"));
                if (connection.compClass != dchPipe)
                    throw new InvalidOperationException("The native heating pipe was not constructed.");

                harmony.Patch(dbhCapacity, postfix: new HarmonyMethod(typeof(MedievalBoiler), nameof(ShareDbhCapacity)));
                harmony.Patch(nativeTick, transpiler: new HarmonyMethod(typeof(MedievalBoiler), nameof(AddHeatingSource)));
                if (!IntegrationStatus.Registered(dbhCapacity, Owner) || !IntegrationStatus.Registered(nativeTick, Owner))
                    throw new InvalidOperationException("The heating hooks did not register.");
                def.comps = new List<CompProperties>(def.comps)
                {
                    connection,
                    new CompProperties { compClass = typeof(CompMedievalHeatingSource) }
                };
                Ready = true;
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Owner);
                IntegrationStatus.NoteFailure("Medieval boiler", "native pipe and capacity contract", error);
                Log.Warning("[Progression Integration] Medieval boiler compatibility unavailable: " + error.GetBaseException().Message);
            }
        }

        private static MethodInfo StoreCapacity(FieldInfo stores)
        {
            if (stores == null || !typeof(IList).IsAssignableFrom(stores.FieldType) || !stores.FieldType.IsGenericType)
                return null;
            return AccessTools.PropertyGetter(stores.FieldType.GetGenericArguments()[0], "GetStoreCapacity");
        }

        private static IEnumerable<CodeInstruction> AddHeatingSource(IEnumerable<CodeInstruction> instructions)
        {
            var body = instructions.ToList();
            var writes = body.FindAll(op => op.opcode == OpCodes.Stfld && Equals(op.operand, dchCapacitySum));
            if (writes.Count != 1)
                throw new InvalidOperationException("Expected one native heating capacity assignment.");
            var before = new CodeInstruction(OpCodes.Ldarg_0);
            before.MoveLabelsFrom(writes[0]);
            before.MoveBlocksFrom(writes[0]);
            body.InsertRange(body.IndexOf(writes[0]), new[]
            {
                before, new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(MedievalBoiler), nameof(AddCapacity)))
            });
            return body;
        }

        internal static void Track(CompMedievalHeatingSource source)
        {
            Untrack(source);
            Sources.Add(new System.WeakReference<CompMedievalHeatingSource>(source));
        }

        internal static void Untrack(CompMedievalHeatingSource source) =>
            Sources.RemoveAll(reference => !reference.TryGetTarget(out var target) || target == source);

        private static ThingComp Component(ThingWithComps building, Type type) =>
            building.AllComps.Find(comp => type.IsInstanceOfType(comp));

        private static object Net(ThingWithComps building, Type pipe, MethodInfo getter)
        {
            var component = Component(building, pipe);
            return component == null ? null : getter.Invoke(component, null);
        }

        private static float Demand(object net, FieldInfo stores, MethodInfo capacity)
        {
            if (net == null || stores.GetValue(net) is not IList list)
                return 0f;
            float total = 0f;
            foreach (var store in list)
                total += Math.Max(0f, (float)capacity.Invoke(store, null));
            return total;
        }

        private static float HeatingCapacity(ThingWithComps building, object heating, float available)
        {
            if (!float.IsFinite(available) || available <= 0f)
                return 0f;
            float dch = Demand(heating, dchStores, dchStoreCapacity);
            if (dch <= 0f)
                return 0f;
            float dbh = Demand(Net(building, dbhPipe, dbhNet), dbhStores, dbhStoreCapacity);
            // Both native networks use a sustained target equal to boiler capacity / enabled store capacity.
            // Preserve the original DBH target first, then use spare capacity for DCH.
            return dbh <= 0f ? available : Math.Min(dch, Math.Max(0f, available - dbh));
        }

        private static float NativeCapacity(ThingWithComps building)
        {
            bool previous = readingNativeCapacity;
            readingNativeCapacity = true;
            try { return (float)dbhCapacity.Invoke(Component(building, dbhBoiler), null); }
            finally { readingNativeCapacity = previous; }
        }

        private static void ShareDbhCapacity(ThingComp __instance, ref float __result)
        {
            if (readingNativeCapacity || __result <= 0f || !__instance.parent.Spawned ||
                __instance.parent.GetComp<CompMedievalHeatingSource>() == null)
                return;
            __result -= HeatingCapacity(__instance.parent, Net(__instance.parent, dchPipe, dchNet), __result);
        }

        private static float AddCapacity(float native, object heating)
        {
            for (int i = Sources.Count - 1; i >= 0; i--)
            {
                if (!Sources[i].TryGetTarget(out var source))
                {
                    Sources.RemoveAt(i);
                    continue;
                }
                var building = source.parent;
                if (!building.Spawned || !ReferenceEquals(Net(building, dchPipe, dchNet), heating))
                    continue;
                native += HeatingCapacity(building, heating, NativeCapacity(building));
            }
            return native;
        }

        private static void AppendNativeHeat(StringBuilder output, string side, object network)
        {
            if (network == null)
                return;
            output.AppendLine().Append(side);
            foreach (string name in new[] { "BoilerCapacitySum", "HeatingCap", "HotWaterTanks", "Radiators" })
            {
                object value = AccessTools.Field(network.GetType(), name)?.GetValue(network);
                if (value is ICollection members)
                    value = members.Count;
                if (value != null)
                    output.Append(" ").Append(name).Append("=").Append(value);
            }
        }

        internal static void SaveReport()
        {
            var report = new StringBuilder("Medieval boiler and Dubs heating")
                .AppendLine().Append("Adapter active: ").Append(Ready)
                .AppendLine().Append("Native DCH components supplied by another mod: ").Append(ProvidedByAnotherMod);
            foreach (var package in Dependencies)
                report.AppendLine().Append(package).Append(" ").Append(ModLister.GetModWithIdentifier(package, false)?.ModVersion);
            foreach (var reference in Sources)
            {
                if (!reference.TryGetTarget(out var source))
                    continue;
                var building = source.parent;
                if (!building.Spawned || building.Map != Find.CurrentMap)
                    continue;
                var net = Net(building, dchPipe, dchNet);
                var hygiene = Net(building, dbhPipe, dbhNet);
                float available = NativeCapacity(building);
                report.AppendLine().Append(building.ThingID)
                    .Append(" fueled=").Append(building.GetComp<CompRefuelable>()?.HasFuel)
                    .Append(" native capacity=").Append(available)
                    .Append(" DCH allocated=").Append(HeatingCapacity(building, net, available))
                    .Append(" DBH enabled capacity=").Append(Demand(hygiene, dbhStores, dbhStoreCapacity))
                    .Append(" DCH enabled capacity=").Append(Demand(net, dchStores, dchStoreCapacity))
                    .Append(" DBH connected=").Append(hygiene != null)
                    .Append(" DCH connected=").Append(net != null);
                AppendNativeHeat(output: report, side: "DBH", network: hygiene);
                AppendNativeHeat(output: report, side: "DCH", network: net);
            }
            DiagnosticReports.Write("medieval-boiler", report.ToString());
        }
    }

    public sealed class CompMedievalHeatingSource : ThingComp
    {
        public override void PostSpawnSetup(bool respawningAfterLoad) => MedievalBoiler.Track(this);

        public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish) => MedievalBoiler.Untrack(this);
    }
}


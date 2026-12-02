using System;
using System.Collections;
using System.Reflection;
using System.Security.Cryptography;
using HarmonyLib;
using Verse;

namespace ProgressionIntegration
{
    [StaticConstructorOnStartup]
    internal static class RefineryCapacityGuard
    {
        private static FieldInfo resource, refinery, buffer, bufferSize, stackSize, storages, marked;
        private static PropertyInfo network, props, available, amountCanAccept;

        internal static bool Ready { get; private set; }

        static RefineryCapacityGuard()
        {
            if (IntegrationMod.StartupSettings?.Refinery == false ||
                !ModsConfig.IsActive("kahirdragoon.rimefellercompatpatch11111") ||
                !ModsConfig.IsActive("dubwise.rimefeller") ||
                !ModsConfig.IsActive("oskarpotocki.vanillafactionsexpanded.core"))
                return;

            try
            {
                if (Ready = TryInstall())
                    return;
            }
            catch (Exception error)
            {
                IntegrationStatus.NoteFailure("RCP output", "registration", error);
                Log.Warning("[Progression Integration] Refinery capacity guard disabled: " + error.Message);
                return;
            }
            Log.Warning("[Progression Integration] Refinery capacity guard disabled: unsupported refinery or storage contract.");
        }

        private static bool TryInstall()
        {
            var type = AccessTools.TypeByName("RCP_VanillaExpanded.CompRimefellerRefinerToPipeNet");
            var pipeNet = AccessTools.TypeByName("PipeSystem.PipeNet");
            var storage = AccessTools.TypeByName("PipeSystem.CompResourceStorage");
            if (type == null || pipeNet == null || storage == null)
                return false;
            var tick = AccessTools.DeclaredMethod(type, "CompTick", Type.EmptyTypes);
            var distribute = AccessTools.DeclaredMethod(pipeNet, "DistributeAmongStorage",
                new[] { typeof(float), typeof(float).MakeByRefType() });
            if (!Matches(tick, "D9E377415246F08C8C5FA0C1D459E70EE2E0060E4A1797FA632B87C81F1403E4") ||
                !Matches(distribute, "A4E4EDEEFF1BBC7965AC8B8E27CEADCE402D3178FD3644B846CCA63B9CAB8CF1"))
                return false;

            resource = AccessTools.Field(type, "compResource");
            refinery = AccessTools.Field(type, "compRefinery");
            if (resource == null || refinery == null)
                return false;
            network = AccessTools.Property(resource.FieldType, "PipeNet");
            var refineryType = AccessTools.TypeByName("Rimefeller.CompRefinery");
            var propertiesType = AccessTools.TypeByName("Rimefeller.CompProperties_Refinery");
            if (refineryType == null || propertiesType == null || !refineryType.IsAssignableFrom(refinery.FieldType))
                return false;
            props = refineryType.GetProperty("Props", BindingFlags.Instance | BindingFlags.Public |
                BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, propertiesType, Type.EmptyTypes, null);
            buffer = AccessTools.Field(refinery.FieldType, "Buffer");
            if (network?.PropertyType != pipeNet || network.GetMethod == null || props?.GetMethod == null || buffer?.FieldType != typeof(float))
                return false;
            bufferSize = AccessTools.Field(props.PropertyType, "BufferSize");
            stackSize = AccessTools.Field(props.PropertyType, "StackSize");
            storages = AccessTools.Field(pipeNet, "storages");
            marked = AccessTools.Field(storage, "markedForTransfer");
            available = AccessTools.Property(pipeNet, "AvailableCapacity");
            amountCanAccept = AccessTools.Property(storage, "AmountCanAccept");
            if (bufferSize == null || stackSize == null || storages == null || marked?.FieldType != typeof(bool) ||
                available?.PropertyType != typeof(float) || available.GetMethod == null ||
                amountCanAccept?.PropertyType != typeof(float) || amountCanAccept.GetMethod == null)
                return false;

            new Harmony("local.progressionintegration.rcp")
                .Patch(tick, prefix: new HarmonyMethod(typeof(RefineryCapacityGuard), nameof(RequireEligibleCapacity)));
            return IntegrationStatus.Registered(tick, "local.progressionintegration.rcp");
        }

        private static bool Matches(MethodInfo method, string hash)
        {
            var bytes = method?.GetMethodBody()?.GetILAsByteArray();
            return method?.ReturnType == typeof(void) && bytes != null &&
                Convert.ToHexString(SHA256.HashData(bytes)) == hash;
        }

        private static bool RequireEligibleCapacity(object __instance)
        {
            var comp = refinery.GetValue(__instance);
            var source = resource.GetValue(__instance);
            if (comp == null || source == null)
                return true;
            var properties = props.GetValue(comp);
            if (properties == null || (float)buffer.GetValue(comp) < Convert.ToSingle(bufferSize.GetValue(properties)))
                return true;
            var net = network.GetValue(source);
            float fullBatch = Convert.ToSingle(stackSize.GetValue(properties));
            if (net == null || fullBatch <= 0 || (float)available.GetValue(net) < fullBatch ||
                !(storages.GetValue(net) is IEnumerable tanks))
                return true;

            float eligible = 0;
            foreach (var tank in tanks)
            {
                if (tank == null || (bool)marked.GetValue(tank))
                    continue;
                float capacity = (float)amountCanAccept.GetValue(tank);
                if (capacity > 0)
                    eligible += capacity;
                if (eligible >= fullBatch)
                    return true;
            }
            // RCP keeps the entire batch after a short write. Wait until that batch can be accepted.
            return false;
        }
    }
}

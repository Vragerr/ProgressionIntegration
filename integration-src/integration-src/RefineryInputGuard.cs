using System;
using System.Collections;
using System.Reflection;
using System.Security.Cryptography;
using HarmonyLib;
using Verse;

namespace ProgressionIntegration
{
    [StaticConstructorOnStartup]
    internal static class RefineryInputGuard
    {
        private static MethodInfo getNet, required, pullFuel;
        private static FieldInfo count, fuelAvailable, tanks, drainTank, volume;

        internal static bool Ready { get; private set; }

        static RefineryInputGuard()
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
                IntegrationStatus.NoteFailure("RCP input", "registration", error);
                Log.Warning("[Progression Integration] Refinery input guard disabled: " + error.Message);
                return;
            }
            Log.Warning("[Progression Integration] Refinery input guard disabled: unsupported processor or fuel contract.");
        }

        private static bool TryInstall()
        {
            var processor = AccessTools.TypeByName("RCP_VanillaExpanded.CompFillAdvancedResourceProcessor");
            var owner = AccessTools.TypeByName("PipeSystem.ThingAndResourceOwner");
            var pipe = AccessTools.TypeByName("Rimefeller.CompPipe");
            var network = AccessTools.TypeByName("Rimefeller.PipelineNet");
            var tank = AccessTools.TypeByName("Rimefeller.CompStorageTank");
            if (processor == null || owner == null || pipe == null || network == null || tank == null ||
                !pipe.IsAssignableFrom(processor))
                return false;

            var fill = AccessTools.DeclaredMethod(processor, "<CompTickRare>b__3_1", new[] { owner });
            getNet = AccessTools.DeclaredPropertyGetter(pipe, "pipeNet");
            required = AccessTools.DeclaredPropertyGetter(owner, "Required");
            pullFuel = AccessTools.DeclaredMethod(network, "PullFuel", new[] { typeof(double) });
            if (getNet?.ReturnType != network ||
                !Matches(fill, typeof(void), "4DD147171A7619D5369C3B4EFB3624ECDE2DA3E61A282854FBBDB142C6665462") ||
                !Matches(required, typeof(int), "E69C71099E3A700474604DFA868738D61335E009B62190B16FD85843C48D5187") ||
                !Matches(pullFuel, typeof(bool), "2BAE24945AD34C7E60E74A20589D477F8A85CE47A4B93009CBB52A5145F8B248"))
                return false;

            count = AccessTools.DeclaredField(owner, "count");
            fuelAvailable = AccessTools.DeclaredField(network, "FuelAvailable");
            tanks = AccessTools.DeclaredField(network, "FuelStorage");
            drainTank = AccessTools.DeclaredField(tank, "DrainTank");
            volume = AccessTools.DeclaredField(tank, "Storage");
            if (count?.FieldType != typeof(int) || count.IsInitOnly || !IsVolume(fuelAvailable) ||
                tanks == null || !typeof(IEnumerable).IsAssignableFrom(tanks.FieldType) ||
                drainTank?.FieldType != typeof(bool) || !IsVolume(volume))
                return false;

            new Harmony("local.progressionintegration.rcp-input")
                .Patch(fill, prefix: new HarmonyMethod(typeof(RefineryInputGuard), nameof(FillConfirmedDose)));
            return IntegrationStatus.Registered(fill, "local.progressionintegration.rcp-input");
        }

        private static bool IsVolume(FieldInfo field) =>
            field?.FieldType == typeof(double) || field?.FieldType == typeof(float);

        private static bool Matches(MethodInfo method, Type returnType, string hash)
        {
            var bytes = method?.GetMethodBody()?.GetILAsByteArray();
            return method?.ReturnType == returnType && bytes != null &&
                Convert.ToHexString(SHA256.HashData(bytes)) == hash;
        }

        private static bool FillConfirmedDose(object __instance, object __0)
        {
            if (__0 == null)
                return false;
            var demand = (int)required.Invoke(__0, null);
            if (demand <= 0)
                return false;

            var network = getNet.Invoke(__instance, null);
            if (network == null || !(tanks.GetValue(network) is IEnumerable storage))
                return false;

            double eligible = 0;
            foreach (var tank in storage)
            {
                if (tank != null && !(bool)drainTank.GetValue(tank))
                    eligible += Convert.ToDouble(volume.GetValue(tank));
            }

            var amount = RefineryDose.Request(demand, Convert.ToDouble(fuelAvailable.GetValue(network)), eligible);
            var previous = (int)count.GetValue(__0);
            if (amount > 0 && previous >= 0 && previous <= int.MaxValue - amount &&
                (bool)pullFuel.Invoke(network, new object[] { (double)amount }))
                count.SetValue(__0, previous + amount);
            return false;
        }
    }
}

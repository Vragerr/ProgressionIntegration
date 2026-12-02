using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;
using LudeonTK;
using Verse;

namespace ProgressionIntegration
{
    internal static class IntegrationStatus
    {
        private static readonly Dictionary<string, string> Failures = new Dictionary<string, string>();

        internal static void NoteFailure(string adapter, string method, Exception error) =>
            Failures[adapter + " / " + method] = error.GetBaseException().Message;

        internal static bool Registered(System.Reflection.MethodBase method, string owner, System.Reflection.MethodInfo patch = null)
        {
            var info = method == null ? null : Harmony.GetPatchInfo(method);
            return info != null && info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers).Concat(info.Finalizers)
                .Any(entry => entry.owner == owner && (patch == null || entry.PatchMethod == patch));
        }

        private static void Append(StringBuilder output, string title, string owner, int required,
            string[] dependencies, bool setting = true, bool targetDef = true, bool failed = false)
        {
            string status = null;
            foreach (var package in dependencies)
            {
                var installed = ModLister.GetModWithIdentifier(package, false);
                output.AppendLine().Append("  ").Append(package).Append(" version=").Append(installed?.ModVersion ?? "-")
                    .Append(" active=").Append(ModsConfig.IsActive(package));
                if (!ModsConfig.IsActive(package) && status == null)
                    status = installed == null ? "MOD_NOT_INSTALLED" : "MOD_NOT_ACTIVE";
            }
            var targets = Harmony.GetAllPatchedMethods().Where(method => Registered(method, owner)).ToList();
            if (status == null)
                status = !setting ? "DISABLED_BY_SETTING" : !targetDef ? "TARGET_DEF_MISSING" :
                    targets.Count >= required ? "ACTIVE" : targets.Count > 0 ? "PARTIALLY_ACTIVE" :
                    failed ? "PATCH_INSTALL_FAILED" : "CONTRACT_MISMATCH";
            output.AppendLine().Append(title).Append(" ").Append(status).Append(" owner=").Append(owner)
                .Append(" observed=").Append(targets.Count).Append('/').Append(required);
            foreach (var method in targets)
                output.AppendLine().Append("  ").Append(method.DeclaringType?.FullName).Append('.').Append(method)
                    .Append(" assembly=").Append(method.DeclaringType?.Assembly.GetName().Version)
                    .Append(" other owners=").Append(string.Join(", ", Harmony.GetPatchInfo(method).Owners
                        .Where(other => other != owner)));
        }

        [DebugAction("Progression Integration", "Log integration status")]
        internal static void LogStatus()
        {
            var report = new StringBuilder("[Progression Integration] Integration status");
            const string owner = "local.progressionintegration.";
            var vehicle = new[] { "smashphil.vehicleframework", "sarg.alphavehiclesneolithic" };
            var rcp = new[] { "dubwise.rimefeller", "kahirdragoon.rimefellercompatpatch11111", "oskarpotocki.vanillafactionsexpanded.core" };
            Append(report, "PI-TEMP-FLEET", TemporaryCompatibilityFixes.FleetOwner, 1, new[] { TemporaryCompatibilityFixes.FleetPackage },
                setting: IntegrationMod.StartupSettings?.GuardFleetWithoutWorld != false,
                failed: Failures.Keys.Any(key => key.StartsWith("PI-TEMP-FLEET")));
            Append(report, "PI-TEMP-LEADERSHIP", TemporaryCompatibilityFixes.LeadershipOwner, 1, new[] { TemporaryCompatibilityFixes.LeadershipPackage },
                setting: IntegrationMod.StartupSettings?.GuardLeadershipFaction != false);
            if (ModsConfig.IsActive(EducationGathering.Package))
                report.AppendLine().Append("Education gathering guard suspended pending normal lesson attendance.");
            Append(report, "Architect", owner + "architect", 4, new[] { "brrainz.harmony" });
            Append(report, "Vehicle unlocks", owner + "research.unlocks", 1, vehicle);
            Append(report, "BRM groups", owner + "research.groups", 1, vehicle.Concat(new[] { "ferny.noderesearch" }).ToArray(),
                setting: IntegrationMod.StartupSettings?.Brm != false);
            Append(report, "Research archive", owner + "research", 1, new[] { "brrainz.harmony" });
            Append(report, "RCP input", owner + "rcp-input", 1, rcp, setting: IntegrationMod.StartupSettings?.Refinery != false, failed: Failures.Keys.Any(key => key.StartsWith("RCP input")));
            Append(report, "RCP output", owner + "rcp", 1, rcp, setting: IntegrationMod.StartupSettings?.Refinery != false, failed: Failures.Keys.Any(key => key.StartsWith("RCP output")));
            report.AppendLine().Append("Medieval materials enabled=").Append(IntegrationMod.StartupSettings?.MedievalMaterials != false)
                .Append("; Dark Ages facilities enabled=").Append(IntegrationMod.StartupSettings?.DarkAgesFacilities != false);
            if (!MedievalBoiler.ProvidedByAnotherMod)
                Append(report, "Medieval boiler", owner + "medieval-boiler", 2, MedievalBoiler.Dependencies,
                    setting: IntegrationMod.StartupSettings?.MedievalBoiler != false);
            else
                report.AppendLine().Append("Medieval boiler: native heating components supplied by another mod.");
            foreach (var entry in Failures)
                report.AppendLine().Append("  PATCH_INSTALL_FAILED ").Append(entry.Key).Append(" — ").Append(entry.Value);
            DiagnosticReports.Write("compatibility", report.ToString());
        }
    }
}

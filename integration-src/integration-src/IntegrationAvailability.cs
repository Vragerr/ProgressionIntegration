using System;
using Verse;

namespace ProgressionIntegration
{
    internal static class IntegrationAvailability
    {
        internal static string Describe(string name, bool compatible, bool enabled, params string[] packages)
        {
            foreach (var id in packages)
            {
                if (ModsConfig.IsActive(id))
                    continue;
                foreach (var metadata in ModLister.AllInstalledMods)
                    if (string.Equals(id, metadata.PackageIdNonUnique, StringComparison.OrdinalIgnoreCase))
                        return "PI.Integration.InstalledInactive".Translate(name, id);
                return "PI.Integration.Missing".Translate(name, id);
            }
            return (!enabled ? "PI.Settings.Disabled" : compatible ? "PI.Integration.Active" : "PI.Integration.Contract").Translate(name);
        }
    }
}

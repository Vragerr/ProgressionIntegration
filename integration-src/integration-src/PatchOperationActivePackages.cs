using System.Collections.Generic;
using System.Xml;
using Verse;

namespace ProgressionIntegration
{
    // RimWorld's PatchOperationFindMod matches display names. These gates match manifest package IDs.
    public sealed class PatchOperationActivePackages : PatchOperation
    {
        private string integration = null;
        private List<string> packages = null;
        private List<string> anyPackages = null;
        private PatchOperation operation = null;

        protected override bool ApplyWorker(XmlDocument xml)
        {
            if (packages == null || packages.Count == 0 || operation == null)
                return false;
            var settings = IntegrationMod.StartupSettings;
            if (settings != null && ((integration == "MedievalMaterials" && !settings.MedievalMaterials) ||
                (integration == "DarkAgesFacilities" && !settings.DarkAgesFacilities)))
                return true;
            foreach (string package in packages)
                if (!ModsConfig.IsActive(package))
                    return true;
            if (anyPackages == null || anyPackages.Count == 0)
                return operation.Apply(xml);
            foreach (string package in anyPackages)
                if (ModsConfig.IsActive(package))
                    return operation.Apply(xml);
            return true;
        }
    }
}

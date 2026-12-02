using System.Collections.Generic;
using System.Xml;
using HarmonyLib;
using RimWorld;
using Verse;

namespace ProgressionIntegration
{
    public sealed class PatchOperationArchitectCategory : PatchOperation
    {
        private string category = null;
        private string parent = null;
        private string label = null;
        private List<string> buildings = null;
        private string createOrder = null;
        private const string Extension = "BetterArchitect.NestedCategoryExtension";
        private const string ParentPath = "modExtensions/li[@Class='" + Extension + "']/parentCategory";

        protected override bool ApplyWorker(XmlDocument xml)
        {
            var root = xml.DocumentElement;
            if (root?.Name != "Defs")
                return Skip("missing Defs root");
            var targets = root.SelectNodes("DesignationCategoryDef[defName='" + category + "']");
            if (targets.Count > 1 || (targets.Count == 0 && createOrder == null))
                return Skip("missing or ambiguous category");
            var original = (XmlElement)(targets.Count == 1 ? targets[0] : null);
            var updated = original == null ? xml.CreateElement("DesignationCategoryDef") :
                (XmlElement)original.CloneNode(true);
            if (original == null)
            {
                GetOrCreate(updated, "defName").InnerText = category;
                GetOrCreate(updated, "order").InnerText = createOrder;
            }
            if (parent != null)
            {
                var type = AccessTools.TypeByName(Extension);
                if (type == null || !typeof(DefModExtension).IsAssignableFrom(type) ||
                    AccessTools.Field(type, "parentCategory")?.FieldType != typeof(DesignationCategoryDef))
                    return Skip("Better Architect parent field changed");

                var seen = new HashSet<string> { category };
                for (string next = parent; !string.IsNullOrEmpty(next);)
                {
                    if (!seen.Add(next))
                        return Skip("category cycle");
                    var ancestor = FindCategory(xml, next);
                    var links = ancestor?.SelectNodes(ParentPath);
                    if (links == null || links.Count > 1)
                        return Skip("missing or ambiguous parent " + next);
                    next = links.Count == 1 ? links[0].InnerText.Trim() : null;
                }
                var list = GetOrCreate(updated, "modExtensions");
                var linksToUpdate = list?.SelectNodes("li[@Class='" + Extension + "']");
                if (linksToUpdate == null || linksToUpdate.Count > 1)
                    return Skip("ambiguous nesting extension");
                var entry = linksToUpdate.Count == 1 ? (XmlElement)linksToUpdate[0] :
                    (XmlElement)list.AppendChild(xml.CreateElement("li"));
                entry.SetAttribute("Class", Extension);
                var field = GetOrCreate(entry, "parentCategory");
                if (field == null)
                    return Skip("ambiguous parent field");
                field.InnerText = parent;
                if (updated.SelectSingleNode(ParentPath)?.InnerText != parent)
                    return Skip("parent verification failed");
            }
            if (label != null)
            {
                var field = GetOrCreate(updated, "label");
                if (field == null)
                    return Skip("ambiguous label");
                field.InnerText = label;
            }
            var work = new List<XmlNode>();
            if (buildings != null)
                foreach (string building in buildings)
                {
                    var fields = xml.SelectNodes("Defs/ThingDef[defName='" + building + "']/designationCategory");
                    if (fields.Count != 1)
                        return Skip("missing or ambiguous building category " + building);
                    work.Add(fields[0]);
                }
            if (original == null)
                root.AppendChild(updated);
            else
                root.ReplaceChild(updated, original);
            foreach (var field in work)
                field.InnerText = category;
            return true;
        }

        private static XmlElement FindCategory(XmlDocument xml, string name)
        {
            var nodes = xml.SelectNodes("Defs/DesignationCategoryDef[defName='" + name + "']");
            return nodes.Count == 1 ? (XmlElement)nodes[0] : null;
        }

        private static XmlElement GetOrCreate(XmlElement node, string key)
        {
            var fields = node.SelectNodes(key);
            if (fields.Count > 1)
                return null;
            return fields.Count == 1 ? (XmlElement)fields[0] :
                (XmlElement)node.AppendChild(node.OwnerDocument.CreateElement(key));
        }

        private bool Skip(string reason)
        {
            Log.WarningOnce("[Progression Integration] Architect category " + category + " skipped: " + reason,
                GenText.StableStringHash("PI.Architect." + category));
            return true;
        }
    }
}

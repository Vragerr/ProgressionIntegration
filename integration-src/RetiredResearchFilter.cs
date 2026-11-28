using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml;

namespace ProgressionIntegration
{
    public sealed class RetiredResearchFilter
    {
        private static readonly HashSet<string> Retired = new HashSet<string>(StringComparer.Ordinal)
        {
            "PI_WheeledTransport", "PI_Chariots", "PI_MilitaryChariots", "PI_RocketArtillery"
        };

        public static RetiredResearchFilter Apply(XmlNode parent, Dictionary<string, float> pending)
        {
            var progress = parent?["progress"];
            var keys = progress?["keys"]?.SelectNodes("li");
            var values = progress?["values"]?.SelectNodes("li");
            var current = parent?["currentProj"];
            bool removeCurrent = current != null && Retired.Contains(current.InnerText);
            if (keys == null || values == null || keys.Count != values.Count)
            {
                if (!removeCurrent)
                    return null;
            }

            var state = new RetiredResearchFilter();
            if (keys != null && values != null && keys.Count == values.Count)
            {
                for (int i = keys.Count - 1; i >= 0; i--)
                {
                    string name = keys[i].InnerText;
                    if (!Retired.Contains(name))
                        continue;

                    if (float.TryParse(values[i].InnerText, NumberStyles.Float, CultureInfo.InvariantCulture, out float amount) &&
                        float.IsFinite(amount) && amount > 0)
                    {
                        if (!pending.TryGetValue(name, out float previous) || amount > previous)
                            pending[name] = amount;
                    }
                    state.Remove(keys[i]);
                    state.Remove(values[i]);
                }
            }

            if (removeCurrent)
                state.Remove(current);
            return state;
        }

        private readonly List<(XmlNode parent, XmlNode node, XmlNode next)> removed =
            new List<(XmlNode, XmlNode, XmlNode)>();

        public void Remove(XmlNode node)
        {
            removed.Add((node.ParentNode, node, node.NextSibling));
            node.ParentNode.RemoveChild(node);
        }

        public void Restore()
        {
            for (int i = removed.Count - 1; i >= 0; i--)
            {
                var entry = removed[i];
                entry.parent.InsertBefore(entry.node, entry.next);
            }
        }
    }
}

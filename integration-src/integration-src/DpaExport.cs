using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Verse;

namespace ProgressionIntegration
{
    internal static class DpaReport
    {
        internal static T[] ReadCategories<T>(IEnumerable tabs, Func<object, IDictionary> entries,
            Func<object, T> describe, Func<T, string> name, Func<T, string> group) =>
            tabs.Cast<object>().SelectMany(tab => entries(tab).Keys.Cast<object>()).Select(describe)
                .Where(entry => !string.IsNullOrEmpty(name(entry)) && group(entry) != "Settings")
                .GroupBy(name, StringComparer.Ordinal).Select(matches => matches.First())
                .OrderBy(group, StringComparer.Ordinal).ThenBy(name, StringComparer.Ordinal).ToArray();

        internal sealed record Row(string Label, string Key, string Method, string Assembly, string PackageId,
            string[] HarmonyOwners, double? AverageMs, double? MaxMs, double? TotalMs, double? Calls, double? MicrosecondsPerCall, int? Spikes, string Flag);
        internal sealed record Stage(string Category, string Group, string Unit, int NativeSamples, int Ticks,
            int Frames, double ActiveSeconds, double Tps, double Fps, string RequestedSpeeds, bool Partial,
            int MapWidth, int MapHeight, int? Floors, int Pawns, string SampleFlag, List<Row> Rows);
        internal sealed record ModVersion(string PackageId, string Version);
        internal sealed record Export(string Game, string Dpa, string StartedUtc, bool Partial,
            ModVersion[] Mods, Dictionary<string, object> Settings, List<Stage> Stages);
        internal static string Folder => Path.Combine(GenFilePaths.SaveDataFolderPath, "Diagnostics", "ProgressionIntegration");
        internal static Task<string> Write(Export report)
        {
            string folder = Folder;
            return Task.Run(() =>
            {
                Directory.CreateDirectory(folder);
                string name = Path.Combine(folder, $"performance-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}");
                var utf8 = new UTF8Encoding(false);
                try
                {
                    using (var csv = new StreamWriter(name + ".csv.tmp", false, utf8))
                    {
                        csv.WriteLine("category,group,unit,dpa_samples,ticks,frames,active_s,tps,fps,speeds,label,key,method,assembly,packageId,harmony_owners,average_ms,max_ms,total_ms,calls,us_per_call,spikes,flag,partial,map_width,map_height,floors,pawns,game,dpa,session_flag");
                        foreach (var stage in report.Stages)
                            foreach (var row in stage.Rows.DefaultIfEmpty())
                                csv.WriteLine(string.Join(",", new object[] {
                                    stage.Category, stage.Group, stage.Unit, stage.NativeSamples, stage.Ticks, stage.Frames,
                                    stage.ActiveSeconds, stage.Tps, stage.Fps, stage.RequestedSpeeds,
                                    row?.Label, row?.Key, row?.Method, row?.Assembly, row?.PackageId, row == null ? "" : string.Join(";", row.HarmonyOwners),
                                    row?.AverageMs, row?.MaxMs, row?.TotalMs, row?.Calls, row?.MicrosecondsPerCall, row?.Spikes, row?.Flag ?? "no_profile_rows", stage.Partial, stage.MapWidth, stage.MapHeight, stage.Floors,
                                    stage.Pawns, report.Game, report.Dpa, stage.SampleFlag
                                }.Select(Csv)));
                    }
                    File.WriteAllText(name + ".json.tmp", JsonSerializer.Serialize(report), utf8);
                    File.Move(name + ".csv.tmp", name + ".csv");
                    File.Move(name + ".json.tmp", name + ".json");
                }
                catch
                {
                    foreach (string extension in new[] { ".csv.tmp", ".json.tmp", ".csv", ".json" })
                        try { File.Delete(name + extension); }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                    throw;
                }
                return name;
            });
        }
        private static string Csv(object value) =>
            "\"" + (Convert.ToString(value, CultureInfo.InvariantCulture) ?? "").Replace("\"", "\"\"") + "\"";
    }
}

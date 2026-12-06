using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

namespace AnnihilatedNewGamePlus
{
    public sealed class Progress
    {
        public string Date { get; set; }
        public string Route { get; set; }
        public string Source { get; set; }
        public Dictionary<string, string> Values { get; set; }
        public List<string> Equipment { get; set; }

        internal static readonly string[] Partners = { "hero", "warrior", "mage", "priest" };
        internal static readonly string[] Experience = { "Lv", "Exp", "NextExp", "MaxNextExp" };
        internal static readonly string[] Allocation = { "StrAdd", "DexAdd", "AgiAdd", "MagAdd", "MaxHealthAdd", "AllocationPoint" };
        internal static readonly string[] Keys = Experience.Concat(Allocation)
            .Select(field => "player" + field)
            .Concat(Partners.SelectMany(role => Experience.Select(field => "partner" + role + field)))
            .ToArray();

        internal string Get(string key)
        {
            string result;
            return Values.TryGetValue(key, out result) ? result : "";
        }

        internal static Progress Capture(string route, string source, string date, Func<string, string> read,
            IEnumerable<string> items)
        {
            var values = Keys.ToDictionary(key => key, read);
            string active = read("partnerCharacter");
            if (Partners.Contains(active) && Positive(read("partnerLv")))
                foreach (string field in Experience)
                    values["partner" + active + field] = read("partner" + field);
            return new Progress { Date = date, Route = route, Source = source, Values = values,
                Equipment = items.Where(IsEquipment).ToList() };
        }

        internal static bool Positive(string value)
        {
            int number;
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out number) && number > 0;
        }

        internal bool Valid { get { return Values != null && Equipment != null && Positive(Get("playerLv")); } }

        private static bool IsEquipment(string item)
        {
            using (var document = JsonDocument.Parse(item))
            {
                var data = document.RootElement;
                JsonElement name, effect, uses;
                return data.TryGetProperty("resourceName", out name) && !string.IsNullOrEmpty(name.GetString())
                    && data.TryGetProperty("useEffectType", out effect) && effect.GetInt32() == 0
                    && data.TryGetProperty("useLimit", out uses) && uses.GetInt32() != 0;
            }
        }

        internal static Dictionary<string, string> ReadVariables(JsonElement data, string map)
        {
            var values = data.GetProperty(map);
            return ReadMap(values).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        }

        internal static IEnumerable<KeyValuePair<string, string>> ReadMap(JsonElement map)
        {
            var names = map.GetProperty("keys");
            var values = map.GetProperty("values");
            for (var i = 0; i < names.GetArrayLength(); i++)
                yield return new KeyValuePair<string, string>(names[i].GetString(), values[i].GetString());
        }

        internal static Progress Import(string path)
        {
            using (var stream = new DeflateStream(File.OpenRead(path), CompressionMode.Decompress))
            using (var doc = JsonDocument.Parse(stream))
            {
                var save = doc.RootElement;
                var map = ReadMap(save.GetProperty("objectJsonMap")).ToArray();
                using (var state = JsonDocument.Parse(map.First(e => e.Key.StartsWith("Naninovel.CustomVariableManager+GameState,")).Value))
                using (var inventory = JsonDocument.Parse(map.First(e => e.Key.StartsWith("ItemService+InventoryState,")).Value))
                {
                    var vars = ReadVariables(state.RootElement, "LocalVariableMap");
                    string Read(string key) { string value; return vars.TryGetValue(key, out value) ? value : ""; }
                    return Capture(Read("partnerCharacter"), Path.GetFileNameWithoutExtension(path),
                        save.GetProperty("saveDateTime").GetString(), Read,
                        inventory.RootElement.GetProperty("inventory").GetProperty("items").EnumerateArray().Select(x => x.GetRawText()));
                }
            }
        }
    }

    internal sealed class History
    {
        private readonly string snapshots;
        private readonly string saves;

        internal History(string persistentPath)
        {
            snapshots = Path.Combine(persistentPath, "NewGamePlus");
            saves = Path.Combine(persistentPath, "NaninovelData", "Saves");
        }

        internal void Add(Progress progress)
        {
            if (!progress.Valid) throw new InvalidDataException("Clear snapshot has no valid player level.");
            Directory.CreateDirectory(snapshots);
            var name = DateTime.UtcNow.ToString("yyyyMMddHHmmssfffffff", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N");
            var path = Path.Combine(snapshots, name + ".json");
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(progress));
            File.Move(path + ".tmp", path);
        }

        internal List<Progress> List(bool legacy, Action<string> onError)
        {
            var result = new List<Progress>();
            string folder = legacy ? saves : snapshots;
            if (!Directory.Exists(folder)) return result;
            string filter = legacy ? "Game*Save*.nson" : "*.json";
            foreach (string path in Directory.GetFiles(folder, filter).OrderByDescending(path => path, StringComparer.Ordinal))
            {
                try
                {
                    var progress = legacy ? Progress.Import(path) : JsonSerializer.Deserialize<Progress>(File.ReadAllText(path));
                    if (progress != null && progress.Valid) result.Add(progress);
                }
                catch (Exception e) { onError(Path.GetFileName(path) + ": " + e.Message); }
            }
            return legacy ? result.OrderByDescending(x => x.Date, StringComparer.Ordinal).ToList() : result;
        }

        internal bool HasSnapshots { get { return Directory.Exists(snapshots) && Directory.GetFiles(snapshots, "*.json").Length > 0; } }
    }
}


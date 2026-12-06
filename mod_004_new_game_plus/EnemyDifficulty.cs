using System;
using BepInEx.Configuration;
using HarmonyLib;
using EnemyValues = Il2CppSystem.Collections.Generic.Dictionary<string, string>;

namespace AnnihilatedNewGamePlus
{
    [HarmonyPatch(typeof(EnemyEncounterParameters), nameof(EnemyEncounterParameters.Resolve))]
    internal static class EnemyDifficulty
    {
        internal const string RunMarker = "ngPlusRun";
        // The original resolver caps its normal dungeon profile lookup at chapter 4.
        internal const int LastNormalChapter = 4;
        private static readonly string[] ProfileFields = { "lv", "hp", "breakGauge", "exp", "stealItems" };
        private static ConfigEntry<bool> enabled;
        private static bool loggedFailure;

        internal static bool Available => enabled != null;
        internal static bool Enabled
        {
            get => enabled != null && enabled.Value;
            set => enabled.Value = value;
        }

        internal static void Install(ConfigFile config)
        {
            try
            {
                var option = config.Bind("NewGamePlus", "UseHighestNormalEnemyStats", false,
                    "Use each enemy's highest normal profile, including its authored combat rewards, in New Game Plus.");
                Harmony.CreateAndPatchAll(typeof(EnemyDifficulty));
                enabled = option;
            }
            catch (Exception error)
            {
                Plugin.Instance.Log.LogError("Could not install the New Game Plus enemy option: " + error);
            }
        }

        internal static bool IsNewGamePlus()
        {
            if (Plugin.Pending != null) return true;
            if (!Naninovel.Engine.Initialized) return false;
            var vars = Plugin.Variables;
            // v1.0/v1.1 saves retain this local key even after the equipment is applied.
            return vars != null && (vars.GetVariableValue(RunMarker) == "1" ||
                vars.VariableExists("ngPlusPending"));
        }

        [HarmonyPrefix]
        private static void SelectProfile(EnemyData __0, ref int __1,
            Il2CppSystem.Func<string, bool> __3, Il2CppSystem.Func<string, bool> __4,
            out EnemyValues __state)
        {
            __state = null;
            if (!Enabled || __1 >= LastNormalChapter || __0 == null) return;
            try
            {
                if (!IsNewGamePlus()) return;
                string raw = __0.dungeonEnemyParams;
                if (string.IsNullOrWhiteSpace(raw)) return;
                var profiles = EnemyEncounterParameters.ParseDungeons(raw, __0.resourceName, null, __3, __4);
                if (profiles == null) return;
                for (int chapter = LastNormalChapter; chapter > __1 && chapter > 0; chapter--)
                {
                    if (!profiles.TryGetValue(chapter, out var profile) || profile == null || profile.Count == 0)
                        continue;
                    __state = profile;
                    __1 = chapter;
                    break;
                }
            }
            catch (Exception error)
            {
                ReportProfileFailure(error);
            }
        }

        [HarmonyPostfix]
        private static void KeepProfileStats(EnemyValues __result, EnemyValues __state)
        {
            if (__result == null || __state == null) return;
            // A lower chapter map entry can override the selected master row. Keep its
            // encounter-specific behavior and use the stat and reward fields from the row.
            try
            {
                foreach (string key in ProfileFields)
                    if (__state.TryGetValue(key, out string value))
                        __result[key] = value;
            }
            catch (Exception error)
            {
                ReportProfileFailure(error);
            }
        }

        private static void ReportProfileFailure(Exception error)
        {
            if (loggedFailure) return;
            loggedFailure = true;
            Plugin.Instance.Log.LogWarning("Could not resolve a New Game Plus enemy profile: " + error);
        }
    }

}

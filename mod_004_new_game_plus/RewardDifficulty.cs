using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Naninovel;

namespace AnnihilatedNewGamePlus
{
    internal static class RewardDifficulty
    {
        // The fifth and sixth sections of the common chapters include story branches.
        private const int LastNormalSection = 4;
        // Dungeon script lines that scale tempGainExp. The same native function also
        // scales damage and healing, so its other script callers must pass through.
        private static readonly HashSet<int> EventExperienceLines = new HashSet<int>
        {
            1487, 1574, 1620, 1671, 1734, 1797, 1974, 2042, 2143, 2307, 2396, 2434,
            2548, 2613, 2718, 2758, 2869, 2934, 3208, 3392, 3606, 3836, 3947
        };
        private static ConfigEntry<bool> treasure;
        private static ConfigEntry<bool> eventExperience;

        internal static bool Available => treasure != null && eventExperience != null;
        internal static bool TreasureEnabled { get => treasure != null && treasure.Value; set => treasure.Value = value; }
        internal static bool EventExperienceEnabled { get => eventExperience != null && eventExperience.Value; set => eventExperience.Value = value; }

        internal static void Install(ConfigFile config)
        {
            try
            {
                var treasureOption = config.Bind("NewGamePlus", "UseLastChapterTreasure", false,
                    "Use the original chapter 4 treasure tables and reinforcement cap in New Game Plus.");
                var experienceOption = config.Bind("NewGamePlus", "UseLastSectionEventExperience", false,
                    "Scale random event experience to the last common section in New Game Plus.");
                Harmony.CreateAndPatchAll(typeof(RewardDifficulty));
                treasure = treasureOption;
                eventExperience = experienceOption;
            }
            catch (Exception error)
            {
                Plugin.Instance.Log.LogError("Could not install the New Game Plus reward options: " + error);
            }
        }

        [HarmonyPatch(typeof(ItemCustomFunctions), nameof(ItemCustomFunctions.GetTreasureItemResourceNameSet)), HarmonyPrefix]
        private static void NormalTreasure(ref int __0) => RaiseTreasureChapter(ref __0);

        [HarmonyPatch(typeof(ItemCustomFunctions), nameof(ItemCustomFunctions.GetTreasureAttackItemResourceNameSet)), HarmonyPrefix]
        private static void AttackTreasure(ref int __0) => RaiseTreasureChapter(ref __0);

        [HarmonyPatch(typeof(ItemCustomFunctions), nameof(ItemCustomFunctions.GetTreasureItemResourceNameSetWithReinforce)), HarmonyPrefix]
        private static void ReinforcedTreasure(ref int __0, int __2, ref int __3)
        {
            if (__2 <= 0 || !RaiseTreasureChapter(ref __0)) return;
            __3 = Math.Max(__3, EnemyDifficulty.LastNormalChapter);
        }

        private static bool RaiseTreasureChapter(ref int chapter)
        {
            if (chapter <= 0 || chapter > EnemyDifficulty.LastNormalChapter ||
                !TreasureEnabled || !EnemyDifficulty.IsNewGamePlus()) return false;
            chapter = EnemyDifficulty.LastNormalChapter;
            return true;
        }

        [HarmonyPatch(typeof(EventCustomFunctions), nameof(EventCustomFunctions.EventValueModifyByDungeonIdAndSectionId)), HarmonyPrefix]
        private static void EventExperience(ref double __1, ref double __2)
        {
            if (__1 <= 0 || __2 <= 0 || __1 > EnemyDifficulty.LastNormalChapter ||
                (__1 == EnemyDifficulty.LastNormalChapter && __2 >= LastNormalSection) ||
                !EventExperienceEnabled || !EnemyDifficulty.IsNewGamePlus()) return;
            var player = Engine.GetService<IScriptPlayer>();
            if (player == null) return;
            var spot = player.PlayedCommand?.PlaybackSpot ?? player.PlaybackSpot;
            if (spot.ScriptName != "Dungeon" || !EventExperienceLines.Contains(spot.LineIndex)) return;
            __1 = EnemyDifficulty.LastNormalChapter;
            __2 = LastNormalSection;
        }
    }
}

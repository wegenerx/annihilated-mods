using System;
using System.Globalization;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Naninovel;
using UnityEngine;

namespace AnnihilatedDamage9999
{
    [BepInPlugin(DamageOptions.PluginId, "Annihilated 9999 Damage", "1.0.0")]
    public sealed class Plugin : BasePlugin
    {
        // Steam build 26845264, zero-based Action script positions.
        private const int BarrierCheck = 795;
        private const int BlockCalculation = 813;
        private const int RoundDamage = 949;
        private const string FixedDamage = "9999";
        private static ConfigEntry<bool> enabled;

        public override void Load()
        {
            enabled = DamageOptions.Bind(Config);
            Harmony.CreateAndPatchAll(typeof(Plugin), DamageOptions.PluginId);
            AddComponent<BattleListener>();
            Log.LogInfo("9999 damage loaded. Combat setting: " + enabled.Value);
        }

        [HarmonyPatch(typeof(StateEffectIgnoreRules), nameof(StateEffectIgnoreRules.GetNowTargetStateEffectValue))]
        [HarmonyPrefix]
        private static bool BypassShield(string __0, ref float __result)
        {
            if (!enabled.Value || (__0 != "Barrier" && __0 != "Block") || !Engine.Initialized) return true;
            var player = Engine.GetService<IScriptPlayer>();
            if (player == null) return true;
            var spot = player.PlayedCommand?.PlaybackSpot ?? player.PlaybackSpot;
            if (spot.ScriptName != "Action" ||
                spot.LineIndex != (__0 == "Barrier" ? BarrierCheck : BlockCalculation)) return true;
            if (!IsPartyAttack(Engine.GetService<ICustomVariableManager>())) return true;
            __result = 0f;
            return false;
        }

        internal static void OnCommand(Command command)
        {
            if (!enabled.Value || command == null) return;
            var spot = command.PlaybackSpot;
            if (spot.ScriptName != "Action" || spot.LineIndex != RoundDamage || !command.ShouldExecute) return;
            var variables = Engine.GetService<ICustomVariableManager>();
            if (!IsPartyAttack(variables)) return;
            if (!double.TryParse(variables.GetVariableValue("actionValue"),
                NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || !(value > 0)) return;
            // Let the stock script round, subtract HP, display the damage and resolve the kill.
            variables.SetVariableValue("actionValue", FixedDamage);
        }

        private static bool IsPartyAttack(ICustomVariableManager variables)
        {
            if (variables == null || variables.GetVariableValue("timing") != "battle") return false;
            string actor = variables.GetVariableValue("actionUserId");
            if (actor != "player" && actor != "partner") return false;
            string target = variables.GetVariableValue("actionTargetId");
            if (target == null || !target.StartsWith("enemy", StringComparison.Ordinal)
                || !int.TryParse(target.AsSpan(5), NumberStyles.None, CultureInfo.InvariantCulture, out int slot)
                || slot <= 0) return false;
            switch (variables.GetVariableValue("actionType"))
            {
                case "attack":
                case "blockAttack":
                case "rangeAttack":
                case "stealAttack":
                case "killAttack":
                    string type = variables.GetVariableValue("damageType");
                    return string.IsNullOrEmpty(type) || type == "attack" || type == "rangeAttack" || type == "killAttack";
                default:
                    return false;
            }
        }
    }

    public sealed class BattleListener : MonoBehaviour
    {
        private bool listening;

        public BattleListener(IntPtr pointer) : base(pointer) { }

        private void Update()
        {
            if (listening || !Engine.Initialized) return;
            var player = Engine.GetService<IScriptPlayer>()?.TryCast<CustomScriptPlayer>();
            if (player == null) return;
            player.add_OnCommandExecutionStart((Il2CppSystem.Action<Command>)new Action<Command>(Plugin.OnCommand));
            listening = true;
        }
    }
}

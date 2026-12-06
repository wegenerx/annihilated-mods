using BepInEx.Configuration;

namespace AnnihilatedDamage9999
{
    internal static class DamageOptions
    {
        internal const string PluginId = "local.annihilated.damage9999";
        internal static ConfigEntry<bool> Bind(ConfigFile config) =>
            config.Bind("Damage9999", "Enabled", false, "Set landed party attacks against enemies to 9999 damage and bypass Block and Barrier.");
    }
}

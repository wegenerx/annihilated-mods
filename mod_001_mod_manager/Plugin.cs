using System;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using Naninovel.UI;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace AnnihilatedModManager
{
    [BepInPlugin("local.annihilated.modmanager", "Annihilated Mod Manager", "1.3.1")]
    [BepInDependency("local.annihilated.newgameplus", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency(AnnihilatedDamage9999.DamageOptions.PluginId, BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class Plugin : BasePlugin
    {
        internal static Plugin Instance;
        public override void Load()
        {
            Instance = this;
            AddComponent<TitleManager>();
        }
    }

    public sealed class TitleManager : MonoBehaviour
    {
        private TitleNewGameButton original;
        private GameObject entry, staging;
        private Button launchButton;
        private readonly ModSettings settings = new ModSettings();
        private float nextSearch;

        public TitleManager(IntPtr pointer) : base(pointer) { }

        private void Update()
        {
            settings.Refresh();
            if (staging)
            {
                AttachEntry();
                return;
            }
            if (original && original.titleMenu && original.titleMenu.Visible)
            {
                if (entry) return;
            }
            else if (entry) return;
            if (Time.unscaledTime < nextSearch) return;
            nextSearch = Time.unscaledTime + 0.5f;
            try
            {
                foreach (var button in Object.FindObjectsOfType<TitleNewGameButton>())
                {
                    if (!button.titleMenu || !button.titleMenu.Visible ||
                        button.gameObject.name == "NewGamePlusTitleButton") continue;
                    original = button;
                    PrepareEntry();
                    break;
                }
            }
            catch (Exception error)
            {
                Plugin.Instance.Log.LogError(error);
                nextSearch = Time.unscaledTime + 10;
            }
        }

        private void PrepareEntry()
        {
            // Disable and remove the cloned action before activating the native visual.
            staging = new GameObject("ModManagerButtonStaging");
            staging.SetActive(false);
            entry = Instantiate(original.gameObject, staging.transform, false);
            entry.name = "ModManagerTitleButton";
            var action = entry.GetComponent<TitleNewGameButton>();
            action.enabled = false;
            Destroy(action);
            foreach (var behaviour in entry.GetComponentsInChildren<Behaviour>(true))
                if (behaviour && behaviour.GetIl2CppType().FullName == "I2.Loc.Localize")
                    behaviour.enabled = false;
            foreach (var label in entry.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                label.text = "Mod 管理器";
            }

            launchButton = entry.GetComponentInChildren<Button>(true);
            launchButton.onClick = new Button.ButtonClickedEvent();
            launchButton.onClick.AddListener((UnityAction)(Action)Open);
        }

        private void AttachEntry()
        {
            if (original && entry && launchButton)
            {
                var template = original.GetComponent<RectTransform>();
                entry.transform.SetParent(template.parent, false);
                if (!template.parent.GetComponent<LayoutGroup>())
                {
                    var rect = entry.GetComponent<RectTransform>();
                    rect.anchoredPosition = template.anchoredPosition - new Vector2(0, template.rect.height * 2);
                }
                entry.SetActive(true);
                Plugin.Instance.Log.LogInfo("Added Mod manager to the title menu.");
            }
            Destroy(staging);
            staging = null;
        }

        private void Open()
        {
            var stockSettings = original.titleMenu.GetComponentInChildren<TitleSettingsButton>(true);
            if (!stockSettings) return;
            stockSettings.OnButtonClick();
            settings.OpenFromTitle();
        }
    }
}

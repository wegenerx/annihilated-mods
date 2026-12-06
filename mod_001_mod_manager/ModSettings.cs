using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using AnnihilatedDamage9999;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime;
using Naninovel;
using Naninovel.UI;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace AnnihilatedModManager
{
    internal sealed class ModSettings
    {
        private const string NewGamePlusId = "local.annihilated.newgameplus";
        private const string ApplyCaption = "应用并退出游戏";
        private static readonly string[] Names =
            { "随时存档", "宝箱全拿", "多周目", "Unity 退出修复", "跳过出牌 QTE", "一刀 9999" };
        private static readonly int[] Flags =
            { ModuleCatalog.Save, ModuleCatalog.Treasure, ModuleCatalog.NewGamePlus, ModuleCatalog.ExitFix, ModuleCatalog.SkipCardQte, ModuleCatalog.Damage9999 };

        private GameSettingsMenu menu;
        private Toggle tab;
        private Button returnButton, applyButton;
        private TextMeshProUGUI applyLabel;
        private TMP_Dropdown selector, enabled;
        private readonly List<(int Flag, GameObject Row, TMP_Dropdown Dropdown)> details =
            new List<(int, GameObject, TMP_Dropdown)>();
        private Navigation stockReturnNavigation;
        private readonly Dictionary<string, ConfigFile> unloadedConfigs = new Dictionary<string, ConfigFile>();
        private int installed, desired;
        private int[] selectableFlags;
        private bool failed, maskLoaded, canApply;
        private float nextLookup, openUntil;

        internal void OpenFromTitle()
        {
            openUntil = Time.unscaledTime + 5f;
        }

        internal void Refresh()
        {
            try
            {
                if (!menu)
                {
                    if (Time.unscaledTime < nextLookup) return;
                    nextLookup = Time.unscaledTime + 0.3f;
                    menu = Object.FindFirstObjectByType(Il2CppType.Of<GameSettingsMenu>(),
                        FindObjectsInactive.Include)?.TryCast<GameSettingsMenu>();
                    if (!menu) return;
                    failed = maskLoaded = false;
                }
                if (!menu.Visible)
                {
                    maskLoaded = false;
                    return;
                }
                if (failed) return;
                if (!tab) CreatePage();
                if (tab.isOn && !maskLoaded) LoadSelection();
                if (openUntil > 0f && Time.unscaledTime <= openUntil)
                {
                    openUntil = 0f;
                    tab.isOn = true;
                    if (EventSystem.current) EventSystem.current.SetSelectedGameObject(selector.gameObject);
                }
            }
            catch (Exception error)
            {
                failed = true;
                Plugin.Instance.Log.LogError("Could not open Mod settings: " + error);
            }
        }

        private void CreatePage()
        {
            var content = menu.transform.Find("Content");
            var navigation = content?.Find("NavigationPanel");
            var basic = content?.Find("BasicPanel");
            var text = content?.Find("TextPanel");
            var sound = content?.Find("SoundPanel");
            var graphics = basic?.Find("GraphicsPanel");
            var soundTab = navigation?.Find("SoundButton")?.GetComponent<Toggle>();
            var textTab = navigation?.Find("TextButton")?.GetComponent<Toggle>();
            returnButton = content?.Find("ReturnPanel/ReturnButton")?.GetComponent<Button>();
            if (!soundTab || !textTab || !soundTab.group || !graphics || !text || !sound || !returnButton)
                throw new InvalidOperationException("Game settings templates were not found.");

            var staging = new GameObject("ModSettingsStaging", Il2CppType.Of<RectTransform>());
            staging.SetActive(false);
            staging.transform.SetParent(content, false);
            GameObject page = null;
            Toggle newTab = null;
            try
            {
                // Prepare clones while inactive so their stock actions cannot subscribe.
                page = Object.Instantiate(basic.gameObject, staging.transform, false);
                page.name = "ModSettingsPanel";
                page.SetActive(false);
                for (int i = page.transform.childCount - 1; i >= 0; i--)
                    Object.DestroyImmediate(page.transform.GetChild(i).gameObject);

                int available = ModuleCatalog.Available(Paths.GameRootPath);
                var indices = Enumerable.Range(0, Flags.Length).Where(index => (available & Flags[index]) != 0).ToArray();
                if (indices.Length == 0) throw new InvalidOperationException("No selectable modules are installed.");
                selectableFlags = indices.Select(index => Flags[index]).ToArray();
                selector = AddDropdown(graphics, page.transform, "要调整的 Mod：", indices.Select(index => Names[index]).ToArray()).Dropdown;
                enabled = AddDropdown(graphics, page.transform, "启用 Mod：", "关闭", "开启").Dropdown;
                enabled.onValueChanged.AddListener((UnityAction<int>)(index =>
                {
                    int flag = selectableFlags[selector.value];
                    desired = index == 1 ? desired | flag : desired & ~flag;
                    UpdateApplyButton();
                }));
                details.Clear();
                if ((available & ModuleCatalog.NewGamePlus) != 0)
                {
                    var config = PluginConfig(NewGamePlusId);
                    AddOption(graphics, page.transform, ModuleCatalog.NewGamePlus, config.Bind("NewGamePlus", "UseHighestNormalEnemyStats", false),
                        "怪物与战斗收益：", "原版", "最高普通层");
                    AddOption(graphics, page.transform, ModuleCatalog.NewGamePlus, config.Bind("NewGamePlus", "UseLastChapterTreasure", false),
                        "宝箱收益：", "原版", "第 4 章");
                    AddOption(graphics, page.transform, ModuleCatalog.NewGamePlus, config.Bind("NewGamePlus", "UseLastSectionEventExperience", false),
                        "事件经验：", "原版", "第 4 章第 4 节");
                }
                if ((available & ModuleCatalog.Damage9999) != 0)
                    AddOption(graphics, page.transform, ModuleCatalog.Damage9999, DamageOptions.Bind(PluginConfig(DamageOptions.PluginId)),
                        "9999 无视护盾：", "关闭", "开启");
                CreateApplyButton(graphics, page.transform);
                selector.onValueChanged.AddListener((UnityAction<int>)(_ => ShowModule()));

                newTab = Object.Instantiate(soundTab.gameObject, staging.transform, false).GetComponent<Toggle>();
                newTab.name = "ModSettingsButton";
                newTab.gameObject.SetActive(false);
                newTab.group = null;
                newTab.onValueChanged = new Toggle.ToggleEvent();
                newTab.SetIsOnWithoutNotify(false);
                newTab.group = soundTab.group;
                RemoveNavigationFallback(newTab.gameObject);
                SetCaption(newTab.GetComponentInChildren<TextMeshProUGUI>(true), "Mod 管理器", true);
                var tabNavigation = newTab.navigation;
                tabNavigation.selectOnLeft = soundTab;
                tabNavigation.selectOnDown = selector;
                newTab.navigation = tabNavigation;
                newTab.onValueChanged.AddListener((UnityAction<bool>)(selected =>
                {
                    if (selected)
                    {
                        stockReturnNavigation = returnButton.navigation;
                        basic.gameObject.SetActive(false);
                        text.gameObject.SetActive(false);
                        sound.gameObject.SetActive(false);
                        if (!maskLoaded) LoadSelection();
                    }
                    page.SetActive(selected);
                    if (selected) ShowModule();
                    else returnButton.navigation = stockReturnNavigation;
                }));

                page.transform.SetParent(content, false);
                page.transform.SetSiblingIndex(sound.GetSiblingIndex() + 1);
                newTab.transform.SetParent(navigation, false);
                newTab.transform.SetSiblingIndex(soundTab.transform.GetSiblingIndex() + 1);
                SetCaption(textTab.GetComponentInChildren<TextMeshProUGUI>(true), "文件", false);
                tab = newTab;
                newTab.gameObject.SetActive(true);
                var soundNavigation = soundTab.navigation;
                soundNavigation.selectOnRight = newTab;
                soundTab.navigation = soundNavigation;
                LayoutRebuilder.MarkLayoutForRebuild(content.GetComponent<RectTransform>());
                Plugin.Instance.Log.LogInfo("Added Mod Manager to game settings.");
            }
            catch
            {
                tab = null;
                if (newTab) Object.Destroy(newTab.gameObject);
                if (page) Object.Destroy(page);
                throw;
            }
            finally
            {
                Object.Destroy(staging);
            }
        }

        private ConfigFile PluginConfig(string id)
        {
            // Share the running plugin's ConfigFile so changes take effect immediately
            // and a second instance cannot overwrite its values on disk.
            var chainloader = IL2CPPChainloader.Instance;
            if (chainloader.Plugins.TryGetValue(id, out var info) && info.Instance is BasePlugin plugin)
                return plugin.Config;
            if (!unloadedConfigs.TryGetValue(id, out var config))
                unloadedConfigs[id] = config = new ConfigFile(Path.Combine(Paths.ConfigPath, id + ".cfg"), false);
            return config;
        }

        private void AddOption(Transform template, Transform page, int flag, ConfigEntry<bool> value,
            string label, string off, string on)
        {
            var row = AddDropdown(template, page, label, off, on);
            row.Dropdown.SetValueWithoutNotify(value.Value ? 1 : 0);
            row.Dropdown.RefreshShownValue();
            row.Dropdown.onValueChanged.AddListener((UnityAction<int>)(index => value.Value = index == 1));
            row.Row.SetActive(false);
            details.Add((flag, row.Row, row.Dropdown));
        }

        private void LoadSelection()
        {
            maskLoaded = true;
            try
            {
                desired = installed = ModuleCatalog.ReadInstalled(Paths.GameRootPath);
                canApply = true;
            }
            catch (Exception error)
            {
                canApply = false;
                Plugin.Instance.Log.LogError(error);
            }
            ShowModule();
        }

        private void ShowModule()
        {
            int flag = selectableFlags[selector.value];
            enabled.SetValueWithoutNotify((desired & flag) != 0 ? 1 : 0);
            enabled.RefreshShownValue();
            enabled.interactable = canApply;
            foreach (var row in details) row.Row.SetActive(row.Flag == flag);
            UpdateApplyButton();
        }

        private void UpdateApplyButton()
        {
            applyButton.interactable = canApply && installed != desired;
            applyLabel.text = canApply ? ApplyCaption : "无法识别已安装的 Mod 文件";
            if (!tab || !tab.isOn) return;

            var controls = new List<Selectable> { tab, selector };
            if (enabled.interactable) controls.Add(enabled);
            foreach (var row in details)
                if (row.Row.activeSelf) controls.Add(row.Dropdown);
            if (applyButton.interactable) controls.Add(applyButton);
            controls.Add(returnButton);
            for (int i = 0; i < controls.Count; i++)
            {
                var nav = controls[i].navigation;
                nav.mode = Navigation.Mode.Explicit;
                if (i > 0) nav.selectOnUp = controls[i - 1];
                if (i < controls.Count - 1) nav.selectOnDown = controls[i + 1];
                controls[i].navigation = nav;
            }
        }

        private void CreateApplyButton(Transform graphics, Transform page)
        {
            var row = Object.Instantiate(graphics.gameObject, page, false);
            row.name = "ApplyModSettingsPanel";
            for (int i = row.transform.childCount - 1; i >= 0; i--)
                Object.DestroyImmediate(row.transform.GetChild(i).gameObject);
            RemoveNavigationFallback(row);
            applyButton = Object.Instantiate(returnButton.gameObject, row.transform, false).GetComponent<Button>();
            applyButton.name = "ApplyModSettingsButton";
            foreach (var behaviour in applyButton.GetComponents<ScriptableButton>())
                Object.DestroyImmediate(behaviour);
            RemoveNavigationFallback(applyButton.gameObject);
            applyButton.onClick = new Button.ButtonClickedEvent();
            applyButton.onClick.AddListener((UnityAction)(Action)Apply);
            var rect = applyButton.GetComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            applyLabel = applyButton.GetComponentInChildren<TextMeshProUGUI>(true);
            SetCaption(applyLabel, ApplyCaption, true);
        }

        private void Apply()
        {
            if (!canApply || installed == desired) return;
            try
            {
                var helper = Path.Combine(ModuleCatalog.Home(Paths.GameRootPath), "ApplyModules.exe");
                using (var worker = Process.Start(new ProcessStartInfo(helper, Environment.ProcessId + " " + desired)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                }))
                {
                    if (worker == null) throw new IOException("Module helper did not start.");
                }
                applyButton.interactable = false;
                applyLabel.text = "正在退出";
                Application.Quit();
            }
            catch (Exception error)
            {
                Plugin.Instance.Log.LogError(error);
                applyLabel.text = "无法应用 Mod 设置";
            }
        }

        private static (GameObject Row, TMP_Dropdown Dropdown) AddDropdown(
            Transform template, Transform page, string caption, params string[] values)
        {
            var row = Object.Instantiate(template.gameObject, page, false);
            row.name = caption;
            var dropdown = row.GetComponentInChildren<TMP_Dropdown>(true);
            var label = row.transform.Find("Label")?.GetComponent<TextMeshProUGUI>();
            if (!dropdown || !label) throw new InvalidOperationException("The stock graphics dropdown has changed.");
            var graphicsSetting = dropdown.GetComponent<CustomGameSettingsGraphicsDropdown>();
            if (graphicsSetting) Object.DestroyImmediate(graphicsSetting);
            RemoveNavigationFallback(row);
            SetCaption(label, caption, true);
            dropdown.onValueChanged = new TMP_Dropdown.DropdownEvent();
            dropdown.ClearOptions();
            var options = new Il2CppSystem.Collections.Generic.List<string>();
            foreach (string value in values) options.Add(value);
            dropdown.AddOptions(options);
            dropdown.SetValueWithoutNotify(0);
            dropdown.RefreshShownValue();
            return (row, dropdown);
        }

        private static void SetCaption(TextMeshProUGUI label, string value, bool cloned)
        {
            if (!label) throw new InvalidOperationException("The stock settings label was not found.");
            foreach (var component in label.GetComponents<Behaviour>())
            {
                if (!component) continue;
                string type = component.GetIl2CppType().Name;
                if (cloned && (type == "LocalizationController" || type == "ManagedTextProvider" || type == "Localize"))
                    Object.DestroyImmediate(component);
                else if (type == "LocalizationController") component.enabled = false;
            }
            label.text = value;
        }

        private static void RemoveNavigationFallback(GameObject root)
        {
            foreach (var component in root.GetComponentsInChildren<Behaviour>(true))
                if (component && component.GetIl2CppType().Name == "NavigationFallback")
                    Object.DestroyImmediate(component);
        }
    }
}

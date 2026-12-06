using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.Attributes;
using Naninovel;
using Naninovel.Commands;
using Naninovel.UI;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace AnnihilatedNewGamePlus
{
    [BepInPlugin("local.annihilated.newgameplus", "Annihilated New Game Plus", "1.4.1")]
    public sealed class Plugin : BasePlugin
    {
        internal static Plugin Instance;
        internal static TitleNewGameButton NewGame;
        internal static TitleNewGameButton NewGamePlusButton;
        internal static bool CloningTitleButton;
        internal static Action OpenNewGamePlus;
        internal static Progress Pending;
        internal static bool Starting;
        internal static History History;

        internal static ICustomVariableManager Variables { get { return Engine.GetService<ICustomVariableManager>(); } }
        internal static ItemService Items { get { return Engine.GetService<ItemService>(); } }

        public override void Load()
        {
            // Script command positions below are from Steam build 26845264.
            string assemblyPath = Path.Combine(Paths.GameRootPath, "GameAssembly.dll");
            using (var assembly = File.OpenRead(assemblyPath))
            using (var sha256 = SHA256.Create())
            {
                string hash = Convert.ToHexString(sha256.ComputeHash(assembly));
                if (hash != "AB27FAA27ABF2AE18431C1586662C0B4720F7F59DACEAF6399B6B5BB9F2C8E39"
                    && hash != "8C3FE4891351BB40BF6852B11212F360A9983D40D86CC498F489F0C537DAAA90"
                    && hash != "C98771DBC84FB98AA7709CFAA3A0759D34ABD99FEA94056E00154DB42A4BB402"
                    && hash != "582FCC701C697362E7C70ED076054C45B4E1234681C7155201CC4AE9E67972E2"
                    && hash != "F13E822CCFB403D1E177910E2792ACD3E8E1A1B5C71F0593FAC16C912C56F064"
                    && hash != "05039F4EA2090456F3701257C4EB2D29825C045D1867580B416CC80F69049C6E")
                {
                    Log.LogWarning("New Game Plus is disabled on this unknown Steam build.");
                    return;
                }
            }
            Instance = this;
            History = new History(Application.persistentDataPath);
            Harmony.CreateAndPatchAll(typeof(Plugin));
            EnemyDifficulty.Install(Config);
            RewardDifficulty.Install(Config);
            AddComponent<TitlePicker>();
            Log.LogInfo("New Game Plus hooks installed.");
        }

        [HarmonyPatch(typeof(TitleNewGameButton), "Awake"), HarmonyPostfix]
        private static void RememberTitle(TitleNewGameButton __instance)
        {
            if (!CloningTitleButton) NewGame = __instance;
        }

        [HarmonyPatch(typeof(TitleNewGameButton), "OnButtonClick"), HarmonyPrefix]
        private static bool StartRegularGame(TitleNewGameButton __instance)
        {
            if (NewGamePlusButton && __instance == NewGamePlusButton)
            {
                OpenNewGamePlus?.Invoke();
                return false;
            }
            if (!Starting) Pending = null;
            return true;
        }

        internal static bool Unlocked()
        {
            if (History.HasSnapshots) return true;
            var vars = Variables;
            if (vars == null) return false;
            return new[] { "Hero", "Warrior", "Mage" }.Any(role => Progress.Positive(vars.GetVariableValue("G_gameClear" + role + "Count")))
                || new[] { "hero", "warrior", "warrior_hakoniwa", "warriorKill", "warriorAfterGlitch",
                    "warriorAfterGlitch_hakoniwa", "mageMaryoku", "mageNotMaryokuSuki", "mageNotMaryokuIssyo",
                    "mageNotMaryokuSpecialWin", "priestLowLoop", "priestHighLoop", "priestNod", "priestNodAfterLowSan" }
                    .Any(ending => vars.GetVariableValue("G_xSwitchEndingSeen_" + ending) == "1");
        }

        private static void RecordClear(SteamAchievement __instance)
        {
            var spot = __instance.PlaybackSpot;
            if (spot.ScriptName != "Ending" || spot.LineIndex < 404 || spot.LineIndex > 407) return;
            string key = __instance.Key;
            if (key == null || !key.StartsWith("ACH_CLEAR_", StringComparison.Ordinal)) return;
            try
            {
                var inventory = Items.inventory;
                var equipment = new List<string>();
                for (int index = 0; index < inventory.items.Count; index++)
                    equipment.Add(JsonUtility.ToJson(inventory.items[index]));
                var route = key.Substring("ACH_CLEAR_".Length).ToLowerInvariant();
                var progress = Progress.Capture(route, null, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                    Variables.GetVariableValue, equipment);
                History.Add(progress);
                Instance.Log.LogInfo("Recorded completion snapshot for " + route + ".");
            }
            catch (Exception e) { Instance.Log.LogError("Could not record completion: " + e); }
        }

        internal static void OnCommand(Command command)
        {

            if (command == null) return;
            var spot = command.PlaybackSpot;
            string script = spot.ScriptName;
            int line = spot.LineIndex;
            if (script == "Ending" && line >= 404 && line <= 407 && command.ShouldExecute)
            {
                var clear = command.TryCast<SteamAchievement>();
                if (clear != null) RecordClear(clear);
            }
            if (!(script == "First" && (line == 220 || line == 237) && Pending != null)
                && !(script == "Opening" && line == 354)
                && !(script == "Func" && (line == 936 || line == 938))) return;

            try
            {
                var vars = Variables;
                // Apply the level before the game computes the new character stats.
                if (script == "First" && line == 220 && vars.GetVariableValue("tempCharacter") == "player")
                    Apply(vars, Pending, "player", Progress.Experience.Concat(Progress.Allocation));
                if (script == "First" && line == 237)
                {
                    Apply(vars, Pending, "player", Progress.Allocation);
                    vars.SetVariableValue(EnemyDifficulty.RunMarker, "1");
                    vars.SetVariableValue("ngPlusPending", JsonSerializer.Serialize(Pending));
                    foreach (string role in Progress.Partners)
                        foreach (string field in Progress.Experience)
                            vars.SetVariableValue("ngPlus" + role + field, Pending.Get("partner" + role + field));
                    Instance.Log.LogInfo("Inherited player level " + vars.GetVariableValue("playerLv") + ".");
                    Pending = null;
                }
                // The original tutorial resets the backpack immediately before this command.
                if (script == "Opening")
                {
                    string payload = vars.GetVariableValue("ngPlusPending");
                    if (string.IsNullOrEmpty(payload)) return;
                    var progress = JsonSerializer.Deserialize<Progress>(payload);
                    var equipment = progress.Equipment.Select(JsonUtility.FromJson<ItemData>).ToArray();
                    if (equipment.Any(item => item == null || string.IsNullOrEmpty(item.resourceName)))
                        throw new InvalidDataException("Inherited equipment could not be loaded.");
                    var service = Items;
                    var inventory = service.inventory;
                    // Keep the normal starter sword when the inherited equipment has none.
                    if (equipment.Any(item => item.resourceName == "ironSword"))
                        for (int slot = inventory.items.Count - 1; slot >= 0; slot--)
                            if (inventory.items[slot].resourceName == "ironSword") inventory.items.RemoveAt(slot);
                    foreach (var item in equipment)
                    {
                        item.isUsed = false;
                        inventory.items.Add(item);
                        if (!inventory.gotItemResourceNames.Contains(item.resourceName))
                            inventory.gotItemResourceNames.Add(item.resourceName);
                        if (!inventory.gotItemResourceNamesNotPriced.Contains(item.resourceName))
                            inventory.gotItemResourceNamesNotPriced.Add(item.resourceName);
                    }
                    if (inventory.items.Count > service.GetMaxItemSlots())
                        service.SetMaxItemSlots(inventory.items.Count);
                    inventory.UpdateItemSlotNum();
                    service.RefreshLoadedItemUseEffectTypes();
                    vars.SetVariableValue("ngPlusPending", "");
                    Instance.Log.LogInfo("Inherited " + equipment.Length + " equipment entries.");
                }
                if (script == "Func")
                {
                    string role = vars.GetVariableValue("partnerCharacter");
                    if (!Progress.Partners.Contains(role)) return;
                    string level = vars.GetVariableValue("ngPlus" + role + "Lv");
                    if (!Progress.Positive(level)) return;
                    if (line == 936 && int.Parse(level, CultureInfo.InvariantCulture) >=
                        int.Parse(vars.GetVariableValue("partnerLv"), CultureInfo.InvariantCulture))
                        vars.SetVariableValue("partnerLv", level);
                    if (line == 938 && vars.GetVariableValue("partnerLv") == level)
                    {
                        foreach (string field in new[] { "Exp", "NextExp", "MaxNextExp" })
                            SetPresent(vars, "partner" + field, vars.GetVariableValue("ngPlus" + role + field));
                        foreach (string field in Progress.Experience)
                            vars.SetVariableValue("ngPlus" + role + field, "");
                    }
                }
            }
            catch (Exception e) { Instance.Log.LogError("Could not apply inheritance at " + script + ":" + line + ": " + e); }
        }

        private static void Apply(ICustomVariableManager vars, Progress progress, string prefix, IEnumerable<string> fields)
        {
            foreach (string field in fields) SetPresent(vars, prefix + field, progress.Get(prefix + field));
        }

        private static void SetPresent(ICustomVariableManager vars, string key, string value)
        {
            if (!string.IsNullOrEmpty(value)) vars.SetVariableValue(key, value);
        }
    }

    public sealed class TitlePicker : MonoBehaviour
    {
        private const int PageSize = 5;
        private GameObject entry;
        private GameObject panel;
        private TMP_FontAsset font;
        private RectTransform canvas;
        private float refreshAt;
        private List<Progress> choices;
        private Progress selected;
        private int page;
        private bool legacy;
        private bool listening;

        public TitlePicker(IntPtr pointer) : base(pointer) { }

        private void Update()
        {
            if (Time.unscaledTime < refreshAt) return;
            refreshAt = Time.unscaledTime + 0.3f;
            if (Engine.Initialized && !listening)
            {
                try
                {
                    var player = Engine.GetService<IScriptPlayer>().Cast<CustomScriptPlayer>();
                    player.add_OnCommandExecutionStart((Il2CppSystem.Action<Command>)new Action<Command>(Plugin.OnCommand));
                    listening = true;
                    Plugin.Instance.Log.LogInfo("Watching game script commands.");
                }
                catch (Exception e)
                {
                    Plugin.Instance.Log.LogError("Could not connect game script events: " + e);
                    refreshAt = Time.unscaledTime + 10;
                    return;
                }
            }
            if (!listening || !Plugin.NewGame || !Plugin.NewGame.titleMenu ||
                !Plugin.NewGame.titleMenu.Visible)
            {
                if (entry) entry.SetActive(false);
                Close();
                return;
            }
            try
            {
                bool unlocked = Plugin.Unlocked();
                if (unlocked && !entry) CreateEntry();
                if (entry && entry.activeSelf != unlocked) entry.SetActive(unlocked);
            }
            catch (Exception e)
            {
                Plugin.Instance.Log.LogError("Could not create the title entry: " + e);
                refreshAt = Time.unscaledTime + 10;
            }
        }

        private void CreateEntry()
        {
            var original = Plugin.NewGame.GetComponent<RectTransform>();
            var titleCanvas = original.GetComponentInParent<Canvas>();
            if (!titleCanvas) throw new InvalidOperationException("Title canvas was unavailable.");
            canvas = titleCanvas.GetComponent<RectTransform>();

            // Preserve the native Selectable, sprites, navigation, and label styling.
            Plugin.CloningTitleButton = true;
            try
            {
                entry = Instantiate(original.gameObject, original.parent, false);
                entry.name = "NewGamePlusTitleButton";
                Plugin.NewGamePlusButton = entry.GetComponent<TitleNewGameButton>();
                Plugin.OpenNewGamePlus = Open;
                foreach (var component in entry.GetComponentsInChildren<Behaviour>(true))
                    if (component && component.GetIl2CppType().FullName == "I2.Loc.Localize")
                        component.enabled = false;
                foreach (var label in entry.GetComponentsInChildren<TextMeshProUGUI>(true))
                {
                    if (!font) font = label.font;
                    label.text = "多周目";
                }

                entry.transform.SetSiblingIndex(original.GetSiblingIndex() + 1);
                if (!original.parent.GetComponent<LayoutGroup>())
                {
                    var rect = entry.GetComponent<RectTransform>();
                    rect.anchoredPosition = original.anchoredPosition - new Vector2(0, original.rect.height);
                }
            }
            finally { Plugin.CloningTitleButton = false; }
            Plugin.Instance.Log.LogInfo("Added 多周目 to the title menu.");
        }

        private void Open() { LoadSources(!Plugin.History.HasSnapshots); }

        private void LoadSources(bool import)
        {
            legacy = import;
            page = 0;
            choices = Plugin.History.List(legacy, message => Plugin.Instance.Log.LogWarning(message));
            selected = legacy ? null : choices.FirstOrDefault();
            Show();
        }

        private void Close()
        {
            if (panel) { panel.SetActive(false); Destroy(panel); panel = null; }
        }

        private void Show()
        {
            Close();
            panel = new GameObject("NewGamePlusPicker", Il2CppInterop.Runtime.Il2CppType.Of<RectTransform>());
            var overlay = panel.GetComponent<RectTransform>();
            overlay.SetParent(canvas, false);
            overlay.anchorMin = Vector2.zero;
            overlay.anchorMax = Vector2.one;
            overlay.offsetMin = overlay.offsetMax = Vector2.zero;
            panel.AddComponent<Image>().color = new Color(0, 0, 0, 0.79f);
            var body = Rect(overlay, "NewGamePlusPanel", 0, 0, 700, 495);
            body.gameObject.AddComponent<Image>().color = new Color(0.10f, 0.12f, 0.16f, 1);
            Text(body, legacy ? "多周目 · 选择旧存档" : "多周目 · 选择通关记录", 0, 209, 650, 43, 29);
            string note = legacy ? "旧版未记录通关时的装备。请选择一个存档作为继承来源。" :
                "默认选中最近一次通关。你也可以选择下方的其他记录。";
            Text(body, note, 0, 165, 650, 43, 19);
            foreach (var pair in choices.Skip(page * PageSize).Take(PageSize).Select((progress, row) => (progress, row)))
            {
                var progress = pair.progress;
                string label = (ReferenceEquals(selected, progress) ? "已选  " : "") +
                    (legacy ? Slot(progress.Source) : Route(progress.Route)) + "  " + progress.Date +
                    "  Lv." + progress.Get("playerLv") + "  装备 " + progress.Equipment.Count;
                Button(body, label, 0, 113 - pair.row * 47, 626, 39, () => { selected = progress; Show(); });
            }
            if (choices.Count == 0) Text(body, "这里没有可用的继承记录。", 0, 67, 630, 50, 22);
            if (page > 0) Button(body, "上一页", -250, -144, 110, 34, () => { page--; Show(); });
            if ((page + 1) * PageSize < choices.Count)
                Button(body, "下一页", 250, -144, 110, 34, () => { page++; Show(); });
            if (choices.Count > 0)
                Text(body, (page + 1) + " / " + ((choices.Count + PageSize - 1) / PageSize), 0, -144, 150, 34, 18);
            Button(body, "返回", -244, -202, 125, 42, Close);
            if (!legacy || Plugin.History.HasSnapshots)
                Button(body, legacy ? "通关记录" : "选择旧档", -70, -202, 150, 42, () => LoadSources(!legacy));
            var start = Button(body, "开始下一周目", 185, -202, 214, 42, Start);
            start.interactable = selected != null;
        }

        private void Start()
        {
            if (selected == null) return;
            Plugin.Pending = selected;
            Plugin.Starting = true;
            try
            {
                Close();
                Plugin.NewGame.OnButtonClick();
            }
            catch (Exception e)
            {
                Plugin.Pending = null;
                Plugin.Instance.Log.LogError("Could not launch New Game Plus: " + e);
                Show();
            }
            finally { Plugin.Starting = false; }
        }

        [HideFromIl2Cpp]
        private Button Button(Transform parent, string title, float x, float y, float w, float h, Action click)
        {
            var rect = Rect(parent, "NewGamePlusButton", x, y, w, h);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = new Color(0.18f, 0.24f, 0.33f);
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener((UnityAction)click);
            Text(rect, title, 0, 0, w - 8, h, 22);
            return button;
        }

        private void Text(Transform parent, string value, float x, float y, float w, float h, float size)
        {
            var text = Rect(parent, "NewGamePlusText", x, y, w, h).gameObject.AddComponent<TextMeshProUGUI>();
            text.font = font;
            text.fontSize = size;
            text.color = Color.white;
            text.alignment = TextAlignmentOptions.Center;
            text.raycastTarget = false;
            text.text = value;
        }

        private static RectTransform Rect(Transform parent, string name, float x, float y, float w, float h)
        {
            var item = new GameObject(name, Il2CppInterop.Runtime.Il2CppType.Of<RectTransform>()).GetComponent<RectTransform>();
            item.SetParent(parent, false);
            item.anchorMin = item.anchorMax = new Vector2(0.5f, 0.5f);
            item.sizeDelta = new Vector2(w, h);
            item.anchoredPosition = new Vector2(x, y);
            return item;
        }

        private static string Route(string route)
        {
            switch (route)
            {
                case "hero": return "勇者";
                case "warrior": return "战士";
                case "mage": return "魔法师";
                case "priest": return "牧师";
                default: return "通关";
            }
        }

        private static string Slot(string name)
        {
            return name.StartsWith("GameQuickSave", StringComparison.Ordinal)
                ? "快速存档 " + name.Substring(13) : "存档 " + name.Substring(8);
        }
    }
}






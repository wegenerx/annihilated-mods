using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine;

namespace AnnihilatedSkipCardQte
{
    // BepInEx port of Skip Card QTE v1.2 by 脆皮水母.
    [BepInPlugin(Id, "Skip Card QTE", "1.2.0")]
    public sealed class Plugin : BasePlugin
    {
        internal const string Id = "local.annihilated.skipcardqte";
        internal static Plugin Instance;

        public override void Load()
        {
            Instance = this;
            var harmony = new Harmony(Id);
            try
            {
                AddComponent<CardTiming>();
                harmony.PatchAll(typeof(CardTiming));
                Log.LogInfo("Card timing skip is ready. Press F8 to toggle.");
            }
            catch
            {
                harmony.UnpatchSelf();
                throw;
            }
        }
    }

    public sealed class CardTiming : MonoBehaviour
    {
        private sealed class Visibility
        {
            internal readonly Canvas Canvas;
            private readonly bool wasEnabled;

            internal Visibility(Canvas canvas)
            {
                Canvas = canvas;
                wasEnabled = canvas.enabled;
            }

            internal void SetVisible(bool restore)
            {
                if (Canvas) Canvas.enabled = restore && wasEnabled;
            }
        }

        private static readonly List<Visibility> Previews = new List<Visibility>();
        private static readonly Queue<(AttackBar Bar, Visibility Visibility)> Pending =
            new Queue<(AttackBar, Visibility)>();
        private static AttackBar resolvingBar;
        private static bool skip = true;
        private static bool reportedStealCheckFailure;
        private bool f8WasDown;
        private long statusUntil;

        public CardTiming(IntPtr pointer) : base(pointer) { }

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int virtualKey);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        [HarmonyPatch(typeof(AttackBar), nameof(AttackBar.IsHit), typeof(ColorSection)), HarmonyPrefix]
        private static bool ForceHit(AttackBar __instance, ref bool __result)
        {
            if (!resolvingBar || resolvingBar.Pointer != __instance.Pointer) return true;
            __result = true;
            return false;
        }

        [HarmonyPatch(typeof(AttackBar), nameof(AttackBar.Initialize),
            typeof(ItemData), typeof(bool), typeof(int), typeof(string), typeof(AttackBarPreviewOptions)), HarmonyPostfix]
        private static void HidePreview(AttackBar __instance, bool __1)
        {
            if (!__1) return;
            try
            {
                Canvas canvas = __instance.myCanvas;
                if (!canvas) return;
                Previews.RemoveAll(entry => !entry.Canvas);
                if (Previews.Exists(entry => entry.Canvas.Pointer == canvas.Pointer)) return;
                var visibility = new Visibility(canvas);
                Previews.Add(visibility);
                if (skip) visibility.SetVisible(false);
            }
            catch (Exception error)
            {
                Plugin.Instance.Log.LogWarning("Could not hide QTE preview: " + error);
            }
        }

        [HarmonyPatch(typeof(AttackBar), nameof(AttackBar.ResetBar), typeof(float)), HarmonyPostfix]
        private static void QueueTiming(AttackBar __instance)
        {
            try
            {
                var bar = __instance;
                if (!skip || resolvingBar || bar.isPreviewMode || bar.isEnded
                    || bar.initializedItemData == null || bar.allowedClicks <= 0
                    || bar.barExecutionCompletionSource == null) return;

                string actor = bar.attackBarActorId;
                if (string.IsNullOrEmpty(actor)) actor = NaniFunctions.GetValue("turnCharacter");
                if (actor != "player" && actor != "partner") return;
                if (!TrySelectPosition(bar, out _)) return;
                Canvas canvas = bar.myCanvas;
                if (!canvas) return;
                var visibility = new Visibility(canvas);
                visibility.SetVisible(false);
                Pending.Enqueue((bar, visibility));
            }
            catch (Exception error)
            {
                Plugin.Instance.Log.LogWarning("Could not prepare card timing skip: " + error);
            }
        }

        private void Update()
        {
            bool down = (GetAsyncKeyState(0x77) & 0x8000) != 0;
            bool pressed = down && !f8WasDown;
            f8WasDown = down;
            if (!pressed) return;
            GetWindowThreadProcessId(GetForegroundWindow(), out uint processId);
            if (processId != (uint)Environment.ProcessId) return;

            skip = !skip;
            Previews.RemoveAll(entry => !entry.Canvas);
            foreach (var preview in Previews) preview.SetVisible(!skip);
            statusUntil = Environment.TickCount64 + 2200;
            Plugin.Instance.Log.LogInfo(StatusMessage);
        }

        private static string StatusMessage => skip ? "F8  |  QTE SKIP ON" : "F8  |  QTE SKIP OFF";

        private void OnGUI()
        {
            if (Environment.TickCount64 >= statusUntil) return;
            Matrix4x4 matrix = GUI.matrix;
            try
            {
                GUI.matrix = matrix * Matrix4x4.Scale(new Vector3(2f, 2f, 1f));
                GUI.Box(new Rect(8f, 8f, 190f, 28f), StatusMessage);
            }
            finally
            {
                GUI.matrix = matrix;
            }
        }

        private void LateUpdate()
        {
            if (Pending.Count == 0) return;
            var (bar, visibility) = Pending.Dequeue();
            if (skip && bar) ResolveTiming(bar, visibility);
            else visibility.SetVisible(true);
        }

        private static void ResolveTiming(AttackBar bar, Visibility visibility)
        {
            bool completed = false;
            int clicks = 0;
            try
            {
                resolvingBar = bar;
                var execution = bar.barExecutionCompletionSource;
                int remaining = bar.allowedClicks;
                while (remaining-- > 0 && execution != null && !execution.Task.IsCompleted && !bar.isEnded)
                {
                    var click = bar.clickCompletionSource;
                    if (click == null || click.Task.IsCompleted || !TrySelectPosition(bar, out float position)) break;
                    float absolute = bar.GetAbsolutePosition(position);
                    bar.SetPrimaryCursorPositionX(absolute);
                    bar.stopPosition = absolute;
                    bar.relativeStopPositions.Add(position);
                    bar.currentClicks++;
                    if (!click.TrySetResult(true)) break;
                    clicks++;
                }
                completed = clicks > 0 && execution.Task.IsCompleted;
                if (completed) Plugin.Instance.Log.LogInfo($"Native card timing completed after {clicks} click(s).");
                else Plugin.Instance.Log.LogWarning($"Native card timing did not complete after {clicks} click(s). Restoring input.");
            }
            catch (Exception error)
            {
                Plugin.Instance.Log.LogWarning("Could not finish card timing skip: " + error);
            }
            finally
            {
                resolvingBar = null;
                if (!completed) visibility.SetVisible(true);
            }
        }

        private static bool TrySelectPosition(AttackBar bar, out float position)
        {
            position = 0f;
            if (!bar.RequiresSectionHit) return true;
            var forecast = bar.BattleForecastSections;
            if (forecast == null) return false;

            var sections = bar.colorSections;
            var boundaries = new SortedSet<float> { 0f, 0.5f, 1f };
            float width = bar.GetAbsolutePosition(1f) - bar.GetAbsolutePosition(0f);
            float cursorRadius = width > 0f ? bar.cursorWidth / (2f * width) : 0f;
            for (int index = 0; sections != null && index < sections.Count; index++)
            {
                var section = sections[index];
                if (section == null) continue;
                float start = section.SectionStart;
                float end = section.SectionEnd;
                if (!float.IsFinite(start) || !float.IsFinite(end)) continue;
                boundaries.Add(Math.Clamp(start, 0f, 1f));
                boundaries.Add(Math.Clamp(end, 0f, 1f));
                boundaries.Add(Math.Clamp((start + end) / 2f, 0f, 1f));
                boundaries.Add(Math.Clamp(start - cursorRadius, 0f, 1f));
                boundaries.Add(Math.Clamp(end + cursorRadius, 0f, 1f));
            }

            var candidates = new List<float>(boundaries.Count * 2);
            float previous = 0f;
            foreach (float boundary in boundaries)
            {
                if (boundary > previous) candidates.Add((boundary + previous) / 2f);
                candidates.Add(boundary);
                previous = boundary;
            }

            try
            {
                if (HasSteal(sections) && RankPositions(bar, forecast, candidates, true, out position)) return true;
            }
            catch (Exception error)
            {
                if (!reportedStealCheckFailure)
                {
                    reportedStealCheckFailure = true;
                    Plugin.Instance.Log.LogWarning("Could not prioritize stealing. Using normal QTE ranking: " + error.Message);
                }
            }
            return RankPositions(bar, forecast, candidates, false, out position);
        }

        private static bool RankPositions(AttackBar bar, Il2CppSystem.Collections.Generic.IReadOnlyList<ColorSection> forecast,
            List<float> candidates, bool prioritizeSteal, out float position)
        {
            position = 0f;
            bool found = false;
            (bool Steal, int Hits, float Damage, float Center) best = default;
            foreach (float candidate in candidates)
            {
                float absolute = bar.GetAbsolutePosition(candidate);
                var hits = bar.GetBattleForecastSectionsAt(absolute, forecast);
                bool steal = false;
                if (prioritizeSteal)
                {
                    var targets = bar.ListClickTargetSection(absolute);
                    steal = HasSteal(targets.Item1) || HasSteal(targets.Item2);
                }
                int hitCount = 0;
                float damage = 0f;
                for (int index = 0; hits != null && index < hits.Count; index++)
                {
                    var hit = hits[index];
                    if (hit == null) continue;
                    hitCount++;
                    damage += Math.Max(0f, hit.Damage);
                }
                if (!steal && hitCount == 0) continue;
                var score = (steal, hitCount, damage, -Math.Abs(candidate - 0.5f));
                if (found && score.CompareTo(best) <= 0) continue;
                best = score;
                position = candidate;
                found = true;
            }
            return found;
        }

        private static bool HasSteal(Il2CppSystem.Collections.Generic.List<ColorSection> sections)
        {
            for (int index = 0; sections != null && index < sections.Count; index++)
            {
                var options = sections[index]?.Options;
                for (int option = 0; options != null && option < options.Count; option++)
                {
                    if (options[option]?.Type == ColorSectionOptionType.StealWeapon) return true;
                }
            }
            return false;
        }
    }
}

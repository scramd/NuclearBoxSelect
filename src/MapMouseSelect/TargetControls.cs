using System.Collections.Generic;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using ToggleButton = TargetListSelector_ToggleButton;

namespace MapMouseSelect
{
    [HarmonyPatch(typeof(TargetListSelector), "Start")]
    internal static class TargetControls
    {
        private static void Postfix(TargetListSelector __instance, List<TargetListSelector_UnitItem> ___listItems,
            Color ___clearColor)
        {
            var selector = __instance;
            var factions = selector.toggleFactionItems;
            var enemy = factions.Find(button => !button.sameFaction);
            if (enemy == null || selector.toggleLaser == null) return;

            var buttons = enemy.transform.parent;
            var header = buttons.parent.Find("Header") as RectTransform;
            if (header != null)
            {
                // Copy only the frame and text. The stock Clear Targets button has a serialized DeselectAll call.
                var frame = Object.Instantiate(enemy.image, header.parent);
                frame.name = "ClearStale";
                var rect = frame.rectTransform;
                rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one;
                rect.sizeDelta = new Vector2(100, 20);
                rect.anchoredPosition = new Vector2(-15, -7);
                var label = Object.Instantiate(enemy.label, rect);
                label.text = "CLEAR STALE";
                label.raycastTarget = false;
                frame.color = label.color = ___clearColor;
                var action = frame.gameObject.AddComponent<Button>();
                action.targetGraphic = frame;
                action.navigation = new Navigation { mode = Navigation.Mode.None };
                action.onClick.AddListener(() => ClearStale(selector, ___listItems));
            }

            if (factions.Count != 2 || selector.toggleLaser.transform.parent != buttons) return;
            var left = (RectTransform)enemy.transform;
            var right = (RectTransform)selector.toggleLaser.transform;
            var gap = right.anchoredPosition.x - left.anchoredPosition.x;
            if (gap < 2 * left.rect.width) return;

            // The vacant slot above GND uses the same anchors and spacing as ENEMY and LASER.
            var context = AccessTools.Field(typeof(ToggleButton), "context");
            var neutral = Object.Instantiate(enemy, buttons);
            neutral.name = "NeutralToggle";
            neutral.label.text = "NTL";
            ((RectTransform)neutral.transform).anchoredPosition = (left.anchoredPosition + right.anchoredPosition) / 2;
            context.SetValue(neutral, ToggleButton.ButtonContext.NEUTRAL);
            // Set(true) would mark Reset dirty. Start applies the current theme and initial colour.
            neutral.status = true;
            NeutralFilter.Button = neutral;
            factions.Add(neutral);
        }

        internal static void ClearStale(TargetListSelector selector, List<TargetListSelector_UnitItem> items)
        {
            var map = SceneSingleton<DynamicMap>.i;
            if (map == null || map.HQ == null || items.Count == 0) return;
            var hq = map.HQ;
            // Match live list labels even with customised thresholds. Box Select also works by itself.
            Chainloader.PluginInfos.TryGetValue("dev.dikka.nucleartrackage", out var plugin);
            var config = plugin?.Instance?.Config;
            var threshold = Mathf.Max(Setting(config, "Minimum Age Seconds", 4f),
                Setting(config, "Stale Threshold Seconds", 35f));
            var outdatedOnly = Setting(config, "Show Only Outdated Tracks", true);
            var now = Time.timeSinceLevelLoad;
            var stale = new List<Unit>();
            foreach (var item in items)
            {
                if (item == null) continue;
                var unit = item.unit;
                if (unit == null || unit.NetworkHQ == null || unit.NetworkHQ == hq) continue;
                var track = hq.GetTrackingData(unit.persistentID);
                if (track != null && now - track.lastSpottedTime >= threshold &&
                    (!outdatedOnly || !hq.IsTargetPositionAccurate(unit, 100f)))
                    stale.Add(unit);
            }
            // ForceDeselect synchronously removes rows from items.
            foreach (var unit in stale) selector.ForceDeselect(unit);
        }

        private static T Setting<T>(ConfigFile config, string key, T fallback)
            => config != null && config.TryGetEntry("Track Age", key, out ConfigEntry<T> entry)
                ? entry.Value : fallback;
    }

    [HarmonyPatch(typeof(ToggleButton), nameof(ToggleButton.CheckFactions))]
    internal static class NeutralFilter
    {
        internal static ToggleButton Button;

        // Stock CheckFactions only understands a friendly/enemy boolean. Leave all other buttons alone.
        private static bool Prefix(ToggleButton __instance, Unit u, ref bool __result)
        {
            if (!ReferenceEquals(__instance, Button)) return true;
            __result = !__instance.status && DynamicMap.GetFactionMode(u.NetworkHQ) == FactionMode.NoFaction;
            return false;
        }
    }
}

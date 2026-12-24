using HarmonyLib;
using UnityEngine;
using ToggleButton = TargetListSelector_ToggleButton;

namespace MapMouseSelect
{
    [HarmonyPatch(typeof(TargetListSelector), "Start")]
    internal static class TargetControls
    {
        private static void Postfix(TargetListSelector __instance, Color ___clearColor)
        {
            var selector = __instance;
            var factions = selector.toggleFactionItems;
            var enemy = factions.Find(button => !button.sameFaction);
            if (enemy == null || selector.toggleLaser == null) return;

            var buttons = enemy.transform.parent;
            var header = buttons.parent.Find("Header") as RectTransform;
            if (header != null)
            {
                ClearStaleButton.Create(header.parent, enemy, ___clearColor, selector);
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

using System;
using HarmonyLib;
using UnityEngine;

namespace MapMouseSelect
{
    internal static class MapDrag
    {
        // The game places the image at -positionOffset * scale. Apply cursor displacement
        // before MapControls computes follow, clamps the edges and positions the image.
        internal static void Apply(DynamicMap map, ref Vector2 offset, Action changed)
        {
            if (!PanButtonCompat.IsHeld() || map.mapImage == null) return;

            Vector2 delta;
            if (Plugin.MapPanFix.Value)
            {
                var scale = map.mapImage.transform.lossyScale.x;
                if (scale <= 0f) return;
                delta = -CursorStep(map) * (Plugin.MapPanSpeed.Value / scale);
            }
            else
            {
                // Preserve the original Rewired sensitivity for players who opted out of pixel tracking.
                var player = GameManager.playerInput;
                if (player == null || map.mapScaleCenter == null) return;
                var step = 150f * Mathf.Min(Time.unscaledDeltaTime, 0.03f) / map.mapScaleCenter.localScale.x;
                delta = new Vector2(-player.GetAxis("Pan View"), player.GetAxis("Tilt View")) * step;
            }

            if (delta == Vector2.zero) return;
            offset += delta;
            changed?.Invoke();
        }

        /// <summary>Pan report throttle, the frame it was last measured on, and the totals it reports.</summary>
        private static float _nextPanReport;
        private static int _panFrame = -1;
        private static Vector2 _cursorStep;
        private static Vector3 _cursor;
        private static Vector3 _mapImage;
        private static float _cursorX;
        private static float _cursorY;
        private static float _mapX;
        private static float _mapY;

        /// <summary>
        /// The cursor movement since the last frame of the current drag, measured once per frame however often the
        /// drag asks. A frame that does not continue the drag has no movement, so a press is not charged with
        /// everywhere the cursor has been – the first frame of a drag, and the first after the map closed or the
        /// camera jumped, are not movement this drag asked for.
        /// </summary>
        private static Vector2 CursorStep(DynamicMap map)
        {
            var cursor = Input.mousePosition;

            if (Time.frameCount == _panFrame)
            {
                return _cursorStep;
            }

            var position = map.mapImage.transform.position;

            var continuing = _panFrame >= 0 && Time.frameCount == _panFrame + 1;

            _cursorStep = continuing ? new Vector2(cursor.x - _cursor.x, cursor.y - _cursor.y) : Vector2.zero;
            _panFrame = Time.frameCount;
            _cursor = cursor;

            if (continuing)
            {
                _cursorX += _cursorStep.x;
                _cursorY += _cursorStep.y;
                _mapX += position.x - _mapImage.x;
                _mapY += position.y - _mapImage.y;

                Report();
            }

            _mapImage = position;
            return _cursorStep;
        }

        /// <summary>
        /// Reports what the cursor and the map moved over the last second, and the ratio between them – 1 means the
        /// map kept up. A full second of frames is readable where one frame is not, since a single frame also carries
        /// the camera follow, a clamped edge and whatever the frame rate did to the step.
        /// </summary>
        private static void Report()
        {
            if (Time.timeSinceLevelLoad <= _nextPanReport)
            {
                return;
            }

            _nextPanReport = Time.timeSinceLevelLoad + 1f;

            Plugin.Verbose(
                "Map pan over the last second: cursor " + _cursorX.ToString("0.#") + ", " + _cursorY.ToString("0.#")
                + "px, map " + _mapX.ToString("0.#") + ", " + _mapY.ToString("0.#") + "px, ratio "
                + Ratio(_mapX, _cursorX) + ", " + Ratio(_mapY, _cursorY) + ".");

            _cursorX = 0f;
            _cursorY = 0f;
            _mapX = 0f;
            _mapY = 0f;
        }

        /// <summary>Map movement per pixel of cursor movement, or a dash when the cursor barely moved.</summary>
        private static string Ratio(float map, float cursor)
        {
            return Mathf.Abs(cursor) < 20f ? "-" : (map / cursor).ToString("0.###");
        }

    }

    /// <summary>
    /// Fires the onAllDeselected event DynamicMap.DeselectAllIcons forgets. That method clears selectedIcons without
    /// firing either deselect event, and TargetListSelector builds its rows from those two events alone, so every row
    /// survives. CombatHUD.DeselectAll, the unselect-all gesture, goes through the same method. Vanilla reaches it in
    /// normal play: Aircraft.OnStartClient on every respawn, AircraftSelectionMenu.OnEnable for the spawn screen, and
    /// AirbaseMapIcon.ClickIcon. The icon count comes from a prefix, because the body has emptied the list by the time
    /// a postfix runs.
    /// </summary>
    [HarmonyPatch(typeof(DynamicMap), nameof(DynamicMap.DeselectAllIcons))]
    internal static class DynamicMapDeselectAllIconsPatch
    {
        private static readonly System.Reflection.FieldInfo AllDeselected =
            AccessTools.Field(typeof(DynamicMap), "onAllDeselected");

        private static int _icons;

        [HarmonyPrefix]
        private static void Prefix(DynamicMap __instance)
        {
            var selected = __instance.selectedIcons;
            _icons = selected != null ? selected.Count : 0;
        }

        [HarmonyPostfix]
        private static void Postfix(DynamicMap __instance)
        {
            if (_icons == 0)
            {
                return;
            }

            Plugin.Verbose(
                "Dropped the Target List rows with the selection: DeselectAllIcons cleared " + _icons
                + " selected icon(s) without firing onAllDeselected.");

            var cleared = AllDeselected != null ? AllDeselected.GetValue(__instance) as Action : null;
            if (cleared != null)
            {
                cleared();
            }
        }
    }

    /// <summary>
    /// Releases a unit the weapon target list has nothing to say about. CombatHUD.DeSelectUnit returns early when the
    /// target list is empty, skipping the rest of the method, the map icon included. That is this mod's case: a unit
    /// selected on the map can have no weapon target entry. TargetListSelector.ForceDeselect, the pane's exclusion pass and
    /// TargetListSelector_UnitItem.ToggleSelect all route through here and then do nothing. The patch does the map
    /// half instead, through DynamicMap.DeselectIcon.
    /// </summary>
    [HarmonyPatch(typeof(CombatHUD), nameof(CombatHUD.DeSelectUnit))]
    internal static class CombatHudDeSelectUnitPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(CombatHUD __instance, Unit unit)
        {
            if (unit == null)
            {
                return true;
            }

            var targets = __instance.GetTargetList();
            if (targets == null || targets.Count > 0)
            {
                return true;
            }

            var map = SceneSingleton<DynamicMap>.i;
            if (map == null || !DynamicMap.TryGetMapIcon(unit, out _))
            {
                return false;
            }

            Plugin.Verbose("Released " + unit.name + " from the map selection: the weapon list has nothing to drop.");
            map.DeselectIcon(unit);
            return false;
        }
    }

}

using System.Collections.Generic;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Row = TargetListSelector_UnitItem;

namespace MapMouseSelect
{
    internal sealed class ClearStaleButton : Button
    {
        private const string Caption = "CLEAR STALE";
        private static readonly AccessTools.FieldRef<TargetListSelector, List<Row>> Rows =
            AccessTools.FieldRefAccess<TargetListSelector, List<Row>>("listItems");
        private static readonly AccessTools.FieldRef<Row, TextMeshProUGUI> Readout =
            AccessTools.FieldRefAccess<Row, TextMeshProUGUI>("unitDist");

        private TargetListSelector _selector;
        private TextMeshProUGUI _label;
        private Color _normal;
        private float _resetAt;
        private readonly List<Row> _marked = new List<Row>();
        private FactionHQ _hq;

        internal static void Create(Transform panel, TargetListSelector_ToggleButton template,
            Color alert, TargetListSelector selector)
        {
            // A solid hit surface covers the full header slot. Only copy the stock artwork,
            // never the serialized Clear Targets action.
            var root = new GameObject("ClearStale", typeof(RectTransform), typeof(Image));
            root.layer = template.gameObject.layer;
            var background = root.GetComponent<Image>();
            var rect = background.rectTransform;
            rect.SetParent(panel, false);
            rect.anchorMin = rect.anchorMax = Vector2.one;
            rect.sizeDelta = new Vector2(106, 26);
            rect.anchoredPosition = new Vector2(-65, -17);

            var frame = Instantiate(template.image, rect);
            frame.rectTransform.anchorMin = frame.rectTransform.anchorMax = new Vector2(.5f, .5f);
            frame.rectTransform.sizeDelta = new Vector2(100, 20);
            var label = Instantiate(template.label, frame.transform);
            frame.raycastTarget = label.raycastTarget = false;
            frame.color = label.color = alert;
            label.text = Caption;

            var action = root.AddComponent<ClearStaleButton>();
            action._selector = selector;
            action._label = label;
            action._normal = alert;
            action.targetGraphic = background;
            action.navigation = new Navigation { mode = Navigation.Mode.None };
            var colors = action.colors;
            colors.normalColor = Color.clear;
            colors.highlightedColor = new Color(alert.r, alert.g, alert.b, .22f);
            colors.pressedColor = new Color(alert.r, alert.g, alert.b, .65f);
            colors.fadeDuration = 0f;
            action.colors = colors;
            action.onClick.AddListener(action.ClearMarked);
        }

        public override void OnPointerDown(PointerEventData ev)
        {
            base.OnPointerDown(ev);
            if (ev.button == PointerEventData.InputButton.Left && IsInteractable()) Capture();
        }

        public override void OnSubmit(BaseEventData ev)
        {
            Capture();
            base.OnSubmit(ev);
        }

        private void Capture()
        {
            _marked.Clear();
            var map = SceneSingleton<DynamicMap>.i;
            _hq = map != null ? map.HQ : null;
            if (_hq == null) return;

            Chainloader.PluginInfos.TryGetValue("dev.dikka.nucleartrackage", out var plugin);
            var config = plugin?.Instance?.Config;
            var labels = config != null && Setting(config, "Enabled", true)
                && config.TryGetEntry("Surfaces", "Show In Target List", out ConfigEntry<bool> show) && show.Value;
            var threshold = Mathf.Max(Setting(config, "Minimum Age Seconds", 4f),
                Setting(config, "Stale Threshold Seconds", 35f));
            var outdatedOnly = Setting(config, "Show Only Outdated Tracks", true);
            foreach (var row in Rows(_selector))
            {
                if (row == null || row.unit == null) continue;
                var unit = row.unit;
                if (unit.NetworkHQ == null || unit.NetworkHQ == _hq) continue;

                // A new spot can arrive between painting the label and releasing the mouse.
                // Take the visible selection at press time, before any synchronous removals.
                if (labels)
                {
                    var text = Readout(row);
                    if (text != null && text.text?.Contains(" | STALE ") == true) _marked.Add(row);
                    continue;
                }

                var track = _hq.GetTrackingData(unit.persistentID);
                if (track != null && Time.timeSinceLevelLoad - track.lastSpottedTime >= threshold
                    && (!outdatedOnly || !_hq.IsTargetPositionAccurate(unit, 100f)))
                    _marked.Add(row);
            }
        }

        private void ClearMarked()
        {
            var map = SceneSingleton<DynamicMap>.i;
            if (map == null || _hq == null || _hq != map.HQ)
            {
                Report("NO TRACKS");
                return;
            }

            var rows = Rows(_selector);
            var stale = new List<Unit>(_marked.Count);
            foreach (var row in _marked)
            {
                // Do not touch a replacement row if the player reselected a unit mid-click.
                if (row != null && rows.Contains(row) && row.unit != null) stale.Add(row.unit);
            }
            if (stale.Count == 0)
            {
                Report(rows.Count == 0 ? "NO TARGETS" : "NONE STALE");
                return;
            }

            var aircraft = SelectionApplier.GetLiveAircraft();
            if (aircraft != null) SelectionApplier.RemoveFromTargetList(aircraft, stale);
            // The weapon pass removes rows synchronously. Finish any map-only or orphaned rows.
            foreach (var row in _marked)
            {
                if (row == null || !rows.Contains(row) || row.unit == null) continue;
                var unit = row.unit;
                if (SelectionApplier.IsSelected(map, unit) && DynamicMap.TryGetMapIcon(unit, out _))
                    map.DeselectIcon(unit);
                if (rows.Contains(row) && !SelectionApplier.IsSelected(map, unit)
                    && !SelectionApplier.IsTarget(aircraft, unit)) _selector.RemoveItem(unit);
            }
            var removed = stale.Count;
            foreach (var row in rows)
                if (row != null && stale.Contains(row.unit)) removed--;
            Report(removed > 0 ? "CLEARED " + removed : "NOT CLEARED");
        }

        private void Report(string message)
        {
            _marked.Clear();
            _label.text = message;
            _label.color = Color.white;
            _resetAt = Time.unscaledTime + 1.2f;
            Plugin.Verbose("CLEAR STALE: " + message);
        }

        private void Update()
        {
            if (_resetAt == 0f || Time.unscaledTime < _resetAt) return;
            _label.text = Caption;
            _label.color = _normal;
            _resetAt = 0f;
        }

        protected override void OnDisable()
        {
            _marked.Clear();
            _hq = null;
            base.OnDisable();
        }

        private static T Setting<T>(ConfigFile config, string key, T fallback)
            => config != null && config.TryGetEntry("Track Age", key, out ConfigEntry<T> entry)
                ? entry.Value : fallback;
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace LastShelter
{
    public sealed class ActionHud : MonoBehaviour
    {
        private RectTransform safe;
        private Button attack, heal, bag;
        private readonly Button[] slots = new Button[4];
        private readonly List<RectTransform> hitAreas = new List<RectTransform>();
        private Font font;
        private Rect previousSafe;
        private int width, height;
        public static ActionHud Create(Transform parent, Action attackAction, Action healAction, Action bagAction, Action<int> slotAction)
        {
            if (EventSystem.current == null)
            {
                var events = new GameObject("HUD Event System", typeof(EventSystem), typeof(StandaloneInputModule));
                events.transform.SetParent(parent, false);
            }
            var root = new GameObject("Action HUD", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            root.transform.SetParent(parent, false);
            var canvas = root.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 15;
            var scaler = root.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(960, 540); scaler.matchWidthOrHeight = 1;
            var hud = root.AddComponent<ActionHud>(); hud.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            hud.safe = new GameObject("Safe area", typeof(RectTransform)).GetComponent<RectTransform>(); hud.safe.SetParent(root.transform, false);
            hud.attack = hud.Make("Атака", new Vector2(1, 0), new Vector2(-20, 212), new Vector2(175, 52), attackAction);
            hud.heal = hud.Make("Бинт +35 HP", new Vector2(1, 0), new Vector2(-20, 276), new Vector2(175, 52), healAction);
            hud.bag = hud.Make("Рюкзак", new Vector2(1, 0), new Vector2(-20, 20), new Vector2(175, 52), bagAction);
            for (int i = 0; i < 4; i++)
            {
                int slot = i;
                hud.slots[i] = hud.Make("Слот " + (i + 1), new Vector2(.5f, 0), new Vector2(-202 + i * 102, 86), new Vector2(98, 65), () => slotAction(slot));
            }
            hud.UpdateSafe(); return hud;
        }
        private Button Make(string title, Vector2 anchor, Vector2 position, Vector2 size, Action action)
        {
            var rect = new GameObject(title, typeof(RectTransform), typeof(Image), typeof(Button)).GetComponent<RectTransform>();
            rect.SetParent(safe, false); rect.anchorMin = rect.anchorMax = anchor;
            rect.pivot = new Vector2(anchor.x == 1 ? 1 : 0, 0); rect.anchoredPosition = position; rect.sizeDelta = size;
            var image = rect.GetComponent<Image>(); image.color = new Color(.12f, .19f, .2f, .96f);
            var button = rect.GetComponent<Button>(); button.targetGraphic = image;
            var colors = button.colors; colors.highlightedColor = new Color(.8f, 1, .85f); colors.pressedColor = new Color(.5f, .8f, .6f);
            colors.disabledColor = new Color(.45f, .45f, .45f, .85f); button.colors = colors;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.onClick.AddListener(() => action());
            var label = new GameObject("Label", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
            label.transform.SetParent(rect, false); var textRect = label.rectTransform;
            textRect.anchorMin = Vector2.zero; textRect.anchorMax = Vector2.one; textRect.offsetMin = new Vector2(4, 3); textRect.offsetMax = new Vector2(-4, -3);
            label.font = font; label.fontSize = 16; label.alignment = TextAnchor.MiddleCenter; label.color = new Color(.94f, .94f, .85f);
            label.raycastTarget = false; label.text = title; hitAreas.Add(rect); return button;
        }
        public bool Contains(Vector2 screenPoint) => hitAreas.Any(rect => rect.gameObject.activeInHierarchy && RectTransformUtility.RectangleContainsScreenPoint(rect, screenPoint));
        public void Present(InventoryState state, ItemCatalog catalog, bool busy, bool inventoryOpen, bool buildMode, double activeSeconds)
        {
            bool gameplay = !inventoryOpen && !buildMode;
            attack.gameObject.SetActive(gameplay); heal.gameObject.SetActive(gameplay);
            bool alive = state.survival.combat.health > 0;
            attack.interactable = !busy && (alive || activeSeconds >= state.survival.combat.downUntil);
            attack.GetComponentInChildren<Text>().text = alive ? "Атака / Space" : "Возродиться";
            var player = state.containers.Single(c => c.id == "player");
            heal.interactable = !busy && alive && state.survival.combat.health < 100 && PlayerHudRules.Count(player, "bandage") > 0;
            bag.interactable = !busy; bag.GetComponentInChildren<Text>().text = inventoryOpen ? "Закрыть" : "Рюкзак";
            for (int i = 0; i < 4; i++)
            {
                slots[i].gameObject.SetActive(gameplay);
                string item = state.survival.hud.quickSlots[i]; int count = PlayerHudRules.Count(player, item);
                string label = (i + 1) + " · " + (item == "" ? "Пусто" : catalog.Get(item).displayName + "\n× " + count);
                if (item == "axe" || item == "pickaxe") label += " · " + player.stacks.Where(s => s.itemId == item).Select(s => s.durability).DefaultIfEmpty(0).Max() + "%";
                slots[i].GetComponentInChildren<Text>().text = label;
                slots[i].interactable = !busy && alive && count > 0;
            }
        }
        private void Update() { if (previousSafe != Screen.safeArea || width != Screen.width || height != Screen.height) UpdateSafe(); }
        private void UpdateSafe()
        {
            if (Screen.width <= 0 || Screen.height <= 0) return;
            previousSafe = Screen.safeArea; width = Screen.width; height = Screen.height;
            safe.anchorMin = new Vector2(previousSafe.xMin / width, previousSafe.yMin / height);
            safe.anchorMax = new Vector2(previousSafe.xMax / width, previousSafe.yMax / height); safe.offsetMin = safe.offsetMax = Vector2.zero;
        }
    }
}

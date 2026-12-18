using UnityEngine;
using UnityEngine.UI;

namespace LastShelter
{
    // Только индикаторы: raycast выключен, управление остаётся в существующем адаптере.
    public sealed class StatusHud : MonoBehaviour
    {
        private RectTransform safe;
        private Text status, healthLabel, weightLabel;
        private RectTransform healthFill, weightFill;
        private Image healthImage;
        private Rect previousSafe;
        private int previousWidth, previousHeight;
        private Font font;
        public static StatusHud Create(Transform parent)
        {
            var obj = new GameObject("Status HUD", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            obj.transform.SetParent(parent, false);
            var canvas = obj.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 20;
            var scaler = obj.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(960, 540); scaler.matchWidthOrHeight = .5f;
            var hud = obj.AddComponent<StatusHud>(); hud.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            hud.safe = new GameObject("Safe area", typeof(RectTransform)).GetComponent<RectTransform>(); hud.safe.SetParent(obj.transform, false);
            var panel = hud.Box(hud.safe, "Header", new Vector2(16, -16), new Vector2(700, 76), new Color(.065f, .09f, .105f, .94f));
            hud.Label(panel, "Title", new Vector2(12, -4), new Vector2(660, 22), "ПОСЛЕДНЕЕ УБЕЖИЩЕ · БАЗА И ВЫЖИВАНИЕ", 17);
            hud.status = hud.Label(panel, "Status", new Vector2(12, -28), new Vector2(675, 23), "", 15);
            var hp = hud.Box(panel, "Health track", new Vector2(12, -58), new Vector2(300, 9), new Color(.2f, .23f, .25f));
            hud.healthFill = hud.Box(hp, "Health fill", Vector2.zero, new Vector2(300, 9), new Color(.3f, .78f, .5f));
            hud.healthImage = hud.healthFill.GetComponent<Image>();
            hud.healthLabel = hud.Label(panel, "Health label", new Vector2(320, -51), new Vector2(110, 22), "", 14);
            var weight = hud.Box(panel, "Weight track", new Vector2(440, -58), new Vector2(110, 9), new Color(.2f, .23f, .25f));
            hud.weightFill = hud.Box(weight, "Weight fill", Vector2.zero, new Vector2(110, 9), new Color(.77f, .65f, .33f));
            hud.weightLabel = hud.Label(panel, "Weight label", new Vector2(560, -51), new Vector2(130, 22), "", 14);
            hud.UpdateSafeArea(); return hud;
        }
        private static RectTransform Place(Transform parent, string name, Vector2 position, Vector2 size)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>(); rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1); rect.anchoredPosition = position; rect.sizeDelta = size; return rect;
        }
        private RectTransform Box(Transform parent, string name, Vector2 position, Vector2 size, Color color)
        { var rect = Place(parent, name, position, size); var image = rect.gameObject.AddComponent<Image>(); image.color = color; image.raycastTarget = false; return rect; }
        private Text Label(Transform parent, string name, Vector2 position, Vector2 size, string value, int sizeFont)
        {
            var rect = Place(parent, name, position, size); var text = rect.gameObject.AddComponent<Text>();
            text.font = font; text.fontSize = sizeFont; text.text = value; text.color = new Color(.91f, .94f, .9f);
            text.raycastTarget = false; text.horizontalOverflow = HorizontalWrapMode.Wrap; return text;
        }
        public void Present(int hp, long grams, int limit, string message)
        {
            healthFill.sizeDelta = new Vector2(300 * Mathf.Clamp01(hp / 100f), 9);
            healthImage.color = hp <= 30 ? new Color(.95f, .32f, .25f) : new Color(.3f, .78f, .5f);
            healthLabel.text = hp + "/100 HP";
            weightFill.sizeDelta = new Vector2(110 * Mathf.Clamp01(limit > 0 ? grams / (float)limit : grams > 0 ? 1 : 0), 9);
            weightLabel.text = (grams / 1000f).ToString("0.0") + "/" + (limit / 1000f).ToString("0.#") + " кг";
            status.text = message;
        }
        private void Update() { if (Screen.safeArea != previousSafe || Screen.width != previousWidth || Screen.height != previousHeight) UpdateSafeArea(); }
        private void UpdateSafeArea()
        {
            if (Screen.width <= 0 || Screen.height <= 0) return;
            previousSafe = Screen.safeArea; previousWidth = Screen.width; previousHeight = Screen.height;
            safe.anchorMin = new Vector2(previousSafe.xMin / Screen.width, previousSafe.yMin / Screen.height);
            safe.anchorMax = new Vector2(previousSafe.xMax / Screen.width, previousSafe.yMax / Screen.height);
            safe.offsetMin = safe.offsetMax = Vector2.zero;
        }
    }
}

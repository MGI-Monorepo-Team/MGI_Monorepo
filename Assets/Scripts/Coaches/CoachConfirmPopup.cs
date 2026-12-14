using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Minimal modal Confirm / Cancel popup built in code, so no scene or prefab wiring is needed.
/// If the player cannot afford the action, only a Close button is shown.
/// </summary>
public static class CoachConfirmPopup
{
    public static void Show(Transform anyUiChild, string title, string message, bool canConfirm, Action onConfirm)
    {
        var canvas = anyUiChild != null ? anyUiChild.GetComponentInParent<Canvas>() : null;
        if (canvas == null) canvas = UnityEngine.Object.FindFirstObjectByType<Canvas>();
        if (canvas == null)
        {
            Debug.LogWarning("[CoachConfirmPopup] No Canvas found; cannot show popup.");
            return;
        }
        canvas = canvas.rootCanvas;

        // Full-screen dimmer that also blocks clicks behind the popup.
        var root = NewRect("CoachConfirmPopup", canvas.transform);
        Stretch(root);
        root.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.6f);

        var panel = NewRect("Panel", root);
        panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
        panel.sizeDelta = new Vector2(620f, 340f);
        panel.gameObject.AddComponent<Image>().color = new Color(0.12f, 0.14f, 0.2f, 1f);

        AddText(panel, title, 30, FontStyles.Bold, new Vector2(0f, 0.8f), new Vector2(1f, 1f));
        AddText(panel, message, 22, FontStyles.Normal, new Vector2(0.05f, 0.25f), new Vector2(0.95f, 0.8f));

        void Close() => UnityEngine.Object.Destroy(root.gameObject);

        if (canConfirm)
        {
            AddButton(panel, "Confirm", new Vector2(0.08f, 0.05f), new Vector2(0.48f, 0.2f), () => { Close(); onConfirm?.Invoke(); });
            AddButton(panel, "Cancel", new Vector2(0.52f, 0.05f), new Vector2(0.92f, 0.2f), Close);
        }
        else
        {
            AddButton(panel, "Close", new Vector2(0.3f, 0.05f), new Vector2(0.7f, 0.2f), Close);
        }
    }

    private static RectTransform NewRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    private static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
    }

    private static void AddText(RectTransform parent, string text, float size, FontStyles style, Vector2 min, Vector2 max)
    {
        var rt = NewRect("Text", parent);
        rt.anchorMin = min; rt.anchorMax = max;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
        t.text = text; t.fontSize = size; t.fontStyle = style;
        t.alignment = TextAlignmentOptions.Center;
        t.color = Color.white;
        t.raycastTarget = false;
    }

    private static void AddButton(RectTransform parent, string label, Vector2 min, Vector2 max, Action onClick)
    {
        var rt = NewRect(label + "Button", parent);
        rt.anchorMin = min; rt.anchorMax = max;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        var img = rt.gameObject.AddComponent<Image>();
        img.color = new Color(0.25f, 0.45f, 0.85f, 1f);
        var btn = rt.gameObject.AddComponent<Button>();
        btn.targetGraphic = img;
        btn.onClick.AddListener(() => onClick());
        AddText(rt, label, 24, FontStyles.Bold, Vector2.zero, Vector2.one);
    }
}

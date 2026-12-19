using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SandrockWorkbench.Ui;

// Lists what is switched on while the menu is closed. The canvas has no
// raycaster, so it can never take a click meant for the game.
internal sealed class QuickBar : MonoBehaviour
{
    private const float MaxWidth = 430;
    private GameObject box;
    private RectTransform boxRect;
    private TextMeshProUGUI label;
    private float nextCheck;

    public bool Visible => box.activeSelf;
    public string Shown => label.text;

    public static QuickBar Create(Transform host)
    {
        var root = new GameObject("SandrockWorkbenchQuickBar", typeof(RectTransform));
        root.transform.SetParent(host, false);
        var canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;
        var scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;

        var bar = root.AddComponent<QuickBar>();
        var bg = Kit.Box(root.transform, new Color(Theme.Panel.r, Theme.Panel.g, Theme.Panel.b, 0.8f), "Bar", small: true);
        bg.raycastTarget = false;
        bar.box = bg.gameObject;
        bar.boxRect = bg.rectTransform;
        bar.boxRect.anchorMin = bar.boxRect.anchorMax = bar.boxRect.pivot = Vector2.zero;
        bar.boxRect.anchoredPosition = new Vector2(16, 14);
        bar.label = Kit.Label(bg.transform, "", 13);
        Kit.Fill(bar.label.rectTransform, 12, 6, 12, 6);
        bar.box.SetActive(false);
        return bar;
    }

    private void Update()
    {
        if (Time.unscaledTime < nextCheck) return;
        nextCheck = Time.unscaledTime + 0.25f;

        var on = Features.All.Where(f => f.Active).Select(f => f.Kind == FeatureKind.Slider ? f.Label + " " + f.Shown : f.Label).ToList();
        bool show = Plugin.ShowQuickBar.Value && on.Count > 0 && Game.Blocked == null && !(Host.Self.Menu?.Open ?? false);
        if (box.activeSelf != show) box.SetActive(show);
        if (!show) return;

        string text = string.Join("  ·  ", on);
        if (label.text == text) return;
        label.text = text;
        var one = label.GetPreferredValues(text, 9999, 100);
        float w = Mathf.Min(one.x + 1, MaxWidth);
        boxRect.sizeDelta = new Vector2(w + 24, label.GetPreferredValues(text, w, 9999).y + 12);
    }
}

using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Pathea.FrameworkNs;
using Pathea.InfoTip;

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

    private readonly InputCapture capture = new InputCapture();
    public bool Choosing { get; private set; }

    // Lists the pinned switches and takes the number keys from the game until
    // it closes.
    public void Choose()
    {
        if (Features.Pinned.Count == 0)
        {
            Module<InfoTipMgr>.Self.SendSimpleTip("Nothing is pinned. Use Pin next to a switch in the menu.");
            return;
        }
        Choosing = true;
        capture.Hold(cursor: false);
        nextCheck = 0;
    }

    public void StopChoosing()
    {
        Choosing = false;
        capture.Release();
        nextCheck = 0;
    }

    public void Keys()
    {
        if (Input.GetKeyDown(Plugin.PinsKey.Value) || Input.GetKeyDown(KeyCode.Escape)) { StopChoosing(); return; }
        for (int i = 0; i < Features.MostPins; i++)
            if (Input.GetKeyDown(KeyCode.Alpha1 + i) || Input.GetKeyDown(KeyCode.Keypad1 + i))
                Change(i, Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));
    }

    public void Change(int index, bool down)
    {
        var pins = Features.Pinned;
        if (index >= pins.Count) return;
        var f = pins[index];
        if (f.Kind == FeatureKind.Toggle) f.SetOn(!f.On);
        else f.SetValue(f.Value + (down ? -f.Step : f.Step));
        nextCheck = 0;
    }

    private void OnDestroy() => capture.Release();

    private void Update()
    {
        if (Choosing && (Game.Blocked != null || (Host.Self.Menu?.Open ?? false))) StopChoosing();
        if (Time.unscaledTime < nextCheck) return;
        nextCheck = Time.unscaledTime + 0.25f;

        string text;
        if (Choosing)
        {
            var pins = Features.Pinned;
            text = string.Join("\n", pins.Select((f, i) => (i + 1) + "  " + f.Label + "  " + Theme.Tag(f.Active ? Theme.Accent : Theme.Dim) + (f.Kind == FeatureKind.Slider ? f.Shown : f.On ? "on" : "off") + "</color>"))
                + "\n" + Theme.Tag(Theme.Dim) + (pins.Any(f => f.Kind == FeatureKind.Slider) ? "Shift and a number lowers a slider. " : "") + "Esc closes</color>";
        }
        else text = string.Join("  ·  ", Features.All.Where(f => f.Active).Select(f => f.Kind == FeatureKind.Slider ? f.Label + " " + f.Shown : f.Label));

        bool show = text.Length > 0 && (Choosing || Plugin.ShowQuickBar.Value && Game.Blocked == null && !(Host.Self.Menu?.Open ?? false));
        if (box.activeSelf != show) box.SetActive(show);
        if (!show || label.text == text) return;
        label.text = text;
        var one = label.GetPreferredValues(text, 9999, 9999);
        float w = Mathf.Min(one.x + 1, MaxWidth);
        boxRect.sizeDelta = new Vector2(w + 24, label.GetPreferredValues(text, w, 9999).y + 12);
    }
}

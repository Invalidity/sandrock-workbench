using System;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SandrockWorkbench.Ui;

internal enum ThemeName { Neutral, Workshop }

internal static class Theme
{
    public static Color Panel, Surface, Hover, Line, TextC, Dim, Accent, OnAccent, Warn, Selected;

    static Theme() => Use(ThemeName.Neutral);

    // Takes effect on what is built afterwards.
    public static void Use(ThemeName name)
    {
        string[] c = name == ThemeName.Workshop
            ? new[] { "1d1814", "282119", "332a20", "43382c", "f0e9df", "b3a696", "dba04a", "1f1405", "ee7f5c", "44341f" }
            : new[] { "16181b", "1f2226", "282c31", "30343a", "e7e9ec", "9ba2ac", "56b8ad", "0b1a18", "f0a25e", "263a37" };
        Panel = Hex(c[0]); Surface = Hex(c[1]); Hover = Hex(c[2]); Line = Hex(c[3]); TextC = Hex(c[4]);
        Dim = Hex(c[5]); Accent = Hex(c[6]); OnAccent = Hex(c[7]); Warn = Hex(c[8]); Selected = Hex(c[9]);
    }

    public static string Tag(Color c) => "<color=#" + ColorUtility.ToHtmlStringRGB(c) + ">";

    public static Color Hex(string h)
    {
        ColorUtility.TryParseHtmlString("#" + h, out var c);
        return c;
    }
}

// Code-built uGUI pieces. Layout groups do the sizing so sections can be
// rebuilt freely without hand-placed coordinates.
internal static class Kit
{
    private static Sprite rounded, roundedSmall;
    private static TMP_FontAsset font;

    public static TMP_FontAsset Font
    {
        get
        {
            if (font != null) return font;
            var all = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
            font = TMP_Settings.defaultFontAsset ?? all.FirstOrDefault();
            Plugin.Log.LogInfo("Fonts available: " + string.Join(", ", all.Select(f => f.name)) + "; using " + (font ? font.name : "none"));
            return font;
        }
    }

    public static Sprite Rounded => rounded ??= MakeRounded(48, 10);
    public static Sprite RoundedSmall => roundedSmall ??= MakeRounded(24, 6);

    private static Sprite MakeRounded(int size, int radius)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        var px = new Color32[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float cx = Mathf.Clamp(x + 0.5f, radius, size - radius);
                float cy = Mathf.Clamp(y + 0.5f, radius, size - radius);
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(cx, cy));
                byte a = (byte)(Mathf.Clamp01(radius - d + 0.5f) * 255);
                px[y * size + x] = new Color32(255, 255, 255, a);
            }
        tex.SetPixels32(px);
        tex.Apply();
        var s = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100, 0, SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
        s.hideFlags = HideFlags.HideAndDontSave;
        return s;
    }

    public static RectTransform Rect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = 5;
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        return rt;
    }

    public static void Fill(RectTransform rt, float l = 0, float b = 0, float r = 0, float t = 0)
    {
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(l, b); rt.offsetMax = new Vector2(-r, -t);
    }

    public static Image Box(Transform parent, Color c, string name = "Box", bool small = false)
    {
        var img = Rect(name, parent).gameObject.AddComponent<Image>();
        img.sprite = small ? RoundedSmall : Rounded;
        img.type = Image.Type.Sliced;
        img.color = c;
        return img;
    }

    public static Image Plain(Transform parent, Color c, string name = "Fill")
    {
        var img = Rect(name, parent).gameObject.AddComponent<Image>();
        img.color = c;
        return img;
    }

    public static TextMeshProUGUI Label(Transform parent, string text, float size = 14, Color? color = null, FontStyles style = FontStyles.Normal)
    {
        var t = Rect("Text", parent).gameObject.AddComponent<TextMeshProUGUI>();
        t.font = Font;
        t.text = text;
        t.fontSize = size;
        t.color = color ?? Theme.TextC;
        t.fontStyle = style;
        t.textWrappingMode = TextWrappingModes.Normal;
        t.overflowMode = TextOverflowModes.Ellipsis;
        t.raycastTarget = false;
        t.alignment = TextAlignmentOptions.MidlineLeft;
        return t;
    }

    public static LayoutElement Size(Component c, float w = -1, float h = -1, float flexW = -1, float flexH = -1)
    {
        var le = c.GetComponent<LayoutElement>() ?? c.gameObject.AddComponent<LayoutElement>();
        if (w >= 0) { le.preferredWidth = w; le.minWidth = w; }
        if (h >= 0) { le.preferredHeight = h; le.minHeight = h; }
        if (flexW >= 0) le.flexibleWidth = flexW;
        if (flexH >= 0) le.flexibleHeight = flexH;
        return le;
    }

    public static HorizontalLayoutGroup Row(Transform parent, float spacing = 8, int padL = 0, int padR = 0, int padV = 0, string name = "Row")
    {
        var g = Rect(name, parent).gameObject.AddComponent<HorizontalLayoutGroup>();
        g.spacing = spacing;
        g.padding = new RectOffset(padL, padR, padV, padV);
        g.childAlignment = TextAnchor.MiddleLeft;
        g.childControlWidth = g.childControlHeight = true;
        g.childForceExpandWidth = g.childForceExpandHeight = false;
        return g;
    }

    public static VerticalLayoutGroup Column(Transform parent, float spacing = 8, int pad = 0, string name = "Column")
    {
        var g = Rect(name, parent).gameObject.AddComponent<VerticalLayoutGroup>();
        g.spacing = spacing;
        g.padding = new RectOffset(pad, pad, pad, pad);
        g.childControlWidth = g.childControlHeight = true;
        g.childForceExpandWidth = true;
        g.childForceExpandHeight = false;
        return g;
    }

    public enum Look { Normal, Primary, Ghost, Chip, ChipOn, Nav, NavOn, Danger }

    public static Button Button(Transform parent, string text, UnityAction onClick, Look look = Look.Normal, float h = 32, float size = 13)
    {
        var bg = Box(parent, Color.white, "Button", small: true);
        var hover = bg.gameObject.AddComponent<Hover>();
        var btn = bg.gameObject.AddComponent<UnityEngine.UI.Button>();
        btn.transition = Selectable.Transition.None;
        btn.onClick.AddListener(onClick);
        var label = Label(bg.transform, text, size);
        label.alignment = look is Look.Nav or Look.NavOn ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        Fill(label.rectTransform, look is Look.Nav or Look.NavOn ? 12 : 10, 0, 10, 0);
        Style(hover, label, look);
        float w = label.GetPreferredValues(text, 999, h).x + 24;
        Size(bg, w: look is Look.Nav or Look.NavOn ? -1 : w, h: h);
        return btn;
    }

    public static void Style(Hover hover, TextMeshProUGUI label, Look look)
    {
        (Color bg, Color hv, Color fg) = look switch
        {
            Look.Primary => (Theme.Accent, Color.Lerp(Theme.Accent, Color.white, 0.12f), Theme.OnAccent),
            Look.Ghost => (Color.clear, Theme.Hover, Theme.TextC),
            Look.Chip => (Color.clear, Theme.Hover, Theme.Dim),
            Look.ChipOn => (Theme.Selected, Theme.Selected, Theme.TextC),
            Look.Nav => (Color.clear, Theme.Hover, Theme.Dim),
            Look.NavOn => (Theme.Selected, Theme.Selected, Theme.TextC),
            Look.Danger => (Theme.Warn, Color.Lerp(Theme.Warn, Color.white, 0.12f), Hex1a),
            _ => (Theme.Surface, Theme.Hover, Theme.TextC)
        };
        hover.Set(bg, hv);
        label.color = fg;
        label.fontStyle = look is Look.Primary or Look.NavOn or Look.Danger ? FontStyles.Bold : FontStyles.Normal;
        var outline = hover.GetComponent<Outline>();
        bool wantsLine = look is Look.Normal or Look.Ghost or Look.Chip or Look.ChipOn;
        if (wantsLine && outline == null) outline = hover.gameObject.AddComponent<Outline>();
        if (outline != null)
        {
            outline.enabled = wantsLine;
            outline.effectColor = look == Look.ChipOn ? Theme.Accent : Theme.Line;
            outline.effectDistance = new Vector2(1, -1);
        }
    }

    private static readonly Color Hex1a = Theme.Hex("1a1208");

    public static Switch Switch(Transform parent, bool on, Action<bool> changed)
    {
        var bg = Box(parent, Theme.Line, "Switch", small: true);
        Size(bg, 44, 26);
        var knob = Box(bg.transform, Color.white, "Knob", small: true);
        var krt = knob.rectTransform;
        krt.anchorMin = krt.anchorMax = new Vector2(0, 0.5f);
        krt.sizeDelta = new Vector2(20, 20);
        var sw = bg.gameObject.AddComponent<Switch>();
        sw.Init(bg, krt, on, changed);
        return sw;
    }

    public static Slider Slider(Transform parent, float min, float max, float value, Action<float> changed)
    {
        var root = Rect("Slider", parent);
        Size(root, 180, 26);
        var track = Box(root, Theme.Line, "Track", small: true);
        track.rectTransform.anchorMin = new Vector2(0, 0.5f); track.rectTransform.anchorMax = new Vector2(1, 0.5f);
        track.rectTransform.sizeDelta = new Vector2(0, 6);
        var fillArea = Rect("FillArea", root);
        fillArea.anchorMin = new Vector2(0, 0.5f); fillArea.anchorMax = new Vector2(1, 0.5f);
        fillArea.sizeDelta = new Vector2(-16, 6);
        var fill = Box(fillArea, Theme.Accent, "Fill", small: true);
        fill.rectTransform.sizeDelta = new Vector2(16, 0);
        var handleArea = Rect("HandleArea", root);
        Fill(handleArea, 8, 0, 8, 0);
        var handle = Box(handleArea, Color.white, "Handle", small: true);
        handle.rectTransform.sizeDelta = new Vector2(16, 16);
        var s = root.gameObject.AddComponent<Slider>();
        s.fillRect = fill.rectTransform;
        s.handleRect = handle.rectTransform;
        s.targetGraphic = handle;
        s.minValue = min; s.maxValue = max; s.value = value;
        s.onValueChanged.AddListener(v => changed(v));
        return s;
    }

    public static TMP_InputField Input(Transform parent, string placeholder, Action<string> changed, float h = 36)
    {
        var bg = Box(parent, Theme.Surface, "Input", small: true);
        var ol = bg.gameObject.AddComponent<Outline>();
        ol.effectColor = Theme.Line; ol.effectDistance = new Vector2(1, -1);
        Size(bg, h: h, flexW: 1);
        var area = Rect("TextArea", bg.transform);
        Fill(area, 12, 2, 12, 2);
        area.gameObject.AddComponent<RectMask2D>();
        var ph = Label(area, placeholder, 14, Theme.Dim);
        ph.textWrappingMode = TextWrappingModes.NoWrap;
        Fill(ph.rectTransform);
        var txt = Label(area, "", 14);
        txt.textWrappingMode = TextWrappingModes.NoWrap;
        Fill(txt.rectTransform);
        var field = bg.gameObject.AddComponent<TMP_InputField>();
        field.textViewport = area;
        field.textComponent = txt;
        field.placeholder = ph;
        field.fontAsset = Font;
        field.caretColor = Theme.TextC;
        field.customCaretColor = true;
        field.selectionColor = new Color(Theme.Accent.r, Theme.Accent.g, Theme.Accent.b, 0.35f);
        field.onValueChanged.AddListener(v => changed(v));
        return field;
    }

    public static ScrollRect Scroll(Transform parent, out RectTransform content, float spacing = 4, int pad = 0)
    {
        var view = Rect("Scroll", parent);
        view.gameObject.AddComponent<RectMask2D>();
        var sr = view.gameObject.AddComponent<ScrollRect>();
        sr.horizontal = false;
        sr.movementType = ScrollRect.MovementType.Clamped;
        sr.scrollSensitivity = 40;
        content = Rect("Content", view);
        content.anchorMin = new Vector2(0, 1); content.anchorMax = new Vector2(1, 1);
        content.pivot = new Vector2(0.5f, 1);
        content.sizeDelta = Vector2.zero;
        var col = content.gameObject.AddComponent<VerticalLayoutGroup>();
        col.spacing = spacing;
        col.padding = new RectOffset(pad, pad, pad, pad);
        col.childControlWidth = col.childControlHeight = true;
        col.childForceExpandWidth = true; col.childForceExpandHeight = false;
        content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        sr.viewport = view;
        sr.content = content;
        return sr;
    }

    public static void Clear(Transform t)
    {
        // Destroy is deferred to the end of the frame; hide first so layout
        // groups do not size around the old and new children together.
        for (int i = t.childCount - 1; i >= 0; i--)
        {
            var go = t.GetChild(i).gameObject;
            go.SetActive(false);
            go.transform.SetParent(null, false);
            UnityEngine.Object.Destroy(go);
        }
    }
}

internal sealed class Hover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    private Image img;
    private Color normal, hover;
    private bool inside;

    public void Set(Color n, Color h)
    {
        img ??= GetComponent<Image>();
        normal = n; hover = h;
        img.color = inside ? hover : normal;
    }

    public void OnPointerEnter(PointerEventData e) { inside = true; if (img) img.color = hover; }
    public void OnPointerExit(PointerEventData e) { inside = false; if (img) img.color = normal; }
}

internal sealed class Released : MonoBehaviour, IPointerUpHandler
{
    public Action Run;
    public void OnPointerUp(PointerEventData e) => Run();
}

internal sealed class Switch : MonoBehaviour, IPointerClickHandler
{
    private Image bg;
    private RectTransform knob;
    private Action<bool> changed;
    public bool On { get; private set; }

    public void Init(Image bg, RectTransform knob, bool on, Action<bool> changed)
    {
        this.bg = bg; this.knob = knob; this.changed = changed;
        Show(on);
    }

    public void Show(bool on)
    {
        On = on;
        bg.color = on ? Theme.Accent : Theme.Line;
        knob.anchoredPosition = new Vector2(on ? 31 : 13, 0);
    }

    public void OnPointerClick(PointerEventData e)
    {
        Show(!On);
        changed(On);
    }
}

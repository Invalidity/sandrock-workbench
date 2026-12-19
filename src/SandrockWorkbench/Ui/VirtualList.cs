using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace SandrockWorkbench.Ui;

// Shows thousands of rows with only enough row objects to fill the view.
internal sealed class VirtualList : MonoBehaviour
{
    private ScrollRect scroll;
    private RectTransform content, view;
    private float rowH;
    private int count;
    private Func<Transform, RectTransform> make;
    private Action<RectTransform, int> bind;
    private readonly List<RectTransform> pool = new List<RectTransform>();
    private readonly List<int> boundTo = new List<int>();

    public static VirtualList Create(Transform parent, float rowH, Func<Transform, RectTransform> make, Action<RectTransform, int> bind)
    {
        var v = Kit.Rect("List", parent);
        v.gameObject.AddComponent<RectMask2D>();
        var sr = v.gameObject.AddComponent<ScrollRect>();
        sr.horizontal = false;
        sr.movementType = ScrollRect.MovementType.Clamped;
        sr.scrollSensitivity = 44;
        var c = Kit.Rect("Content", v);
        c.anchorMin = new Vector2(0, 1); c.anchorMax = new Vector2(1, 1); c.pivot = new Vector2(0.5f, 1);
        sr.viewport = v; sr.content = c;
        var list = v.gameObject.AddComponent<VirtualList>();
        list.scroll = sr; list.content = c; list.view = v; list.rowH = rowH; list.make = make; list.bind = bind;
        sr.onValueChanged.AddListener(_ => list.Refresh(false));
        return list;
    }

    public void SetCount(int n)
    {
        count = n;
        content.sizeDelta = new Vector2(0, n * rowH);
        content.anchoredPosition = Vector2.zero;
        Refresh(true);
    }

    public void Rebind() => Refresh(true);

    private void Refresh(bool force)
    {
        float h = view.rect.height;
        if (h <= 0) h = 600;
        int need = Mathf.CeilToInt(h / rowH) + 2;
        while (pool.Count < need)
        {
            var r = make(content);
            r.anchorMin = new Vector2(0, 1); r.anchorMax = new Vector2(1, 1); r.pivot = new Vector2(0.5f, 1);
            r.sizeDelta = new Vector2(0, rowH - 2);
            pool.Add(r); boundTo.Add(-1);
        }
        int first = Mathf.Max(0, Mathf.FloorToInt(content.anchoredPosition.y / rowH));
        for (int i = 0; i < pool.Count; i++)
        {
            int idx = first + i;
            var r = pool[i];
            bool show = idx < count;
            r.gameObject.SetActive(show);
            if (!show) continue;
            r.anchoredPosition = new Vector2(0, -idx * rowH);
            if (force || boundTo[i] != idx) { bind(r, idx); boundTo[i] = idx; }
        }
    }

    private void OnRectTransformDimensionsChange()
    {
        if (content != null) Refresh(false);
    }
}

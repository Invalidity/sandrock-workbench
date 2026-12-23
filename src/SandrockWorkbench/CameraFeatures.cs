using System;
using System.Collections.Generic;
using System.Linq;
using Cinemachine;
using Pathea.CameraNs;
using Pathea.FrameworkNs;
using UnityEngine;

namespace SandrockWorkbench;

// The camera that follows the player, on foot, riding and in ruins. The game
// sets these values once per camera and leaves them alone afterwards.
internal static class CameraFeatures
{
    private sealed class Normal
    {
        public CinemachineFreeLook.Orbit[] Orbits;
        public float View;
    }

    private static readonly Dictionary<CinemachineFreeLook, Normal> Touched = new Dictionary<CinemachineFreeLook, Normal>();
    private static float distance = 1f, height, zoom = 1f;

    public static IEnumerable<Feature> View()
    {
        Feature Setting(string id, string label, string hint, float min, float max, string unit, float def, Action<float> set)
        {
            var f = Features.Slider("Movement", "Camera", id, label, hint, min, max, 0.1f, unit, def);
            f.OnSlide = v => { set(v); Apply(); };
            // Riding and ruins use cameras of their own.
            f.Tick = Apply;
            return f;
        }
        yield return Setting("camdist", "Camera distance", "How far the camera stays behind you", 0.5f, 3f, "×", 1f, v => distance = v);
        yield return Setting("camheight", "Camera height", "Raises or lowers the camera", -1f, 2f, " m", 0f, v => height = v);
        yield return Setting("camzoom", "Camera zoom", "Narrows or widens the view", 0.5f, 2f, "×", 1f, v => zoom = v);
    }

    private static void Apply()
    {
        var camera = Module<CameraModule>.Self?.currentPlayerCamera;
        if (camera != null && !Touched.ContainsKey(camera))
            Touched[camera] = new Normal { Orbits = camera.m_Orbits.ToArray(), View = camera.m_Lens.FieldOfView };
        foreach (var gone in Touched.Keys.Where(c => c == null).ToList()) Touched.Remove(gone);
        foreach (var pair in Touched)
        {
            var normal = pair.Value;
            for (int i = 0; i < normal.Orbits.Length; i++)
                pair.Key.m_Orbits[i] = new CinemachineFreeLook.Orbit(normal.Orbits[i].m_Height * distance + height, normal.Orbits[i].m_Radius * distance);
            pair.Key.m_Lens.FieldOfView = zoom == 1f ? normal.View : 2f * Mathf.Rad2Deg * Mathf.Atan(Mathf.Tan(normal.View * Mathf.Deg2Rad / 2f) / zoom);
        }
        if (distance == 1f && height == 0f && zoom == 1f) Touched.Clear();
    }
}

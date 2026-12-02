using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace TwinInspector
{
    /// <summary>Draws a world-space canvas over the twin: its graphics skip the depth test and render after the twin
    /// (both are in the Transparent queue, and the twin writes depth). A close wall of the twin used to hide the panel.
    /// Hands and rays draw after the panels (HandsOnTop), so the pressing hand stays visible.
    /// Pages are rebuilt often, so new graphics are converted each frame; converted materials are shared.</summary>
    public sealed class OnTopUI : MonoBehaviour
    {
        public const int Queue = (int)RenderQueue.Transparent + 100;
        static readonly Dictionary<Material, Material> copies = new Dictionary<Material, Material>();
        static readonly HashSet<Material> converted = new HashSet<Material>();
        readonly List<Graphic> graphics = new List<Graphic>();

        static Material OnTop(Material source)
        {
            if (!source || converted.Contains(source)) return source;
            if (!copies.TryGetValue(source, out var copy) || !copy)
            {
                copy = new Material(source) { name = source.name + " (on top)", renderQueue = Queue };
                copy.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
                copies[source] = copy; converted.Add(copy);
            }
            return copy;
        }

        void LateUpdate()
        {
            GetComponentsInChildren(true, graphics);
            foreach (var graphic in graphics)
            {
                if (graphic is TMP_Text text)
                {
                    var shared = text.fontSharedMaterial;
                    if (shared && !converted.Contains(shared)) text.fontSharedMaterial = OnTop(shared);
                }
                else
                {
                    var material = graphic.material; // the default UI material when none is set
                    if (material && !converted.Contains(material)) graphic.material = OnTop(material);
                }
            }
        }
    }
}

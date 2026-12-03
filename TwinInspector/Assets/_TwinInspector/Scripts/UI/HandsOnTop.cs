using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;

namespace TwinInspector
{
    /// <summary>Draw order in front of the viewer: twin and other scene content, then the panels (OnTopUI, queue 3100),
    /// then the rays and pinch feedback (3150), then the hands themselves (depth 3200, colour 3201), so the hand that
    /// presses a button is never hidden by the panel or the twin. The hand sample's DepthOnly pass becomes a depth
    /// write that ignores the scene, and the hand colour then tests against it: the nearest hand surface wins.
    /// Hand visuals switch on per runtime (Quest / Android XR), so renderers are converted as they appear.</summary>
    public sealed class HandsOnTop : MonoBehaviour
    {
        public const int HandSorting = 100;
        public const int FeedbackQueue = OnTopUI.Queue + 50, HandDepthQueue = OnTopUI.Queue + 100, HandQueue = HandDepthQueue + 1;
        static readonly Dictionary<(Material, int), Material> copies = new Dictionary<(Material, int), Material>();
        readonly HashSet<Renderer> done = new HashSet<Renderer>();
        readonly List<Renderer> renderers = new List<Renderer>();
        Transform viewer, sceneMesh; Shader depthShader, lineShader; Material handDepth; float nextScan;

        void Start()
        {
            viewer = GetComponent<XROrigin>()?.Camera?.transform;
            sceneMesh = GetComponentInChildren<UnityEngine.XR.ARFoundation.ARMeshManager>(true)?.transform;
            depthShader = Shader.Find("TwinInspector/HandDepthOnTop"); lineShader = Shader.Find("TwinInspector/OverlayLine");
            if (depthShader) handDepth = new Material(depthShader) { name = "Hand depth (on top)", renderQueue = HandDepthQueue };
            else DevLog.Write("HandsOnTop: TwinInspector/HandDepthOnTop shader missing");
        }

        void LateUpdate()
        {
            if (Time.unscaledTime < nextScan) return;
            nextScan = Time.unscaledTime + .5f;
            GetComponentsInChildren(true, renderers);
            foreach (var renderer in renderers)
            {
                if (done.Contains(renderer) || viewer && renderer.transform.IsChildOf(viewer)) continue;
                // The scene mesh lives under the origin too (ARMeshManager), with the auto-align scan and coverage colours as
                // children of its chunks. Converted, they drew over the panels (Dec 3); they stay ordinary scene content.
                if (sceneMesh && renderer.transform.IsChildOf(sceneMesh)) { done.Add(renderer); continue; }
                done.Add(renderer);
                var materials = renderer.sharedMaterials;
                bool hand = false;
                foreach (var m in materials) if (m && m.shader.name == "Unlit/DepthOnly") hand = true;
                for (int i = 0; i < materials.Length; i++)
                {
                    var m = materials[i]; if (!m) continue;
                    if (m.shader.name == "Unlit/DepthOnly") { if (handDepth) materials[i] = handDepth; }
                    else if (hand) materials[i] = Copy(m, HandQueue, null);
                    else materials[i] = Copy(m, FeedbackQueue, renderer is LineRenderer ? lineShader : null);
                }
                renderer.sharedMaterials = materials;
                // Sorting order outranks the render queue among transparent objects, and the panels' canvases use 20 and 40.
                renderer.sortingOrder = hand ? HandSorting : HandSorting - 1;
            }
        }

        /// <summary>A shared copy at a later queue; lines also skip the depth test (OverlayLine), other feedback where the
        /// shader allows it (_ZTest).</summary>
        static Material Copy(Material source, int queue, Shader shader)
        {
            if (copies.TryGetValue((source, queue), out var copy) && copy) return copy;
            copy = new Material(source) { name = source.name + " (on top)" };
            if (shader) { var texture = source.mainTexture; copy.shader = shader; copy.mainTexture = texture; }
            else if (queue == FeedbackQueue && copy.HasProperty("_ZTest")) copy.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.Always);
            copy.renderQueue = queue;
            copies[(source, queue)] = copy;
            return copy;
        }
    }
}

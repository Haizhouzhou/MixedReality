using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GLTFast;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Rendering;

namespace TwinInspector
{
    /// <summary>Distance/frustum-prioritized streaming with reserved triangle budgets.</summary>
    public sealed class TwinLoader : MonoBehaviour
    {
        readonly List<TileHandle> tiles = new List<TileHandle>();
        readonly List<Candidate> candidates = new List<Candidate>();
        readonly Plane[] planes = new Plane[6];
        readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        Settings settings;
        TwinRoot root;
        Camera viewer;
        Material material;
        Material softMaterial,edgeMaterial;
        bool lens;
        bool technical=true;
        Transform visuals, collisions;
        float nextPlan;
        int activeLoads, reserved;
        bool initialized;
        // Locked plan (demo day): where in the root frame, and with which budget, the resident set was last planned.
        Vector3 plannedAt = new Vector3(float.NaN, 0, 0); int plannedBudget = -1;
        /// <summary>A locked plan moves only this far (metres, root frame) before tiles are planned again.</summary>
        public const float LockMoveM = 1;
        public TwinManifest Manifest { get; private set; }
        public string DataRoot { get; private set; }
        public IReadOnlyList<TileHandle> Tiles => tiles;
        public int TileVersion { get; private set; }
        public event Action<TileHandle> CollisionLoaded, CollisionReleasing;
        public int PendingLoads => activeLoads;
        /// <summary>The twin's surface material: a copy of the design token, owned by this loader and shared by every tile, so the
        /// view mode can switch it (opaque fast path, <see cref="TwinStyle"/>) without touching the asset on disk.</summary>
        public Material SurfaceMaterial => material;
        /// <summary>Demo day: the resident tiles do not follow the view. Tiles are planned by distance only (not frustum first),
        /// and only again once the viewer has moved <see cref="LockMoveM"/> in the twin's frame (walking, a realignment), the
        /// budget changed or a planned load is still missing. A rater turning their head on the mat then never streams tiles in
        /// and out, which cost 300+ ms hitches (glTFast import and LOD2 mesh colliders).</summary>
        public bool LockResidentTiles { get; set; }
        public int LoadedTiles { get { int count = 0; foreach (var tile in tiles) if (tile.Visual) count++; return count; } }
        public int Triangles { get { int count = 0; foreach (var tile in tiles) count += tile.ResidentTriangles; return count; } }
        public int Failures { get { int count = 0; foreach (var tile in tiles) if (tile.Failures > 0) count++; return count; } }
        struct Candidate { public TileHandle Tile; public int Lod; public float Priority; }

        public async Task InitializeAsync(Settings config, TwinSpace space, TwinRoot twin, Camera camera, Material sharedMaterial)
        {
            settings = config; root = twin; viewer = camera; material = new Material(sharedMaterial) { name = sharedMaterial.name + " (runtime)" };
            softMaterial=new Material(sharedMaterial) { name="Twin Lens soft shell" }; softMaterial.SetFloat("_SoftReveal",1); softMaterial.SetFloat("_ZWrite",0);
            edgeMaterial=Resources.Load<DesignTokens>("DesignTokens").EdgeMaterial;
            if (space.IsNone)
            {
                // No twin: an empty manifest, so every service still starts and nothing is loaded.
                DataRoot = TwinPaths.ExternalRoot(space);
                Manifest = new TwinManifest { schema = "twin-manifest/1", scan = space.scan, demo = true, origin_world = new float[3], datum_z = 0,
                    region = new TwinManifest.Region { name = "none", min = new[] { -1f, -1f, -1f }, max = new[] { 1f, 1f, 1f } }, tiles = new List<TwinManifest.Tile>() };
            }
            else
            {
                DataRoot = TwinPaths.Resolve(config, space);
                Manifest = JsonConvert.DeserializeObject<TwinManifest>(await TwinPaths.ReadTextAsync(DataRoot, "manifest.json", lifetime.Token));
                Manifest.Validate(space.scan);
            }
            root.Initialize(Manifest.origin_world);
            visuals = new GameObject("Twin visuals").transform; visuals.SetParent(root.transform, false);
            collisions = new GameObject("LOD2 inspection surfaces").transform; collisions.SetParent(root.transform, false);
            foreach (var data in Manifest.tiles) tiles.Add(new TileHandle { Data = data, LocalBounds = root.LocalBounds(data) });
            initialized = true;
            DevLog.Write($"Manifest {Manifest.region.name}: {tiles.Count} tiles, demo={Manifest.demo}");
        }

        public void SetVisible(bool value) { if (visuals) visuals.gameObject.SetActive(value); }
        public void SetTechnical(bool value)
        {
            if(technical==value) return; technical=value;
            foreach(var tile in tiles) if(tile.Architecture!=null) foreach(var cached in tile.Architecture) if(cached) cached.SetVisible(value);
        }
        public void SetLens(bool value)
        {
            if(lens==value) return;
            lens=value;
            foreach(var tile in tiles) if(tile.Visual)
                foreach(var soft in tile.Visual.GetComponentsInChildren<LensShell>(true)) soft.gameObject.SetActive(value);
        }

        void Update()
        {
            if (!initialized || Time.unscaledTime < nextPlan) return;
            nextPlan = Time.unscaledTime + .35f;
            GeometryUtility.CalculateFrustumPlanes(viewer, planes);
            var localCamera = root.transform.InverseTransformPoint(viewer.transform.position);
            int budget = RuntimeTuning.MaxTriangles(settings);
            if (LockResidentTiles && activeLoads == 0 && budget == plannedBudget && !float.IsNaN(plannedAt.x) && Vector3.Distance(localCamera, plannedAt) < LockMoveM && PlanComplete()) return;
            plannedAt = localCamera; plannedBudget = budget;
            candidates.Clear();
            foreach (var tile in tiles)
            {
                tile.Wanted = -1;
                float distance = Vector3.Distance(tile.LocalBounds.ClosestPoint(localCamera), localCamera);
                if (distance > RuntimeTuning.LodDistance(settings, 2)) continue;
                int lod = tile.Data.Available(distance < RuntimeTuning.LodDistance(settings, 0) ? 0 : distance < RuntimeTuning.LodDistance(settings, 1) ? 1 : 2);
                var worldBounds = TransformBounds(tile.LocalBounds);
                bool inView = LockResidentTiles || GeometryUtility.TestPlanesAABB(planes, worldBounds);
                candidates.Add(new Candidate { Tile = tile, Lod = lod, Priority = distance + (inView ? 0 : 40) });
            }
            candidates.Sort((a, b) => a.Priority.CompareTo(b.Priority));
            int planned = 0;
            foreach (var candidate in candidates)
            {
                int lod = candidate.Lod;
                while (lod >= 0 && planned + candidate.Tile.Data.Count(lod) + candidate.Tile.Data.Count(2) > budget)
                    lod = candidate.Tile.Data.Available(lod + 1);
                if (lod < 0) continue;
                candidate.Tile.Wanted = lod;
                planned += candidate.Tile.Data.Count(lod) + candidate.Tile.Data.Count(2);
            }
            foreach (var tile in tiles)
            {
                if (tile.Wanted < 0) Release(tile);
                else if (tile.Loading && tile.Wanted != tile.Lod) { /* Re-evaluate after the bounded current request. */ }
            }
            foreach (var candidate in candidates)
            {
                var tile = candidate.Tile;
                if (activeLoads >= settings.LoadConcurrency) break;
                if (tile.Wanted < 0 || tile.Loading || tile.Lod == tile.Wanted || Time.unscaledTime < tile.RetryAfter) continue;
                int need = tile.Data.Count(tile.Wanted) + (tile.Collision ? 0 : tile.Data.Count(2));
                // A swap that does not add triangles (e.g. to a coarser level after the budget was lowered) always proceeds
                // and keeps the old visual until the new one is ready. Otherwise the current visual is released only when that
                // makes room for the replacement, so a load that cannot fit leaves no hole.
                int freed = tile.Visual ? tile.Data.Count(tile.Lod) : 0;
                bool adds = need > freed;
                if (adds && Triangles + reserved + need - freed > budget) continue;
                if (adds && Triangles + reserved + need > budget) tile.ReleaseVisual();
                _ = LoadTileAsync(tile, tile.Wanted, need);
            }
        }

        /// <summary>Every tile of the last plan is resident at its planned level, or waiting to retry after a failure.</summary>
        bool PlanComplete()
        {
            foreach (var tile in tiles)
                if (tile.Wanted >= 0 && (tile.Loading || tile.Lod != tile.Wanted && Time.unscaledTime >= tile.RetryAfter)) return false;
            return true;
        }

        Bounds TransformBounds(Bounds local)
        {
            var e = local.extents;
            var x = root.transform.TransformVector(e.x, 0, 0);
            var y = root.transform.TransformVector(0, e.y, 0);
            var z = root.transform.TransformVector(0, 0, e.z);
            var extent = new Vector3(Mathf.Abs(x.x) + Mathf.Abs(y.x) + Mathf.Abs(z.x), Mathf.Abs(x.y) + Mathf.Abs(y.y) + Mathf.Abs(z.y), Mathf.Abs(x.z) + Mathf.Abs(y.z) + Mathf.Abs(z.z));
            return new Bounds(root.transform.TransformPoint(local.center), extent * 2);
        }

        async Task LoadTileAsync(TileHandle tile, int lod, int budget)
        {
            tile.Loading = true; activeLoads++; reserved += budget;
            tile.Cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            var token = tile.Cancellation.Token;
            GltfImport visualImport = null, colliderImport = null;
            GameObject visual = null, collision = null;
            try
            {
                if (!tile.Collision)
                {
                    colliderImport = new GltfImport(materialGenerator:new TwinMaterialGenerator(material));
                    collision = await ImportAsync(colliderImport, tile, 2, collisions, token);
                    foreach (var renderer in collision.GetComponentsInChildren<Renderer>()) renderer.enabled = false;
                    foreach (var filter in collision.GetComponentsInChildren<MeshFilter>())
                    {
                        var collider = filter.gameObject.AddComponent<MeshCollider>();
                        collider.sharedMesh = filter.sharedMesh;
                        filter.gameObject.layer = 8;
                        filter.sharedMesh.UploadMeshData(false);
                        await Task.Yield();
                        token.ThrowIfCancellationRequested();
                    }
                }
                visualImport = new GltfImport(materialGenerator:new TwinMaterialGenerator(material));
                visual = await ImportAsync(visualImport, tile, lod, visuals, token);
                foreach (var renderer in visual.GetComponentsInChildren<MeshRenderer>())
                {
                    renderer.sharedMaterial = material;
                    renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
                }
                foreach (var filter in visual.GetComponentsInChildren<MeshFilter>())
                {
                    ArchitecturalMesh.Prepare(filter,edgeMaterial);
                    var shell=new GameObject("Lens soft shell",typeof(MeshFilter),typeof(MeshRenderer),typeof(LensShell)); shell.transform.SetParent(filter.transform,false);
                    shell.GetComponent<MeshFilter>().sharedMesh=filter.sharedMesh;
                    var shellRenderer=shell.GetComponent<MeshRenderer>(); shellRenderer.sharedMaterial=softMaterial; shellRenderer.shadowCastingMode=ShadowCastingMode.Off; shellRenderer.receiveShadows=false;
                    shell.SetActive(lens); filter.sharedMesh.UploadMeshData(true);
                    await Task.Yield(); token.ThrowIfCancellationRequested();
                }
                token.ThrowIfCancellationRequested();
                if (tile.Wanted < 0) throw new OperationCanceledException();
                foreach (var child in visual.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = 11;
                tile.ReleaseVisual();
                tile.Visual = visual; tile.VisualImport = visualImport; tile.Lod = lod;
                tile.Architecture=visual.GetComponentsInChildren<ArchitecturalMesh>(true);
                foreach(var cached in tile.Architecture) cached.SetVisible(technical);
                visual.SetActive(true); visual = null; visualImport = null;
                if (collision) { tile.Collision = collision; tile.ColliderImport = colliderImport; collision.SetActive(true); collision = null; colliderImport = null; TileVersion++; CollisionLoaded?.Invoke(tile); }
                tile.Failures = 0;
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                tile.Failures++; tile.RetryAfter = Time.unscaledTime + Mathf.Min(60, 2 << Mathf.Min(tile.Failures, 5));
                DevLog.Write("Tile " + tile.Data.id + " failed: " + error.Message);
            }
            finally
            {
                if (visual) Destroy(visual); if (collision) Destroy(collision);
                visualImport?.Dispose(); colliderImport?.Dispose();
                tile.Cancellation.Dispose(); tile.Cancellation = null;
                tile.Loading = false; activeLoads--; reserved -= budget;
            }
        }

        async Task<GameObject> ImportAsync(GltfImport importer, TileHandle tile, int lod, Transform parent, CancellationToken token)
        {
            var container = new GameObject(tile.Data.id + " LOD" + lod);
            container.SetActive(false); container.transform.SetParent(parent, false);
            // glTFast already reflected X. This single proper rotation produces (x,z,y).
            container.transform.localRotation = Quaternion.Euler(0, 180, 0);
            try
            {
                if (!await importer.Load(TwinPaths.Url(DataRoot, tile.Data.files[lod.ToString()]), cancellationToken: token)) throw new Exception("GLB load rejected");
                if (!await importer.InstantiateMainSceneAsync(container.transform, token)) throw new Exception("GLB scene rejected");
                return container;
            }
            catch { Destroy(container); throw; }
        }

        void OnDestroy()
        {
            lifetime.Cancel();
            foreach (var tile in tiles) Release(tile);
            lifetime.Dispose();
            if(softMaterial) Destroy(softMaterial);
            if(material) Destroy(material);
        }
        void Release(TileHandle tile)
        {
            if (tile.Collision) { TileVersion++; CollisionReleasing?.Invoke(tile); }
            tile.Dispose();
        }
    }
}

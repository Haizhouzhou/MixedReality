using System;
using System.Collections.Generic;
using UnityEngine;

namespace TwinInspector
{
    /// <summary>Four-degree-of-freedom registration of the headset's scene mesh to the twin, in world (Y-up) coordinates.
    /// Gravity is shared, so only yaw and translation are solved: floor height first, then yaw candidates from the
    /// dominant wall directions, a floor-plan search for position, and point-to-plane ICP with robust weights.</summary>
    /// <remarks>Pure math on plain arrays: safe on a worker thread (no Unity object or native math calls).</remarks>
    public static class AutoAligner
    {
        public sealed class Cloud
        {
            public Vector3[] Points, Normals;
            /// <summary>Per point: part of a wall that rises from the floor to at least 2 m (see <see cref="WallColumns"/>);
            /// null until <see cref="MarkWalls"/> runs.</summary>
            public bool[] Walls;
            public int Count => Points?.Length ?? 0;
        }

        /// <summary>Maps scene points onto the twin: p' = Rotate(p, Yaw) + Translation (Yaw in radians about +Y).</summary>
        public struct Result
        {
            public bool Found;
            public float Yaw;
            public Vector3 Translation;
            public float Inliers, Rms, Ambiguity, SceneFloor;
            /// <summary>How well the matched walls fix horizontal position: the weaker over the stronger direction of their normals
            /// (0 = only parallel walls, so the scan can slide along them; 1 = walls in all directions).</summary>
            public float Constraint;
            /// <summary>The fit near the current alignment was kept although a distant one scored up to 15% higher.</summary>
            public bool KeptCurrent;
            public int Candidates;
            public string Reason;
            /// <summary>Every refined candidate (yaw, translation, wall inlier fraction, RMS, ceiling share and count, combined score,
            /// twin floor points behind its height), for logs and review.</summary>
            public (float yaw, Vector3 t, float inliers, float rms, float ceiling, int ceilingPoints, float score, int floorPoints)[] All;
            public bool Slides => Found && Constraint < MinConstraint;
            /// <summary>Share of scanned ceiling points that meet a twin ceiling at the same height (within 15 cm), counted only
            /// where the twin has a ceiling above them; <see cref="CeilingPoints"/> is how many were counted.</summary>
            public float Ceiling;
            public int CeilingPoints;
            /// <summary>Ceiling was scanned but agreed for no candidate, so it was left out of the decision.</summary>
            public bool CeilingIgnored;
            /// <summary>The twin's main floor used for the wall band (see <see cref="AutoAligner.TwinFloor"/>).</summary>
            public float TwinFloor;
            /// <summary>Scanned floor points that found twin floor under them and set the height. Under 50, the height came from
            /// the twin's main floor instead of the floor under the scan.</summary>
            public int FloorPoints;
            /// <summary>Enough ceiling under twin ceiling was scanned for the ceiling to count.</summary>
            public bool CeilingSeen => CeilingPoints >= MinCeilingPoints;
            /// <summary>No ceiling to judge by, or the ceiling heights agree: a placement under a ceiling of another height is wrong.</summary>
            public bool CeilingAgrees => !CeilingSeen || Ceiling >= .5f;
            /// <summary>Thresholds for presenting a result as reliable rather than to be checked carefully.</summary>
            public bool Reliable => Found && Inliers >= .45f && Rms <= .04f && Ambiguity >= 1.15f && !Slides && CeilingAgrees;
        }

        /// <remarks>A vertical surface is a wall only where it rises from the floor (bottom within <see cref="WallBottomMax"/>) to at
        /// least <see cref="WallTopMin"/> above it; then all of it counts, low part included. Desks, cabinets, chairs and boxes do
        /// not reach 2 m and are left out (field test, HG E3). Where taller things stand (demo day: poster panels about 2 m high),
        /// the operator raises it in 0.2 m steps (<see cref="WallTopChoices"/>); one step is one height bin of
        /// <see cref="WallColumns"/>, so 2.35 m would act as 2.2 m.</remarks>
        public const float Voxel = .05f, GridCell = .2f, WallTopMin = 2f, WallBottomMax = .5f, MinConstraint = .12f;
        public static readonly float[] WallTopChoices = { 2f, 2.2f, 2.4f, 2.6f };
        /// <remarks>Ceilings: horizontal surfaces at least 2.2 m above the floor (above heads and most furniture). Sections and
        /// floors of a building differ in ceiling height, so the ceiling tells apart places whose walls look alike.</remarks>
        public const float CeilingAbove = 2.2f, CeilingTolerance = .15f;
        public const int MinCeilingPoints = 300;
        const int MaxCeilingPoints = 3000, MaxCeilingCells = 400;
        /// <summary>A fit this close to the current alignment is "near" it: kept unless a distant fit scores clearly higher.</summary>
        const float NearYaw = 15 * Mathf.Deg2Rad, NearDistance = 1.5f, NearShare = .85f;
        const int MaxIcpPoints = 6000, TopPerYaw = 3, IcpCandidates = 6;

        /// <summary>Same convention as Quaternion.Euler(0, degrees, 0) applied to a vector.</summary>
        public static Vector3 Rotate(Vector3 p, float yaw)
        {
            float c = Mathf.Cos(yaw), s = Mathf.Sin(yaw);
            return new Vector3(c * p.x + s * p.z, p.y, -s * p.x + c * p.z);
        }

        /// <summary>Voxel average of points and normals; keeps one representative per occupied voxel.</summary>
        public static Cloud Downsample(Cloud cloud, float voxel = Voxel)
        {
            var sums = new Accumulator(voxel);
            for (int i = 0; i < cloud.Count; i++) sums.Add(cloud.Points[i], cloud.Normals[i]);
            return sums.ToCloud();
        }

        /// <summary>A visibly wrong placement for showing alignment from a mess: 30–60° and 2.5–4 m off, beyond what Solve treats as near the current alignment.</summary>
        public static (float yaw, Vector3 shift) Scramble(System.Random random)
        {
            float Between(float low, float high) => low + (float)random.NextDouble() * (high - low);
            float yaw = Between(30, 60) * Mathf.Deg2Rad * (random.Next(2) == 0 ? -1 : 1), heading = Between(0, 2 * Mathf.PI), distance = Between(2.5f, 4);
            return (yaw, new Vector3(Mathf.Sin(heading) * distance, .4f, Mathf.Cos(heading) * distance));
        }

        /// <summary>Merges points per voxel, averaging position and normal, so dense and sparse sources weigh alike.</summary>
        public sealed class Accumulator
        {
            readonly Dictionary<long, (Vector3 p, Vector3 n, int k)> sums = new Dictionary<long, (Vector3, Vector3, int)>();
            readonly float voxel;
            public Accumulator(float voxelSize = Voxel) => voxel = voxelSize;
            public int Count => sums.Count;
            public void Add(Vector3 p, Vector3 n)
            {
                long key = Key(Mathf.FloorToInt(p.x / voxel), Mathf.FloorToInt(p.y / voxel), Mathf.FloorToInt(p.z / voxel));
                sums.TryGetValue(key, out var s);
                sums[key] = (s.p + p, s.n + n, s.k + 1);
            }
            public Cloud ToCloud()
            {
                var points = new Vector3[sums.Count]; var normals = new Vector3[sums.Count]; int j = 0;
                foreach (var s in sums.Values) { points[j] = s.p / s.k; normals[j] = s.n.sqrMagnitude > 1e-8f ? s.n.normalized : Vector3.up; j++; }
                return new Cloud { Points = points, Normals = normals };
            }
        }

        /// <summary>Samples triangles every <paramref name="spacing"/> metres after <paramref name="matrix"/>, with face normals turned
        /// to agree with the vertex normals; <paramref name="keep"/> filters samples (null keeps all).</summary>
        /// <remarks>Twin walls are often two large triangles, so vertices alone would leave them nearly empty.</remarks>
        public static void SampleSurface(Accumulator into, Vector3[] vertices, Vector3[] normals, int[] triangles, Matrix4x4 matrix, float spacing, Func<Vector3, bool> keep = null)
        {
            for (int i = 0; i + 2 < triangles.Length; i += 3)
            {
                int ia = triangles[i], ib = triangles[i + 1], ic = triangles[i + 2];
                Vector3 a = matrix.MultiplyPoint3x4(vertices[ia]), b = matrix.MultiplyPoint3x4(vertices[ib]), c = matrix.MultiplyPoint3x4(vertices[ic]);
                var n = Vector3.Cross(b - a, c - a);
                if (n.sqrMagnitude < 1e-12f) continue;
                n.Normalize();
                if (normals != null && normals.Length == vertices.Length && Vector3.Dot(n, matrix.MultiplyVector(normals[ia] + normals[ib] + normals[ic])) < 0) n = -n;
                float edge = Mathf.Max((b - a).magnitude, Mathf.Max((c - b).magnitude, (a - c).magnitude));
                int k = Mathf.Clamp(Mathf.CeilToInt(edge / spacing), 1, 2000);
                for (int u = 0; u <= k; u++)
                    for (int v = 0; u + v <= k; v++)
                    {
                        var p = a + (b - a) * (u / (float)k) + (c - a) * (v / (float)k);
                        if (keep == null || keep(p)) into.Add(p, n);
                    }
            }
        }

        /// <summary>Floor height: the tracked floor <paramref name="hint"/> when enough upward surface lies within 25 cm of it, otherwise the
        /// lowest broad upward surface between 0.4 and 2.4 m below the head; NaN if too little floor was seen.</summary>
        /// <remarks>Lowest, not largest: a headset looking ahead scans desk tops more than the floor.</remarks>
        public static float EstimateFloor(Cloud scene, float headY, float hint = float.NaN)
        {
            const float bin = .02f, low = 2.4f, high = .4f;
            int bins = Mathf.CeilToInt((low - high) / bin); var counts = new int[bins];
            for (int i = 0; i < scene.Count; i++)
            {
                if (scene.Normals[i].y < .9f) continue;
                int b = Mathf.FloorToInt((scene.Points[i].y - (headY - low)) / bin);
                if (b >= 0 && b < bins) counts[b]++;
            }
            int peak = 0; for (int b = 1; b < bins; b++) if (counts[b] > counts[peak]) peak = b;
            if (counts[peak] < 40) return float.NaN;
            int best = -1;
            if (!float.IsNaN(hint))
                for (int b = 0; b < bins; b++)
                    if (Mathf.Abs(headY - low + (b + .5f) * bin - hint) <= .25f && counts[b] >= 40 && (best < 0 || counts[b] > counts[best])) best = b;
            if (best < 0)
                for (int b = 0; b < bins && best < 0; b++) if (counts[b] >= Math.Max(40, counts[peak] / 4)) best = b;
            float centre = headY - low + (best + .5f) * bin, sum = 0; int n = 0;
            for (int i = 0; i < scene.Count; i++)
                if (scene.Normals[i].y >= .9f && Mathf.Abs(scene.Points[i].y - centre) <= .05f) { sum += scene.Points[i].y; n++; }
            return n > 0 ? sum / n : centre;
        }

        /// <summary>The twin's main floor: the horizontal level within 1.5 m of <paramref name="datum"/> with the most surface,
        /// or <paramref name="datum"/> when the twin has hardly any floor there.</summary>
        public static float TwinFloor(Cloud twin, float datum)
        {
            const float bin = .02f, range = 1.5f;
            int bins = Mathf.CeilToInt(2 * range / bin); var counts = new int[bins];
            for (int i = 0; i < twin.Count; i++)
            {
                if (twin.Normals[i].y < .9f) continue;
                int b = Mathf.FloorToInt((twin.Points[i].y - (datum - range)) / bin);
                if (b >= 0 && b < bins) counts[b]++;
            }
            int peak = 0; for (int b = 1; b < bins; b++) if (counts[b] > counts[peak]) peak = b;
            if (counts[peak] < 40) return datum;
            float centre = datum - range + (peak + .5f) * bin, sum = 0; int n = 0;
            for (int i = 0; i < twin.Count; i++)
                if (twin.Normals[i].y >= .9f && Mathf.Abs(twin.Points[i].y - centre) <= .03f) { sum += twin.Points[i].y; n++; }
            return n > 0 ? sum / n : centre;
        }

        static bool Ceiling(Vector3 p, Vector3 n, float floor) => Mathf.Abs(n.y) > .9f && p.y > floor + CeilingAbove;

        /// <summary>Vertical-surface occupancy per 0.2 m floor-plan cell and 10° direction (modulo 180°), as a bit mask of 0.2 m
        /// height bins from 0.4 m below the floor. A column is a wall when, merged with its neighbouring cells and directions,
        /// it starts within <see cref="WallBottomMax"/> of the floor, reaches <see cref="WallTopMin"/>, and at least 60 % of the
        /// bins in between are seen (windows and occlusions leave gaps).</summary>
        public sealed class WallColumns
        {
            public const float Cell = .2f, Bin = .2f, Bottom = -.4f; public const int Directions = 18;
            readonly Dictionary<long, uint> masks = new Dictionary<long, uint>();
            public static bool Vertical(Vector3 n) => Mathf.Abs(n.y) < .3f;
            public static int Direction(Vector3 n) => Mathf.Min(Directions - 1, (int)(Mathf.Repeat(Mathf.Atan2(n.x, n.z) * Mathf.Rad2Deg, 180) / (180f / Directions)));
            public static int HeightBin(float height) => Mathf.Clamp(Mathf.FloorToInt((height - Bottom) / Bin), 0, 31);
            public static long Key(int x, int z, int direction) => ((long)(x + (1 << 23)) << 29) | ((long)(z + (1 << 23)) << 5) | (long)direction;
            public static (int x, int z, int direction) Split(long key) => ((int)(key >> 29) - (1 << 23), (int)((key >> 5) & ((1 << 24) - 1)) - (1 << 23), (int)(key & 31));
            public void Add(long key, uint bits) { masks.TryGetValue(key, out uint m); masks[key] = m | bits; }
            public static (int x, int z) CellOf(Vector3 p) => (Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.z / Cell));
            public void Add(int x, int z, int direction, uint bits) { masks.TryGetValue(Key(x, z, direction), out uint m); masks[Key(x, z, direction)] = m | bits; }
            public void Add(Vector3 p, Vector3 n, float floor)
            { if (!Vertical(n)) return; var (x, z) = CellOf(p); Add(x, z, Direction(n), 1u << HeightBin(p.y - floor)); }
            public uint Merged(int x, int z, int direction)
            {
                uint m = 0;
                for (int dx = -1; dx <= 1; dx++) for (int dz = -1; dz <= 1; dz++) for (int dd = -1; dd <= 1; dd++)
                    if (masks.TryGetValue(Key(x + dx, z + dz, (direction + dd + Directions) % Directions), out uint b)) m |= b;
                return m;
            }
            public bool Tall(int x, int z, int direction, float wallTopMin = WallTopMin) => TallMask(Merged(x, z, direction), wallTopMin);
            public bool Tall(Vector3 p, Vector3 n, float wallTopMin = WallTopMin) { if (!Vertical(n)) return false; var (x, z) = CellOf(p); return Tall(x, z, Direction(n), wallTopMin); }
            public static bool TallMask(uint m) => TallMask(m, WallTopMin);
            public static bool TallMask(uint m, float wallTopMin)
            {
                if (m == 0) return false;
                int low = 0; while ((m & (1u << low)) == 0) low++;
                int high = 31; while ((m & (1u << high)) == 0) high--;
                int bottom = HeightBin(WallBottomMax), top = HeightBin(wallTopMin + .01f); // the bin that starts at wallTopMin: the surface must reach it
                if (low > bottom || high < top) return false;
                int seen = 0; for (int b = low; b <= top; b++) if ((m & (1u << b)) != 0) seen++;
                return seen >= .6f * (top - low + 1);
            }
            public IEnumerable<KeyValuePair<long, uint>> Entries => masks;
        }

        /// <summary>Marks the points of walls that rise from <paramref name="floor"/> to at least <paramref name="wallTopMin"/>.</summary>
        public static void MarkWalls(Cloud cloud, float floor, float wallTopMin = WallTopMin)
        {
            var columns = new WallColumns();
            for (int i = 0; i < cloud.Count; i++) columns.Add(cloud.Points[i], cloud.Normals[i], floor);
            var walls = new bool[cloud.Count]; var known = new Dictionary<long, bool>();
            for (int i = 0; i < cloud.Count; i++)
            {
                var n = cloud.Normals[i]; if (!WallColumns.Vertical(n)) continue;
                var (x, z) = WallColumns.CellOf(cloud.Points[i]); int d = WallColumns.Direction(n); long key = WallColumns.Key(x, z, d);
                if (!known.TryGetValue(key, out bool tall)) known[key] = tall = columns.Tall(x, z, d, wallTopMin);
                walls[i] = tall;
            }
            cloud.Walls = walls;
        }
        static bool Wall(Cloud cloud, int i, float floor) { if (cloud.Walls == null || cloud.Walls.Length != cloud.Count) MarkWalls(cloud, floor); return cloud.Walls[i]; }

        /// <summary>Dominant wall heading modulo 90° (4θ circular mean) and its strength in [0, 1].</summary>
        public static (float heading, float strength, int walls) WallDirection(Cloud cloud, float floor)
        {
            double c = 0, s = 0; int n = 0;
            for (int i = 0; i < cloud.Count; i++)
            {
                var normal = cloud.Normals[i];
                if (!Wall(cloud, i, floor)) continue;
                double a = 4 * Math.Atan2(normal.x, normal.z); c += Math.Cos(a); s += Math.Sin(a); n++;
            }
            return n == 0 ? (0, 0, 0) : ((float)(Math.Atan2(s, c) / 4), (float)(Math.Sqrt(c * c + s * s) / n), n);
        }

        /// <param name="floorHint">Tracked floor height in world, or NaN.</param>
        /// <remarks>The current alignment is identity here: it is always refined as a candidate and preferred when nearly as good.</remarks>
        /// <param name="wallTopMin">How high a vertical surface must reach above the floor to count as a wall (<see cref="WallTopChoices"/>).</param>
        public static Result Solve(Cloud twin, Cloud scene, float twinFloor, float headY, float floorHint = float.NaN, float wallTopMin = WallTopMin)
        {
            var result = new Result { Reason = "" };
            if (twin.Count < 100 || scene.Count < 100) { result.Reason = "too few points"; return result; }
            // The space's datum is not always the floor of the room being scanned (in HG E3 the corridor lies 0.42 m above the hall), so the wall
            // band and the starting height count from the twin's main floor near the datum.
            twinFloor = TwinFloor(twin, twinFloor); result.TwinFloor = twinFloor;
            float sceneFloor = EstimateFloor(scene, headY, floorHint);
            bool floorKnown = !float.IsNaN(sceneFloor);
            if (!floorKnown) sceneFloor = headY - 1.6f;
            result.SceneFloor = sceneFloor;
            MarkWalls(twin, twinFloor, wallTopMin); MarkWalls(scene, sceneFloor, wallTopMin);
            float dy = twinFloor - sceneFloor;

            var (twinHeading, twinStrength, twinWalls) = WallDirection(twin, twinFloor);
            var (sceneHeading, sceneStrength, sceneWalls) = WallDirection(scene, sceneFloor);
            if (sceneWalls < 200 || twinWalls < 200) { result.Reason = "too little wall surface"; return result; }
            var yaws = new List<float>();
            if (twinStrength > .25f && sceneStrength > .25f)
                for (int k = 0; k < 4; k++) yaws.Add(twinHeading - sceneHeading + k * Mathf.PI / 2);
            else
                for (int k = 0; k < 36; k++) yaws.Add(k * Mathf.PI / 18);

            var grid = new TwinGrid(twin, twinFloor);
            var heights = new HeightColumns(twin);
            var ceiling = Subsample(Select(scene, (p, n) => Ceiling(p, n, sceneFloor)), MaxCeilingPoints);
            var floorSample = Subsample(Select(scene, (p, n) => Mathf.Abs(n.y) > .9f && Mathf.Abs(p.y - sceneFloor) < .1f), MaxCeilingPoints);
            var starts = new List<(float yaw, Vector3 t, float score)>();
            foreach (float yaw in yaws) starts.AddRange(grid.Search(scene, sceneFloor, yaw, dy, TopPerYaw));
            starts.Sort((a, b) => b.score.CompareTo(a.score));
            if (starts.Count == 0) { result.Reason = "no floor-plan overlap"; return result; }

            var index = new SpatialIndex(twin, .25f);
            var sample = Subsample(Structure(scene, sceneFloor), MaxIcpPoints);
            var refined = new List<(float yaw, Vector3 t, float inliers, float rms, float ceiling, int ceilingPoints, float score, int floorPoints)>();
            // The current alignment always competes, so a nearly right twin is refined rather than replaced by a look-alike.
            var tries = new List<(float yaw, Vector3 t)> { (0, new Vector3(0, dy, 0)) };
            for (int i = 0; i < Math.Min(IcpCandidates, starts.Count); i++) tries.Add((starts[i].yaw, starts[i].t));
            foreach (var (startYaw, startT) in tries)
            {
                var (yaw, t) = Icp(index, sample, startYaw, startT, !floorKnown);
                // Height from the twin's own floor under the scan, not the space's datum: a room whose floor lies off the
                // datum would otherwise sit too high or low, which walls do not notice but ceilings and the overlay do.
                int floorPoints = 0;
                if (floorKnown) { var (offset, counted) = heights.Offset(floorSample, yaw, t, .6f); floorPoints = counted; if (counted >= 50) t.y += offset; }
                var (inliers, rms) = Evaluate(index, sample, yaw, t, sceneFloor);
                var (ceilingShare, ceilingPoints) = heights.Ceiling(ceiling, yaw, t);
                refined.Add((yaw, t, inliers, rms, ceilingShare, ceilingPoints, Score(inliers, ceilingShare, ceilingPoints, ceiling.Count), floorPoints));
            }
            // When no candidate's ceiling agrees at all, the twin's ceiling differs from the room (suspended ceiling, lamps,
            // ducts) or was not captured: then the ceiling cannot tell candidates apart and must not count against them.
            float bestCeiling = 0; bool judged = false;
            foreach (var r in refined) if (r.ceilingPoints >= MinCeilingPoints) { judged = true; bestCeiling = Math.Max(bestCeiling, r.ceiling); }
            // Only when some candidate had enough ceiling under twin ceiling to judge: otherwise nothing was decided by it anyway.
            if (judged && bestCeiling < .2f)
            {
                result.CeilingIgnored = true;
                for (int i = 0; i < refined.Count; i++) { var r = refined[i]; r.score = r.inliers; refined[i] = r; }
            }
            result.Candidates = refined.Count; result.All = refined.ToArray();
            float bestInliers = 0, bestScore = 0;
            foreach (var r in refined) { bestInliers = Math.Max(bestInliers, r.inliers); bestScore = Math.Max(bestScore, r.score); }
            if (bestInliers < .2f) { result.Reason = "no candidate matched"; return result; }

            // A fit near the current alignment wins unless a distant one is clearly better: symmetric halls have look-alikes,
            // and the user's rough placement (or a previous alignment) says which one is meant.
            int chosen = -1; float cost = float.MaxValue;
            for (int i = 0; i < refined.Count; i++)
                if (Near(refined[i].yaw, refined[i].t) && refined[i].score >= NearShare * bestScore && (chosen < 0 || refined[i].score > refined[chosen].score)) chosen = i;
            bool kept = chosen >= 0;
            if (!kept)
                // Among near-equal fits, prefer the smallest change from the current alignment.
                for (int i = 0; i < refined.Count; i++)
                {
                    if (refined[i].score < .97f * bestScore) continue;
                    float c = Mathf.Abs(Mathf.DeltaAngle(0, refined[i].yaw * Mathf.Rad2Deg)) / 10 + new Vector2(refined[i].t.x, refined[i].t.z).magnitude;
                    if (c < cost) { cost = c; chosen = i; }
                }
            var pick = refined[chosen];
            // Distant look-alikes do not make a kept-near fit ambiguous; other near fits (sliding along a wall) still do.
            float runnerUp = 0;
            foreach (var r in refined)
                if (Distinct(r.yaw, r.t, pick.yaw, pick.t) && (!kept || Near(r.yaw, r.t))) runnerUp = Math.Max(runnerUp, r.score);
            result.Found = true; result.Yaw = Mathf.Repeat(pick.yaw + Mathf.PI, 2 * Mathf.PI) - Mathf.PI; result.Translation = pick.t;
            result.Inliers = pick.inliers; result.Rms = pick.rms; result.Ambiguity = runnerUp > 0 ? pick.score / runnerUp : 10;
            result.Ceiling = pick.ceiling; result.CeilingPoints = result.CeilingIgnored ? 0 : pick.ceilingPoints; result.FloorPoints = pick.floorPoints;
            result.KeptCurrent = kept && pick.score < bestScore - 1e-4f;
            result.Constraint = Constraint(index, sample, pick.yaw, pick.t, sceneFloor);
            return result;
        }

        /// <summary>Wall inliers, scaled by the ceiling: up to ×1 where the ceiling heights agree, down to ×0.5 where they do not,
        /// ×0.75 where too little scanned ceiling lies under twin ceiling to judge. Without any scanned ceiling, wall inliers alone.</summary>
        public static float Score(float inliers, float ceiling, int ceilingPoints, int ceilingScanned)
            => ceilingScanned < MinCeilingPoints ? inliers : ceilingPoints >= MinCeilingPoints ? inliers * (.5f + .5f * ceiling) : inliers * .75f;

        static Cloud Select(Cloud cloud, Func<Vector3, Vector3, bool> keep)
        {
            var p = new List<Vector3>(); var q = new List<Vector3>();
            for (int i = 0; i < cloud.Count; i++) if (keep(cloud.Points[i], cloud.Normals[i])) { p.Add(cloud.Points[i]); q.Add(cloud.Normals[i]); }
            return new Cloud { Points = p.ToArray(), Normals = q.ToArray() };
        }

        /// <summary>Heights of the twin's horizontal surfaces (floors, landings, ceilings) per 25 cm column of the floor plan.</summary>
        public sealed class HeightColumns
        {
            const float Cell = .25f;
            readonly Dictionary<long, List<float>> heights = new Dictionary<long, List<float>>();
            public HeightColumns(Cloud twin)
            {
                for (int i = 0; i < twin.Count; i++)
                {
                    if (Mathf.Abs(twin.Normals[i].y) <= .9f) continue;
                    var p = twin.Points[i]; long key = Column(p);
                    if (!heights.TryGetValue(key, out var list)) heights[key] = list = new List<float>();
                    bool known = false; foreach (float h in list) if (Mathf.Abs(h - p.y) < .03f) { known = true; break; }
                    if (!known) list.Add(p.y);
                }
            }
            static long Column(Vector3 p) => Key(Mathf.FloorToInt(p.x / Cell), 0, Mathf.FloorToInt(p.z / Cell));
            bool Nearest(Vector3 p, float within, out float height)
            {
                height = 0; if (!heights.TryGetValue(Column(p), out var list)) return false;
                float best = within;  bool found = false;
                foreach (float h in list) if (Mathf.Abs(h - p.y) <= best) { best = Mathf.Abs(h - p.y); height = h; found = true; }
                return found;
            }
            /// <summary>Median vertical gap from the moved points to the nearest twin surface within <paramref name="within"/>, and how many had one.</summary>
            public (float offset, int counted) Offset(Cloud points, float yaw, Vector3 t, float within)
            {
                var gaps = new List<float>();
                for (int i = 0; i < points.Count; i++) { var p = Rotate(points.Points[i], yaw) + t; if (Nearest(p, within, out float h)) gaps.Add(h - p.y); }
                if (gaps.Count == 0) return (0, 0);
                gaps.Sort(); return (gaps[gaps.Count / 2], gaps.Count);
            }
            /// <summary>Of the moved ceiling points with a twin surface within 1 m above or below, the share within
            /// <see cref="CeilingTolerance"/> of it; and their count. Columns without twin surface near ceiling height do not count.</summary>
            public (float share, int counted) Ceiling(Cloud ceiling, float yaw, Vector3 t)
            {
                int counted = 0, hits = 0;
                for (int i = 0; i < ceiling.Count; i++)
                {
                    var p = Rotate(ceiling.Points[i], yaw) + t;
                    if (!Nearest(p, 1f, out float h)) continue;
                    counted++; if (Mathf.Abs(h - p.y) < CeilingTolerance) hits++;
                }
                return (counted > 0 ? hits / (float)counted : 0, counted);
            }
        }

        static bool Near(float yaw, Vector3 t) => Mathf.Abs(Mathf.DeltaAngle(0, yaw * Mathf.Rad2Deg)) <= NearYaw * Mathf.Rad2Deg && new Vector2(t.x, t.z).magnitude <= NearDistance;

        /// <summary>Drops vertical surfaces that are not floor-to-2 m walls (furniture, people's legs, boxes); keeps the rest.</summary>
        static Cloud Structure(Cloud scene, float floor)
        {
            var p = new List<Vector3>(); var q = new List<Vector3>(); var w = new List<bool>();
            for (int i = 0; i < scene.Count; i++)
            {
                bool wall = Wall(scene, i, floor);
                if (!WallColumns.Vertical(scene.Normals[i]) || wall) { p.Add(scene.Points[i]); q.Add(scene.Normals[i]); w.Add(wall); }
            }
            return new Cloud { Points = p.ToArray(), Normals = q.ToArray(), Walls = w.ToArray() };
        }

        /// <summary>Weaker over stronger eigenvalue of Σ n·nᵀ (horizontal parts) over matched wall points.</summary>
        public static float Constraint(SpatialIndex twin, Cloud scene, float yaw, Vector3 t, float sceneFloor)
        {
            double a = 0, b = 0, c = 0;
            for (int i = 0; i < scene.Count; i++)
            {
                if (!Wall(scene, i, sceneFloor)) continue;
                var p = Rotate(scene.Points[i], yaw) + t;
                if (!twin.Nearest(p, .1f, out var q, out var n) || Mathf.Abs(Vector3.Dot(n, p - q)) >= .05f || Mathf.Abs(n.y) >= .3f) continue;
                a += n.x * n.x; b += n.x * n.z; c += n.z * n.z;
            }
            double mean = (a + c) / 2, spread = Math.Sqrt((a - c) * (a - c) / 4 + b * b);
            return mean + spread > 0 ? (float)((mean - spread) / (mean + spread)) : 0;
        }

        static bool Distinct(float yawA, Vector3 tA, float yawB, Vector3 tB)
            => Mathf.Abs(Mathf.DeltaAngle(yawA * Mathf.Rad2Deg, yawB * Mathf.Rad2Deg)) > 3 || Vector3.Distance(tA, tB) > .5f;

        static Cloud Subsample(Cloud cloud, int max)
        {
            if (cloud.Count <= max) return cloud;
            int step = Mathf.CeilToInt(cloud.Count / (float)max), n = (cloud.Count + step - 1) / step;
            var p = new Vector3[n]; var q = new Vector3[n]; var w = cloud.Walls != null && cloud.Walls.Length == cloud.Count ? new bool[n] : null;
            for (int i = 0, j = 0; i < cloud.Count && j < n; i += step, j++) { p[j] = cloud.Points[i]; q[j] = cloud.Normals[i]; if (w != null) w[j] = cloud.Walls[i]; }
            return new Cloud { Points = p, Normals = q, Walls = w };
        }

        /// <summary>Point-to-plane ICP over (yaw, x, y, z); height is held unless the scene floor was not seen.</summary>
        static (float yaw, Vector3 t) Icp(SpatialIndex twin, Cloud scene, float yaw, Vector3 t, bool solveHeight)
        {
            foreach (var (radius, iterations) in new[] { (.5f, 8), (.25f, 8), (.1f, 8) })
                for (int iteration = 0; iteration < iterations; iteration++)
                {
                    var moved = new Vector3[scene.Count]; var centre = Vector3.zero;
                    for (int i = 0; i < scene.Count; i++) { moved[i] = Rotate(scene.Points[i], yaw) + t; centre += moved[i]; }
                    centre /= scene.Count;
                    var a = new double[4, 4]; var b = new double[4]; int used = 0;
                    for (int i = 0; i < scene.Count; i++)
                    {
                        if (!twin.Nearest(moved[i], radius, out var q, out var n)) continue;
                        var rel = moved[i] - centre;
                        double r = Vector3.Dot(n, moved[i] - q);
                        double w = Math.Abs(r) < .03 ? 1 : .03 / Math.Abs(r);
                        // d(moved)/d(yaw) for a rotation about +Y through the centre: (rel.z, 0, -rel.x).
                        var j = new[] { (double)(n.x * rel.z - n.z * rel.x), n.x, solveHeight ? n.y : 0, n.z };
                        for (int u = 0; u < 4; u++) { b[u] -= w * j[u] * r; for (int v = 0; v < 4; v++) a[u, v] += w * j[u] * j[v]; }
                        used++;
                    }
                    if (used < 50) break;
                    if (!solveHeight) { a[2, 2] = 1; b[2] = 0; }
                    // Light damping: a direction no surface constrains (along parallel walls) stays put instead of making the system singular.
                    double trace = a[0, 0] + a[1, 1] + a[2, 2] + a[3, 3];
                    for (int u = 0; u < 4; u++) a[u, u] += 1e-3 * trace / 4 + 1e-9;
                    var x = SolveLinear(a, b); if (x == null) break;
                    float dYaw = (float)x[0]; var dt = new Vector3((float)x[1], (float)x[2], (float)x[3]);
                    yaw += dYaw; t = Rotate(t - centre, dYaw) + centre + dt;
                    if (Math.Abs(dYaw) < 1e-5 && dt.sqrMagnitude < 1e-8f) break;
                }
            return (yaw, t);
        }

        /// <summary>Fraction of scene wall points within 5 cm of a twin surface (10 cm search), and their RMS distance.</summary>
        /// <remarks>Walls above the furniture band only: floor points fit anywhere on a floor and would hide a placement slid along a wall.</remarks>
        public static (float inliers, float rms) Evaluate(SpatialIndex twin, Cloud scene, float yaw, Vector3 t, float sceneFloor)
        {
            int walls = 0, inliers = 0; double sum = 0;
            for (int i = 0; i < scene.Count; i++)
            {
                if (!Wall(scene, i, sceneFloor)) continue;
                walls++;
                var p = Rotate(scene.Points[i], yaw) + t;
                if (!twin.Nearest(p, .1f, out var q, out var n)) continue;
                float r = Mathf.Abs(Vector3.Dot(n, p - q));
                if (r < .05f) { inliers++; sum += r * r; }
            }
            return (walls > 0 ? inliers / (float)walls : 0, inliers > 0 ? (float)Math.Sqrt(sum / inliers) : float.PositiveInfinity);
        }

        static double[] SolveLinear(double[,] a, double[] b)
        {
            int n = b.Length; var m = new double[n, n + 1];
            for (int i = 0; i < n; i++) { for (int j = 0; j < n; j++) m[i, j] = a[i, j]; m[i, n] = b[i]; }
            for (int c = 0; c < n; c++)
            {
                int pivot = c; for (int r = c + 1; r < n; r++) if (Math.Abs(m[r, c]) > Math.Abs(m[pivot, c])) pivot = r;
                if (Math.Abs(m[pivot, c]) < 1e-9) return null;
                for (int j = 0; j <= n; j++) (m[c, j], m[pivot, j]) = (m[pivot, j], m[c, j]);
                for (int r = 0; r < n; r++)
                {
                    if (r == c) continue; double f = m[r, c] / m[c, c];
                    for (int j = c; j <= n; j++) m[r, j] -= f * m[c, j];
                }
            }
            var x = new double[n]; for (int i = 0; i < n; i++) x[i] = m[i, n] / m[i, i];
            return x;
        }

        static long Key(int x, int y, int z) => ((long)(x + (1 << 20)) << 42) | ((long)(y + (1 << 20)) << 21) | (long)(z + (1 << 20));

        /// <summary>Hash grid for nearest twin point queries.</summary>
        public sealed class SpatialIndex
        {
            readonly Dictionary<long, List<int>> cells = new Dictionary<long, List<int>>();
            readonly Cloud cloud; readonly float size;
            public SpatialIndex(Cloud points, float cell)
            {
                cloud = points; size = cell;
                for (int i = 0; i < points.Count; i++)
                {
                    var p = points.Points[i]; long key = Key(Mathf.FloorToInt(p.x / size), Mathf.FloorToInt(p.y / size), Mathf.FloorToInt(p.z / size));
                    if (!cells.TryGetValue(key, out var list)) cells[key] = list = new List<int>();
                    list.Add(i);
                }
            }
            public bool Nearest(Vector3 p, float radius, out Vector3 point, out Vector3 normal)
            {
                int reach = Mathf.CeilToInt(radius / size), cx = Mathf.FloorToInt(p.x / size), cy = Mathf.FloorToInt(p.y / size), cz = Mathf.FloorToInt(p.z / size);
                float best = radius * radius; int found = -1;
                for (int x = -reach; x <= reach; x++) for (int y = -reach; y <= reach; y++) for (int z = -reach; z <= reach; z++)
                {
                    if (!cells.TryGetValue(Key(cx + x, cy + y, cz + z), out var list)) continue;
                    foreach (int i in list) { float d = (cloud.Points[i] - p).sqrMagnitude; if (d < best) { best = d; found = i; } }
                }
                point = found >= 0 ? cloud.Points[found] : default; normal = found >= 0 ? cloud.Normals[found] : default;
                return found >= 0;
            }
        }

        /// <summary>Floor-plan of twin walls (occupied 1, neighbour 0.5) for placing the scene's wall cells.</summary>
        sealed class TwinGrid
        {
            readonly float[,] score; readonly float x0, z0; readonly int width, depth;
            /// <summary>Twin ceiling heights above the floor per grid cell (null where the twin has no ceiling).</summary>
            readonly List<float>[,] ceilings;
            public TwinGrid(Cloud twin, float floor)
            {
                float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
                for (int i = 0; i < twin.Count; i++)
                    if (Wall(twin, i, floor))
                    { var p = twin.Points[i]; minX = Math.Min(minX, p.x); minZ = Math.Min(minZ, p.z); maxX = Math.Max(maxX, p.x); maxZ = Math.Max(maxZ, p.z); }
                x0 = minX - 1; z0 = minZ - 1;
                width = Math.Max(1, Mathf.CeilToInt((maxX - x0 + 1) / GridCell) + 1); depth = Math.Max(1, Mathf.CeilToInt((maxZ - z0 + 1) / GridCell) + 1);
                var occupied = new bool[width, depth];
                for (int i = 0; i < twin.Count; i++)
                    if (Wall(twin, i, floor))
                        occupied[(int)((twin.Points[i].x - x0) / GridCell), (int)((twin.Points[i].z - z0) / GridCell)] = true;
                // Ceiling heights count from each cell's own floor (the lowest horizontal surface within 1.5 m of the datum),
                // since a room's floor can lie off the space's datum; the scan's ceiling counts from the scanned floor.
                var cellFloor = new float[width, depth];
                for (int x = 0; x < width; x++) for (int z = 0; z < depth; z++) cellFloor[x, z] = float.NaN;
                for (int i = 0; i < twin.Count; i++)
                {
                    var p = twin.Points[i]; if (Mathf.Abs(twin.Normals[i].y) <= .9f || Mathf.Abs(p.y - floor) > 1.5f) continue;
                    int cx = (int)((p.x - x0) / GridCell), cz = (int)((p.z - z0) / GridCell);
                    if (cx < 0 || cz < 0 || cx >= width || cz >= depth) continue;
                    if (float.IsNaN(cellFloor[cx, cz]) || p.y < cellFloor[cx, cz]) cellFloor[cx, cz] = p.y;
                }
                ceilings = new List<float>[width, depth];
                for (int i = 0; i < twin.Count; i++)
                {
                    var p = twin.Points[i]; if (!Ceiling(p, twin.Normals[i], floor)) continue;
                    int cx = (int)((p.x - x0) / GridCell), cz = (int)((p.z - z0) / GridCell);
                    if (cx < 0 || cz < 0 || cx >= width || cz >= depth) continue;
                    var list = ceilings[cx, cz] ??= new List<float>(); float h = p.y - (float.IsNaN(cellFloor[cx, cz]) ? floor : cellFloor[cx, cz]);
                    bool known = false; foreach (float k in list) if (Mathf.Abs(k - h) < .05f) { known = true; break; }
                    if (!known) list.Add(h);
                }
                score = new float[width, depth];
                for (int x = 0; x < width; x++) for (int z = 0; z < depth; z++)
                {
                    if (occupied[x, z]) { score[x, z] = 1; continue; }
                    for (int dx = -1; dx <= 1 && score[x, z] == 0; dx++) for (int dz = -1; dz <= 1; dz++)
                    { int u = x + dx, v = z + dz; if (u >= 0 && v >= 0 && u < width && v < depth && occupied[u, v]) { score[x, z] = .5f; break; } }
                }
            }

            /// <summary>Best non-overlapping placements (1 m suppression) of the rotated scene wall cells.</summary>
            public List<(float yaw, Vector3 t, float score)> Search(Cloud scene, float sceneFloor, float yaw, float dy, int keep)
            {
                var cells = new HashSet<(int, int)>(); int minI = int.MaxValue, minJ = int.MaxValue;
                for (int i = 0; i < scene.Count; i++)
                {
                    if (!Wall(scene, i, sceneFloor)) continue;
                    var p = Rotate(scene.Points[i], yaw);
                    var c = (Mathf.FloorToInt(p.x / GridCell), Mathf.FloorToInt(p.z / GridCell));
                    cells.Add(c); minI = Math.Min(minI, c.Item1); minJ = Math.Min(minJ, c.Item2);
                }
                var found = new List<(float yaw, Vector3 t, float score)>();
                if (cells.Count < 20) return found;
                var offsets = new List<(int, int)>(); int spanI = 0, spanJ = 0;
                foreach (var (i, j) in cells) { offsets.Add((i - minI, j - minJ)); spanI = Math.Max(spanI, i - minI); spanJ = Math.Max(spanJ, j - minJ); }
                // Scanned ceiling: the lowest ceiling height above the scene floor per cell, at most MaxCeilingCells of them.
                var lowest = new Dictionary<(int, int), float>();
                for (int i = 0; i < scene.Count; i++)
                {
                    if (!Ceiling(scene.Points[i], scene.Normals[i], sceneFloor)) continue;
                    var p = Rotate(scene.Points[i], yaw); var c = (Mathf.FloorToInt(p.x / GridCell), Mathf.FloorToInt(p.z / GridCell));
                    float h = scene.Points[i].y - sceneFloor;
                    if (!lowest.TryGetValue(c, out float known) || h < known) lowest[c] = h;
                }
                var roof = new List<(int i, int j, float h)>(); int every = Math.Max(1, lowest.Count / MaxCeilingCells), seen = 0;
                foreach (var cell in lowest) if (seen++ % every == 0) roof.Add((cell.Key.Item1 - minI, cell.Key.Item2 - minJ, cell.Value));
                int lowU = -spanI / 2, highU = width - spanI / 2, lowV = -spanJ / 2, highV = depth - spanJ / 2;
                var map = new float[highU - lowU + 1, highV - lowV + 1];
                for (int u = lowU; u <= highU; u++) for (int v = lowV; v <= highV; v++)
                {
                    float sum = 0;
                    foreach (var (i, j) in offsets) { int x = u + i, z = v + j; if (x >= 0 && z >= 0 && x < width && z < depth) sum += score[x, z]; }
                    float placement = sum / offsets.Count;
                    if (roof.Count >= 20)
                    {
                        // Same scaling as Score: ceiling at the twin's height raises a placement, another height lowers it.
                        int covered = 0, hits = 0;
                        foreach (var (i, j, h) in roof)
                        {
                            int x = u + i, z = v + j; if (x < 0 || z < 0 || x >= width || z >= depth) continue;
                            var list = ceilings[x, z]; if (list == null) continue;
                            covered++; foreach (float k in list) if (Mathf.Abs(k - h) < .25f) { hits++; break; }
                        }
                        placement *= covered >= 10 ? .5f + .5f * hits / covered : .75f;
                    }
                    map[u - lowU, v - lowV] = placement;
                }
                int suppress = Mathf.CeilToInt(1 / GridCell);
                for (int k = 0; k < keep; k++)
                {
                    float best = 0; int bu = 0, bv = 0;
                    for (int u = 0; u < map.GetLength(0); u++) for (int v = 0; v < map.GetLength(1); v++) if (map[u, v] > best) { best = map[u, v]; bu = u; bv = v; }
                    if (best <= 0) break;
                    // Scene cell (minI + i) lands on twin cell (u + i): translation = x0 + u·cell − minI·cell.
                    float tx = x0 + (bu + lowU) * GridCell - minI * GridCell, tz = z0 + (bv + lowV) * GridCell - minJ * GridCell;
                    found.Add((yaw, new Vector3(tx, dy, tz), best));
                    for (int u = Math.Max(0, bu - suppress); u <= Math.Min(map.GetLength(0) - 1, bu + suppress); u++)
                        for (int v = Math.Max(0, bv - suppress); v <= Math.Min(map.GetLength(1) - 1, bv + suppress); v++) map[u, v] = 0;
                }
                return found;
            }
        }
    }
}

using UnityEngine;

namespace TwinInspector
{
    /// <summary>Only alignment transform. Persisted coordinates stay Z-up in metres.</summary>
    [DefaultExecutionOrder(2000)]
    public sealed class TwinRoot : MonoBehaviour
    {
        Vector3 origin;
        public Vector3 Origin => origin;
        void LateUpdate() => Shader.SetGlobalMatrix("_WorldToTwin",WorldToTwinMatrix);
        public void Initialize(float[] originWorld) => origin = Vector(originWorld);
        public static Vector3 Vector(float[] p) => new Vector3(p[0], p[1], p[2]);
        public static float[] Array(Vector3 p) => new[] { p.x, p.y, p.z };
        public static Vector3 SwapYZ(Vector3 p) => new Vector3(p.x, p.z, p.y);
        public Vector3 ToLocal(Vector3 twin) => SwapYZ(twin - origin);
        public Vector3 TwinToWorld(Vector3 twin) => transform.TransformPoint(ToLocal(twin));
        public Vector3 WorldToTwin(Vector3 world) => SwapYZ(transform.InverseTransformPoint(world)) + origin;
        public Matrix4x4 WorldToTwinMatrix
        {
            get
            {
                var swap=Matrix4x4.zero; swap.m00=swap.m12=swap.m21=swap.m33=1;
                return Matrix4x4.Translate(origin)*swap*transform.worldToLocalMatrix;
            }
        }
        /// <summary>World height of the lowest upward twin surface 0.4 to 2.6 m below <paramref name="head"/>; lowest so that a
        /// desk the viewer leans over is not taken for the floor. NaN when there is none. The floor grid and Floor snap use it,
        /// since a room's floor can lie off the space's datum (HG E3: the hall is 0.42 m below the corridor).</summary>
        public static float FloorBelow(Vector3 head)
        {
            // One raycast returns only the nearest hit per collider, and a tile's collider holds both desk and floor: step on
            // below each hit to find the lower surfaces.
            float lowest=float.NaN, top=head.y-.4f, bottom=head.y-2.6f; var origin=new Vector3(head.x,top,head.z);
            for(int step=0;step<8 && origin.y>bottom;step++)
            {
                if(!Physics.Raycast(origin,Vector3.down,out var hit,origin.y-bottom,InputRouter.BuildingMask,QueryTriggerInteraction.Ignore)) break;
                if(hit.normal.y>=.9f) lowest=hit.point.y;
                origin=hit.point+Vector3.down*.02f;
            }
            return lowest;
        }
        public Vector3 NormalToWorld(Vector3 twin) => transform.TransformDirection(SwapYZ(twin)).normalized;
        public Vector3 NormalToTwin(Vector3 world) => SwapYZ(transform.InverseTransformDirection(world)).normalized;
        public float[] RotationToTwin(Quaternion world)
        {
            var local = Quaternion.Inverse(transform.rotation) * world;
            return new[] { -local.x, -local.z, -local.y, local.w };
        }
        public Bounds LocalBounds(TwinManifest.Tile tile)
        {
            var lo = ToLocal(Vector(tile.min)); var hi = ToLocal(Vector(tile.max));
            return new Bounds((lo + hi) * .5f, hi - lo);
        }
    }
}

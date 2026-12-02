using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.ARFoundation;

namespace TwinInspector
{
    /// <summary>AR Foundation 6.6 mesh updates captured once in world coordinates.</summary>
    public sealed class SceneSurfaceSource : MonoBehaviour,ISceneSurfaceSource
    {
        readonly List<SurfaceChunk> chunks=new List<SurfaceChunk>();
        readonly Dictionary<string,SurfaceChunk> lookup=new Dictionary<string,SurfaceChunk>();
        readonly HashSet<string> reported=new HashSet<string>();
        ARMeshManager manager;
        int retries; float nextRetry;
        // Watchdog: right after a headset reboot the meshing subsystem was enabled but delivered nothing for minutes (device
        // test Dec 2, 0 chunks for the whole session). With no mesh 8 s after enabling, the manager is switched off and on.
        public const float EmptySeconds=8; public const int MaxRestarts=6;
        float emptySince=-1; int restarts; bool restarting;
        public int Restarts => restarts;
        public bool Empty => chunks.Count==0;
        public IReadOnlyList<SurfaceChunk> Chunks => chunks;
        public bool Ready => manager && manager.enabled && chunks.Count>0;
        public event Action<SurfaceChunk> ChunkChanged,ChunkRemoved;
        public void Initialize(ARMeshManager meshManager) {manager=meshManager;manager.normals=true;manager.meshInfosChanged.AddListener(OnMeshes);}
        void OnMeshes(ARMeshInfosChangedEventArgs args)
        {
            foreach(var info in args.removed) if(lookup.TryGetValue(info.id.ToString(),out var chunk)) {lookup.Remove(chunk.Id);chunks.Remove(chunk);ChunkRemoved?.Invoke(chunk);}
            foreach(var info in args.added) Capture(info);
            foreach(var info in args.updated) Capture(info);
        }
        void Capture(MeshUpdateInfo info)
        {
            string id=info.id.ToString(); if(!info.meshFilter) return;
            try {if(lookup.TryGetValue(id,out var chunk)) chunk.Capture(info.meshFilter);else {chunk=new SurfaceChunk(id,info.meshFilter);lookup.Add(id,chunk);chunks.Add(chunk);}ChunkChanged?.Invoke(chunk);}
            catch(Exception e) {if(reported.Add(id)) DevLog.Write("Scene capture unavailable: "+e.Message);}
        }
        // ARMeshManager disables itself when no mesh subsystem exists yet; the Android XR one can appear after the session starts.
        void Update()
        {
            if(manager && restarting) {restarting=false; manager.enabled=true; emptySince=Time.unscaledTime; DevLog.Write($"Scene meshing restart {restarts}: enabled={manager.enabled} subsystem={(manager.subsystem!=null)} running={(manager.subsystem!=null&&manager.subsystem.running)}"); return;}
            if(manager && manager.enabled && chunks.Count==0)
            {
                if(emptySince<0) emptySince=Time.unscaledTime;
                else if(Time.unscaledTime-emptySince>EmptySeconds && restarts<MaxRestarts) {restarts++; restarting=true; manager.enabled=false;}
                return;
            }
            if(chunks.Count>0) emptySince=-1;
            if(!manager || manager.enabled || retries>=10 || Time.unscaledTime<nextRetry) return;
            retries++; nextRetry=Time.unscaledTime+2; manager.enabled=true;
            DevLog.Write("Scene meshing retry "+retries+": enabled="+manager.enabled+" subsystem="+(manager.subsystem!=null));
        }
        void OnDestroy() {if(manager) manager.meshInfosChanged.RemoveListener(OnMeshes);}
    }
}

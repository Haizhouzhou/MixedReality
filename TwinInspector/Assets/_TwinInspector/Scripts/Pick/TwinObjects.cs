using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace TwinInspector
{
    /// <summary>Offline object labels of a twin: SAM 2.1 over many workstation renders (tools/segment_twin_sam.py merge),
    /// carried to each tile's LOD2 mesh (… ship) as tiles/&lt;id&gt;/objects_lod2.bin next to lod2.glb. One object id per
    /// LOD2 triangle in glb order, -1 for none; ids are shared across tiles. Absent for twins that were not segmented.</summary>
    public sealed class TwinObjects
    {
        public const string FileName="objects_lod2.bin";
        readonly Dictionary<string,int[]> cache=new Dictionary<string,int[]>(); // key: data root + tile; null value = no labels
        public int Loaded {get;private set;}

        /// <summary>Labels of a tile's LOD2 triangles, or null (no file, wrong format, or a triangle count that no longer
        /// matches the tile, i.e. labels left over from an earlier export).</summary>
        public async Task<int[]> LabelsAsync(string dataRoot,TwinManifest.Tile tile,CancellationToken token)
        {
            var key=dataRoot+"|"+tile.id;
            if(cache.TryGetValue(key,out var known))return known;
            int[] labels=null;
            if(tile.files!=null&&tile.files.TryGetValue("2",out var glb))
            {
                int slash=glb.Replace('\\','/').LastIndexOf('/');
                var relative=(slash<0?"":glb.Substring(0,slash+1))+FileName;
                labels=Parse(await TwinPaths.ReadBytesOrNullAsync(dataRoot,relative,token),tile.Count(2),out var problem);
                if(problem!=null)DevLog.Write($"Offline objects {tile.id}: {problem}");
            }
            cache[key]=labels;if(labels!=null)Loaded++;
            return labels;
        }

        /// <summary>"TWOB", u32 version 1, u32 triangle count, then i32 per triangle (little endian).</summary>
        public static int[] Parse(byte[] data,int expectedTriangles,out string problem)
        {
            problem=null;
            if(data==null)return null;
            if(data.Length<12||data[0]!='T'||data[1]!='W'||data[2]!='O'||data[3]!='B'||BitConverter.ToUInt32(data,4)!=1){problem="unknown format";return null;}
            int count=(int)BitConverter.ToUInt32(data,8);
            if(data.Length!=12+count*4){problem="truncated";return null;}
            if(count!=expectedTriangles){problem=$"{count} labels for {expectedTriangles} LOD2 triangles (stale, rerun ship)";return null;}
            var labels=new int[count];Buffer.BlockCopy(data,12,labels,0,count*4);
            return labels;
        }
    }
}

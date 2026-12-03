using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Unity.InferenceEngine;
using UnityEngine;

namespace TwinInspector
{
    /// <summary>Lazily owns two external-model workers. Encoder scheduling yields at the configured frame budget.</summary>
    public sealed class SamRunner : IDisposable
    {
        Worker encoder,decoder;readonly SamModels models;readonly string directory;
        public double EncoderMs {get;private set;}
        public double MaxScheduleMs {get;private set;}
        public double DecoderScheduleMs {get;private set;}
        /// <summary>Encoder layers scheduled in one frame at most; with the CPU budget, this bounds each frame's GPU work.</summary>
        public int LayersPerFrame=8;
        public int EncoderLayers {get;private set;}
        public int EncoderFrames {get;private set;}
        public double LoadMs {get;private set;}
        /// <summary>Which of the decoder's masks was used (0 for a single-mask decoder) and the scores it chose from.</summary>
        public int LastChoice {get;private set;}
        public float[] LastScores {get;private set;}
        public const float MinScore=.8f, MaxAreaFraction=.35f;
        /// <summary>A four-mask decoder returns the single-output mask (0) and three nested levels (1 part, 2, 3 whole). The
        /// best-scored level is often only a part (one seat segment of the CAB Cray in the export check, score 0.98, against
        /// 0.87 for the whole machine), so take the largest level that SAM still scores well and that is not the background
        /// (over 35 % of the image).</summary>
        /// <summary>Reality mode: the scene mesh render has no texture, so the large levels run into the floor or the bed
        /// the object stands on (device test Dec 1: the whole floor and bed, about 40 % of the image). There the smallest
        /// well-scored level that is not a speck is the object.</summary>
        public bool PreferSmallest;
        /// <summary>Prompt points (1024 px, top-left origin) the chosen mask must contain: the smallest well-scored level
        /// holding at least 80 % of them. Used when another view re-finds an object from several of its known points.</summary>
        public Vector2[] MustCover;
        public static int ChooseCoveringMask(float[] all,int[] areas,float[] scores,Vector2[] points)
        {
            if(areas.Length<4||points==null||points.Length==0)return ChooseMask(areas,scores);
            int choice=-1;
            for(int i=1;i<4;i++)
            {
                if(scores[i]<MinScore||areas[i]>MaxAreaFraction*256*256)continue;
                int inside=0;foreach(var p in points){int x=Mathf.Clamp((int)(p.x/4),0,255),y=Mathf.Clamp((int)(p.y/4),0,255);if(all[i*256*256+y*256+x]>0)inside++;}
                if(inside>=.8f*points.Length&&(choice<0||areas[i]<areas[choice]))choice=i;
            }
            return choice<0?ChooseMask(areas,scores):choice;
        }
        public const float MinAreaFraction=.002f, SmallestMaxAreaFraction=.2f;
        public static int ChooseSmallestMask(int[] areas,float[] scores)
        {
            if(areas.Length<4)return 0;
            int choice=-1;
            for(int i=1;i<4;i++)if(scores[i]>=MinScore&&areas[i]>=MinAreaFraction*256*256&&areas[i]<=SmallestMaxAreaFraction*256*256&&(choice<0||areas[i]<areas[choice]))choice=i;
            if(choice>=0)return choice;
            for(int i=1;i<4;i++)if(areas[i]>=MinAreaFraction*256*256&&(choice<0||areas[i]<areas[choice]))choice=i;
            return choice<0?0:choice;
        }
        public static int ChooseMask(int[] areas,float[] scores)
        {
            if(areas.Length<4)return 0;
            int best=1;for(int i=2;i<4;i++)if(scores[i]>scores[best])best=i;
            int choice=best;
            for(int i=1;i<4;i++)if(scores[i]>=MinScore&&areas[i]<=MaxAreaFraction*256*256&&areas[i]>areas[choice])choice=i;
            return choice;
        }
        /// <summary>Creates both workers (a few hundred ms to seconds on the headset, on the main thread). Called when Select
        /// opens, so that stall does not land on the first pinch.</summary>
        public void Load()
        {
            if(encoder!=null)return;
            {
                var backend=SystemInfo.supportsComputeShaders?BackendType.GPUCompute:BackendType.CPU;
                var load=Stopwatch.StartNew();
                encoder=new Worker(ModelLoader.Load(Path.Combine(directory,models.encoder)),backend);
                decoder=new Worker(ModelLoader.Load(Path.Combine(directory,models.decoder)),backend);
                LoadMs=load.Elapsed.TotalMilliseconds;
                DevLog.Write(FormattableString.Invariant($"SAM backend={backend} load_ms={LoadMs:F0}"));
            }
        }
        public SamRunner(SamModels modelManifest,string modelDirectory){models=modelManifest;directory=modelDirectory;}
        public Task<float[]> RunAsync(Color32[] pixels,Vector2 prompt,float budget,CancellationToken token)
            => RunAsync(pixels,new[]{prompt.x,prompt.y,0f,0f},new[]{1f,-1f},budget,token);
        /// <summary>A positive point is label 1 (plus a padding point, label -1); a box is its two corners with labels 2 and 3.
        /// Coordinates are 1024 px with a top-left origin.</summary>
        public static (float[] coords,float[] labels) BoxPrompt(Rect box)=>(new[]{box.xMin,box.yMin,box.xMax,box.yMax},new[]{2f,3f});
        public async Task<float[]> RunAsync(Color32[] pixels,float[] promptCoords,float[] promptLabels,float budget,CancellationToken token)
        {
            if(promptCoords.Length!=promptLabels.Length*2)throw new ArgumentException("One x,y pair per label");
            Load();
            int plane=1024*1024;var data=new float[plane*3];var frame=Stopwatch.StartNew();
            for(int y=0;y<1024;y++)
            {
                for(int x=0;x<1024;x++)
                {
                    // GPU texture rows are bottom-up; SAM uses top-left pixel coordinates.
                    var color=pixels[(1023-y)*1024+x];int n=y*1024+x;
                    data[n]=(color.r-models.mean[0])/models.std[0];data[plane+n]=(color.g-models.mean[1])/models.std[1];data[2*plane+n]=(color.b-models.mean[2])/models.std[2];
                }
                if(frame.Elapsed.TotalMilliseconds>=budget){await Awaitable.NextFrameAsync(token);frame.Restart();}
            }
            using(var input=new Tensor<float>(new TensorShape(1,3,1024,1024),data))
            {
                var total=Stopwatch.StartNew();var schedule=encoder.ScheduleIterable(input);frame.Restart();MaxScheduleMs=0;EncoderLayers=0;EncoderFrames=1;int inFrame=0;
                try
                {
                    // The CPU budget alone let one frame queue nearly every layer (scheduling a layer takes microseconds), and the
                    // GPU then ran the whole encoder in that frame: 0.6-1.4 s frames with the pointer frozen (device log, Dec 3).
                    // A layer cap per frame spreads the GPU work as well.
                    while(schedule.MoveNext())
                    {
                        token.ThrowIfCancellationRequested();EncoderLayers++;inFrame++;
                        if(frame.Elapsed.TotalMilliseconds>=budget||inFrame>=LayersPerFrame){MaxScheduleMs=Math.Max(MaxScheduleMs,frame.Elapsed.TotalMilliseconds);await Awaitable.NextFrameAsync(token);frame.Restart();inFrame=0;EncoderFrames++;}
                    }
                    MaxScheduleMs=Math.Max(MaxScheduleMs,frame.Elapsed.TotalMilliseconds);
                }
                finally{(schedule as IDisposable)?.Dispose();}
                var embedding=encoder.PeekOutput() as Tensor<float>;
                embedding.ReadbackRequest();
                while(!embedding.IsReadbackRequestDone())await Awaitable.NextFrameAsync(token);
                // Keep encoder output on the GPU; decoder consumes that same tensor.
                using(var coords=new Tensor<float>(new TensorShape(1,promptLabels.Length,2),promptCoords))
                using(var labels=new Tensor<float>(new TensorShape(1,promptLabels.Length),promptLabels))
                using(var mask=new Tensor<float>(new TensorShape(1,1,256,256)))
                using(var hasMask=new Tensor<float>(new TensorShape(1),new[]{0f}))
                using(var original=new Tensor<float>(new TensorShape(2),new[]{1024f,1024f}))
                {
                    EncoderMs=total.Elapsed.TotalMilliseconds;token.ThrowIfCancellationRequested();
                    decoder.SetInput("image_embeddings",embedding);decoder.SetInput("point_coords",coords);decoder.SetInput("point_labels",labels);decoder.SetInput("mask_input",mask);decoder.SetInput("has_mask_input",hasMask);
                    if(!models.low_res_only)decoder.SetInput("orig_im_size",original);
                    frame.Restart();decoder.Schedule();DecoderScheduleMs=frame.Elapsed.TotalMilliseconds;
                    var output=decoder.PeekOutput("low_res_masks") as Tensor<float>;
                    var iou=decoder.PeekOutput("iou_predictions") as Tensor<float>;
                    using(var cpu=await output.ReadbackAndCloneAsync())
                    using(var scoreCpu=await iou.ReadbackAndCloneAsync())
                    {
                        token.ThrowIfCancellationRequested();
                        var all=cpu.DownloadToArray();int count=all.Length/(256*256);LastScores=scoreCpu.DownloadToArray();
                        if(count<=1){LastChoice=0;return all;}
                        var areas=new int[count];for(int m=0;m<count;m++)for(int p=0;p<256*256;p++)if(all[m*256*256+p]>0)areas[m]++;
                        LastChoice=MustCover!=null?ChooseCoveringMask(all,areas,LastScores,MustCover):PreferSmallest?ChooseSmallestMask(areas,LastScores):ChooseMask(areas,LastScores);
                        var chosen=new float[256*256];Array.Copy(all,LastChoice*256*256,chosen,0,chosen.Length);return chosen;
                    }
                }
            }
        }
        public void Dispose(){encoder?.Dispose();decoder?.Dispose();encoder=null;decoder=null;}
    }
}

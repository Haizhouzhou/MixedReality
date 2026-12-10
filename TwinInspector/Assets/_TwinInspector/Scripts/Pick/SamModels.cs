using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Scripting;

namespace TwinInspector
{
    /// <summary>Model contract (models.json), including hashes and the single source of preprocessing constants. The models are
    /// packaged in the APK (StreamingAssets/sam, see <see cref="TwinPaths.BundledModelsRoot"/>).</summary>
    [Serializable,Preserve] public sealed class SamModels
    {
        public int input_size=1024;
        public float[] mean, std;
        public string encoder,decoder,encoder_sha256,decoder_sha256,revision;
        public bool low_res_only;

        static Task<SamModels> loading;
        /// <summary>The verified models, loaded once per run (a failed load is tried again on the next call). On Android the
        /// APK's copy is installed into app storage first when the installed manifest differs from the packaged one or the
        /// installed files fail their hash check, so a new APK brings its models along and nothing has to be pushed.</summary>
        public static Task<SamModels> LoadAsync()
        {
            if(loading==null||loading.IsFaulted||loading.IsCanceled)loading=LoadOnceAsync();
            return loading;
        }
        static async Task<SamModels> LoadOnceAsync()
        {
            string directory=TwinPaths.ModelsRoot;
            if(Application.isEditor)return await VerifyAsync(directory);
            string packaged=await TwinPaths.ReadTextAsync(TwinPaths.BundledModelsRoot,"models.json",CancellationToken.None);
            string manifest=Path.Combine(directory,"models.json");
            if(File.Exists(manifest)&&File.ReadAllText(manifest)==packaged)
            {
                try{return await VerifyAsync(directory);}
                catch(InvalidDataException error){DevLog.Write("SAM models in app storage failed their check, installing them again: "+error.Message);}
            }
            var clock=System.Diagnostics.Stopwatch.StartNew();
            var data=JsonConvert.DeserializeObject<SamModels>(packaged,JsonStore.Format)??throw new InvalidDataException("Invalid SAM model manifest");
            Directory.CreateDirectory(directory);
            if(File.Exists(manifest))File.Delete(manifest); // written last: a half-finished install is never taken for a complete one
            foreach(var file in new[]{data.encoder,data.decoder})
            {
                CheckName(file);
                await TwinPaths.CopyToFileAsync(TwinPaths.BundledModelsRoot,file,Path.Combine(directory,file),CancellationToken.None);
            }
            File.WriteAllText(manifest,packaged);
            var models=await VerifyAsync(directory);
            DevLog.Write($"SAM models installed from the APK ({data.revision}) in {clock.ElapsedMilliseconds} ms");
            return models;
        }
        public static async Task<SamModels> VerifyAsync(string directory)
        {
            return await Task.Run(()=>
            {
                var data=JsonStore.Read<SamModels>(Path.Combine(directory,"models.json"));
                if(data==null||data.input_size!=1024||data.mean?.Length!=3||data.std?.Length!=3)throw new InvalidDataException("Invalid SAM model manifest");
                for(int i=0;i<3;i++)if(data.std[i]<=0||float.IsNaN(data.mean[i])||float.IsNaN(data.std[i]))throw new InvalidDataException("Invalid normalization");
                Verify(directory,data.encoder,data.encoder_sha256);Verify(directory,data.decoder,data.decoder_sha256);return data;
            });
        }
        static void CheckName(string file)
        {
            if(string.IsNullOrEmpty(file)||Path.GetFileName(file)!=file||!file.EndsWith(".sentis",StringComparison.Ordinal))throw new InvalidDataException("Unsafe model path");
        }
        static void Verify(string directory,string file,string hash)
        {
            CheckName(file);
            if(!string.Equals(Hash(Path.Combine(directory,file)),hash,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("SAM model hash mismatch: "+file);
        }
        public static string Hash(string file)
        {
            using(var stream=File.OpenRead(file))using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
        }
    }
}

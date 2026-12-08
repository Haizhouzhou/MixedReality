using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Unity.InferenceEngine;

namespace TwinInspector.Editor
{
    /// <summary>Serializes imported ONNX assets to the packaged models folder (StreamingAssets/sam), with their hashes in
    /// models.json. The APK carries them; the app installs them into its storage on first start (SamModels.LoadAsync).</summary>
    public static class SamModelSerializer
    {
        [MenuItem("TwinInspector/Serialize SAM models")]
        public static void Serialize()
        {
            string root=Path.GetFullPath(Path.Combine(Application.dataPath,"../.."));
            string output=TwinPaths.BundledModelsRoot;Directory.CreateDirectory(output);
            var manifest=JsonUtility.FromJson<SamModels>(File.ReadAllText(Path.Combine(root,"work/sam/onnx-manifest.json")));
            foreach(var name in new[]{"mobile_sam_encoder","mobile_sam_decoder"})
            {
                var asset=AssetDatabase.LoadAssetAtPath<ModelAsset>("Assets/_TwinInspector/ModelsImport/"+name+".onnx");
                if(!asset)throw new InvalidOperationException("Missing imported model: "+name);
                string path=Path.Combine(output,name+".sentis");ModelWriter.Save(path,ModelLoader.Load(asset));
                if(new FileInfo(path).Length>=50000000)throw new InvalidDataException("Model exceeds 50 MB: "+path);
                var check=ModelLoader.Load(path);if(check.layers.Count==0)throw new InvalidDataException("Empty model: "+name);
            }
            manifest.encoder="mobile_sam_encoder.sentis";manifest.decoder="mobile_sam_decoder.sentis";
            manifest.encoder_sha256=SamModels.Hash(Path.Combine(output,manifest.encoder));manifest.decoder_sha256=SamModels.Hash(Path.Combine(output,manifest.decoder));
            manifest.low_res_only=File.Exists(Path.Combine(root,"work/sam/low-res-only.flag"));
            // Written directly: JsonStore would keep a .bak beside it, and everything in this folder goes into the APK.
            File.WriteAllText(Path.Combine(output,"models.json"),Newtonsoft.Json.JsonConvert.SerializeObject(manifest,JsonStore.Format));
            File.WriteAllText("docs/evidence/sam-serialize-v13.txt",JsonUtility.ToJson(manifest,true)+"\nBoth serialized models loaded successfully.\n");
            AssetDatabase.Refresh();
        }
    }
}

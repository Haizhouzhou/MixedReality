// Play mode, after auto compare loaded the twin: writes its cells to work/scans/cache/<space>.twincells for ScanReplayHarness.
var app=TwinInspector.AppBootstrap.Instance;
if(!UnityEditor.EditorApplication.isPlaying||!app||!app.Ready||!app.Compare) return "not ready";
if(!app.Compare.TwinReady) return "twin loading: "+app.Compare.Coverage.TwinCells+" cells so far";
var path=System.IO.Path.GetFullPath(System.IO.Path.Combine(UnityEngine.Application.dataPath,"../../work/scans/cache/"+app.Space.id+"-lod"+app.Config.CompareTwinLod+".twincells"));
TwinInspector.Editor.ScanReplayHarness.SaveTwin(app.Compare.Coverage,path);
return path+" cells="+app.Compare.Coverage.TwinCells+" datum="+app.Compare.Coverage.P.DatumZ;

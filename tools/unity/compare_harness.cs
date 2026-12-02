// Runs a scan recording through auto compare offline (ScanReplayHarness) and writes a top view next to it.
// Edit the recording, parameters and twin edits below; see the harness for what the image shows.
var root="/Users/harrywu/Developer/MixedReality/work/scans/";
var o=new TwinInspector.Editor.ScanReplayHarness.Options{ImagePath=root+"screenshots/changes-top.png",JsonPath=root+"screenshots/changes.json"};
return TwinInspector.Editor.ScanReplayHarness.Run(root+"CAB_G_HD-20260612-074814.tirec",root+"cache/CAB_G_HD-lod0.twincells",o);

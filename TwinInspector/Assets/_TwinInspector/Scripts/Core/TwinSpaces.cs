using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace TwinInspector
{
    /// <summary>One inspectable building space. Its id names every copy of its data: StreamingAssets/twins/id (when packaged),
    /// files/twin/id on the headset, work/twin/id on the workstation, and its annotation/alignment/dismissal files.</summary>
    [Serializable] public sealed class TwinSpace
    {
        public string id, name, building, scan;
        /// <summary>A LOD2 copy ships in the APK; other spaces need their data transferred to the headset.</summary>
        public bool packaged;
        /// <summary>With <see cref="packaged"/>: every level ships in the APK, not only LOD2 (the demo-day foyers, so one APK is
        /// all a headset needs). Data transferred to files/twin still takes precedence (<see cref="TwinPaths.Resolve"/>).</summary>
        public bool full_packaged;
        /// <summary>Wall height for Auto align in this space (<see cref="AutoAligner.WallTopChoices"/>), until the operator chooses
        /// another; 0 when spaces.json has none (then <see cref="DemoPreferences.WallTopMin"/> picks). Foyer EO Nord is 2.3 m high,
        /// so its walls cannot reach the 2.4 m that keeps poster panels out in the taller foyers.</summary>
        public float wall_top_m;
        /// <summary>File key for annotations, alignment and dismissals; spaces never share it, even when cut from one scan.</summary>
        public string Storage => id;
        /// <summary>Skip on the space choice: no twin at all, Reality mode only (e.g. testing at home, Dec 1). Not in
        /// spaces.json; its annotations are kept under its own id.</summary>
        public static readonly TwinSpace None = new TwinSpace { id = "NoTwin", name = "No twin", building = "", scan = "none", packaged = false };
        public bool IsNone => id == None.id;
    }

    /// <summary>twins/spaces.json, the list offered before the twin loads.</summary>
    [Serializable] public sealed class SpaceCatalog
    {
        public string schema;
        public List<TwinSpace> spaces;

        public static async Task<SpaceCatalog> LoadAsync(CancellationToken token)
        {
            var catalog = JsonConvert.DeserializeObject<SpaceCatalog>(await TwinPaths.ReadTextAsync(TwinPaths.SpacesRoot, "spaces.json", token));
            catalog.Validate();
            return catalog;
        }

        public void Validate()
        {
            if (schema != "twin-spaces/1" || spaces == null || spaces.Count == 0) throw new InvalidDataException("Unsupported space catalog");
            var ids = new HashSet<string>();
            foreach (var space in spaces)
                if (space == null || !SafeFolder(space.id) || !ids.Add(space.id) || string.IsNullOrWhiteSpace(space.name) || string.IsNullOrWhiteSpace(space.scan))
                    throw new InvalidDataException("Invalid space: " + space?.id);
        }

        /// <summary>The configured default when usable, else the first usable space, else the first listed.</summary>
        public TwinSpace Default(string id, Func<TwinSpace, bool> usable = null)
        {
            var preferred = Find(id);
            if (usable == null) return preferred ?? spaces[0];
            return preferred != null && usable(preferred) ? preferred : spaces.Find(space => usable(space)) ?? spaces[0];
        }
        public TwinSpace Find(string id) => spaces.Find(space => space.id == id);

        static bool SafeFolder(string folder) => !string.IsNullOrWhiteSpace(folder) && folder.IndexOfAny(new[] { '/', '\\', ':' }) < 0 && folder != "." && folder != "..";
    }
}

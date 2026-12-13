using System.IO;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;

namespace TwinInspector.Tests
{
    public class SpacesTests
    {
        static SpaceCatalog Packaged() => JsonConvert.DeserializeObject<SpaceCatalog>(File.ReadAllText(Path.Combine(Application.streamingAssetsPath, "twins", "spaces.json")));

        [Test] public void PackagedSpacesHaveValidManifests()
        {
            var catalog = Packaged(); catalog.Validate();
            foreach (var space in catalog.spaces)
            {
                var root = Path.Combine(Application.streamingAssetsPath, "twins", space.id);
                Assert.That(Directory.Exists(root), Is.EqualTo(space.packaged), space.id + ": packaged folder is named by id");
                if (!space.packaged) continue;
                var manifest = JsonConvert.DeserializeObject<TwinManifest>(File.ReadAllText(Path.Combine(root, "manifest.json")));
                manifest.Validate(space.scan);
                // A LOD2 demo cut, or (full_packaged) a demo-day foyer with every level, as the pipeline wrote it.
                Assert.That(manifest.demo, Is.EqualTo(!space.full_packaged), space.id);
                foreach (var tile in manifest.tiles)
                {
                    FileAssert.Exists(Path.Combine(root, tile.files["2"]), space.id);
                    if (!space.full_packaged) { CollectionAssert.AreEquivalent(new[] { "2" }, tile.files.Keys, space.id); continue; }
                    foreach (var file in tile.files.Values) FileAssert.Exists(Path.Combine(root, file), space.id);
                }
            }
        }

        [Test] public void SkipOpensHgMainHallAndUnknownDefaultFallsBack()
        {
            var catalog = Packaged();
            Assert.That(catalog.Default(Resources.Load<Settings>("Settings").DefaultSpace).id, Is.EqualTo("HG_MainHall"));
            Assert.That(catalog.Default("missing").id, Is.EqualTo(catalog.spaces[0].id));
            Assert.That(catalog.Find("CAB_MainHall").scan, Is.EqualTo("navvis_2022-06-25_11.14.36"));
            Assert.That(catalog.Find("CAB_G").scan, Is.EqualTo(catalog.Find("CAB_MainHall").scan));
            Assert.That(catalog.Find("CAB_G").packaged, Is.False);
            Assert.That(catalog.Find("CAB_G_HD").scan, Is.EqualTo(catalog.Find("CAB_G").scan));
            Assert.That(catalog.Find("CAB_G_HD").packaged, Is.False);
        }

        [Test] public void SpacesKeepSeparateStorageEvenFromOneScan()
        {
            var catalog = Packaged();
            Assert.That(catalog.Find("HG_E3_Hall").scan, Is.EqualTo(catalog.Find("HG_MainHall").scan));
            CollectionAssert.AllItemsAreUnique(catalog.spaces.ConvertAll(space => space.Storage));
            foreach (var space in catalog.spaces) Assert.That(space.Storage, Is.EqualTo(space.id));
        }

        [Test] public void SkipMeansNoTwinWithItsOwnStorage()
        {
            var catalog = Packaged();
            Assert.That(TwinSpace.None.IsNone, Is.True);
            Assert.That(catalog.Find(TwinSpace.None.id), Is.Null, "not offered in the list");
            CollectionAssert.DoesNotContain(catalog.spaces.ConvertAll(space => space.Storage), TwinSpace.None.Storage);
        }

        [Test] public void DefaultSkipsSpacesWithoutData()
        {
            var catalog = Packaged();
            Assert.That(catalog.Default("CAB_G", space => space.packaged).id, Is.EqualTo(catalog.spaces.Find(space => space.packaged).id));
            Assert.That(catalog.Default("CAB_MainHall", space => space.packaged).id, Is.EqualTo("CAB_MainHall"));
        }

        [Test] public void CatalogRejectsUnsafeOrDuplicateEntries()
        {
            var catalog = Packaged(); catalog.spaces[1].id = "../outside";
            Assert.Throws<InvalidDataException>(catalog.Validate);
            catalog = Packaged(); catalog.spaces[1].id = catalog.spaces[0].id;
            Assert.Throws<InvalidDataException>(catalog.Validate);
            catalog = Packaged(); catalog.spaces[2].scan = " ";
            Assert.Throws<InvalidDataException>(catalog.Validate);
        }

        /// <summary>Demo day: the 2022 foyers (hall floor as datum, measured from the twin: 0.41 m and 0.38 m below the corridors) and
        /// our 2026 NavVis scans of Foyer EO Nord (the EO level of the stair scan, 2.3 m high) and Foyer E Nord ship in full
        /// detail, and the demo opens Foyer EO Nord. v1.15 shipped E Nord under the EO name; the ceiling check is in the tile report.</summary>
        [Test] public void DemoFoyersShipInFullDetail()
        {
            var catalog = Packaged();
            foreach (var (id, datum) in new[] { ("HG_EO_Nord_2026", 1.63f), ("HG_E_Nord_2026", -.85f), ("HG_E3_Hall", -.42f), ("HG_E7_Hall", -.38f) })
            {
                var space = catalog.Find(id);
                Assert.That(space.packaged && space.full_packaged, Is.True, id);
                var manifest = JsonConvert.DeserializeObject<TwinManifest>(File.ReadAllText(Path.Combine(Application.streamingAssetsPath, "twins", id, "manifest.json")));
                Assert.That(manifest.datum_z, Is.EqualTo(datum).Within(1e-4f), id);
                Assert.That(manifest.tiles.TrueForAll(tile => tile.files.ContainsKey("0") && tile.files.ContainsKey("1")), Is.True, id + ": every level");
            }
            Assert.That(catalog.Find("HG_EO_Nord_2026").scan, Is.EqualTo("navvis_2026-12-02_11.11.31"), "the stair scan holds the EO level");
            Assert.That(catalog.Find("HG_EO_Nord_2026").wall_top_m, Is.EqualTo(2.2f).Within(1e-4f), "walls reach 2.3 m at most");
            Assert.That(Resources.Load<Settings>("Settings").DemoSpace, Is.EqualTo("HG_EO_Nord_2026"), "the demo venue");
        }

        /// <summary>Foyer EO Nord aligns on its first launch without a headset scan: two floor marks measured on the scan ship
        /// beside its tiles (<see cref="LandmarkRestore.BuiltinFile"/>), far enough apart for the yaw and labelled for the operator.</summary>
        [Test] public void DemoVenueShipsItsFloorMarks()
        {
            var path = Path.Combine(Application.streamingAssetsPath, "twins", "HG_EO_Nord_2026", LandmarkRestore.BuiltinFile);
            FileAssert.Exists(path);
            var marks = JsonConvert.DeserializeObject<LandmarkDocument>(File.ReadAllText(path));
            Assert.That(marks.ValidFor("HG_EO_Nord_2026"), Is.True);
            Assert.That(new Vector2(marks.b_twin[0] - marks.a_twin[0], marks.b_twin[1] - marks.a_twin[1]).magnitude, Is.GreaterThanOrEqualTo(4f), "baseline");
            Assert.That(string.IsNullOrWhiteSpace(marks.a_label) || string.IsNullOrWhiteSpace(marks.b_label), Is.False, "labels");
            Assert.That(marks.a_twin[2], Is.EqualTo(1.63f).Within(.1f), "on the EO floor");
        }

        [Test] public void CabManifestCarriesItsFloorDatum()
        {
            var manifest = JsonConvert.DeserializeObject<TwinManifest>(File.ReadAllText(Path.Combine(Application.streamingAssetsPath, "twins", "CAB_MainHall", "manifest.json")));
            Assert.That(manifest.datum_z, Is.EqualTo(-4.8f).Within(1e-4f));
            var hg = JsonConvert.DeserializeObject<TwinManifest>(File.ReadAllText(Path.Combine(Application.streamingAssetsPath, "twins", "HG_MainHall", "manifest.json")));
            Assert.That(hg.datum_z, Is.EqualTo(0));
        }
    }
}

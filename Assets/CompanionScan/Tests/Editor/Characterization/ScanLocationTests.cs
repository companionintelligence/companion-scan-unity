using System.Collections.Generic;
using System.Reflection;
using CompanionScan.Export;
using CompanionScan.Mapping;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace CompanionScan.Tests.Editor
{
    /// <summary>
    /// The address and the map point belong to one scan (one capture session): the address is not
    /// saved on the device, the next scan starts without either, and a re-export of the same space
    /// does not carry an earlier scan's into the new file.
    /// </summary>
    public class ScanLocationTests
    {
        /// <summary>Where earlier builds kept one address for every scan.</summary>
        private const string LegacyAddressKey = "companionScan.locationAddress";

        private const string Address = "10 Example Street";

        private readonly List<GameObject> _created = new List<GameObject>();
        private bool _hadLegacyAddress;
        private string _legacyAddress;

        [SetUp]
        public void SetUp()
        {
            _hadLegacyAddress = PlayerPrefs.HasKey(LegacyAddressKey);
            _legacyAddress = PlayerPrefs.GetString(LegacyAddressKey, string.Empty);
            LocationMetadata.BeginScan();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var created in _created)
            {
                Object.DestroyImmediate(created);
            }

            _created.Clear();
            LocationMetadata.BeginScan();
            if (_hadLegacyAddress)
            {
                PlayerPrefs.SetString(LegacyAddressKey, _legacyAddress);
                PlayerPrefs.Save();
            }
        }

        [Test]
        public void ANewCaptureSession_StartsWithoutTheEarlierAddressAndMapPoint()
        {
            LocationMetadata.SaveAddress("  " + Address + "  ");
            LocationMetadata.SavePosition(new Vector2(1f, 2f));
            Assert.AreEqual(Address, LocationMetadata.Address);

            StartCaptureSession();

            Assert.AreEqual(string.Empty, LocationMetadata.Address);
            Assert.IsFalse(LocationMetadata.HasPosition);
        }

        [Test]
        public void TheAddress_IsNotSavedOnTheDevice()
        {
            LocationMetadata.SaveAddress(Address);

            Assert.IsFalse(PlayerPrefs.HasKey(LegacyAddressKey));
        }

        [Test]
        public void ANewScan_DeletesTheAddressAnEarlierBuildSaved()
        {
            PlayerPrefs.SetString(LegacyAddressKey, Address);

            LocationMetadata.BeginScan();

            Assert.IsFalse(PlayerPrefs.HasKey(LegacyAddressKey));
            Assert.AreEqual(string.Empty, LocationMetadata.Address);
        }

        [Test]
        public void ALaterScansReExportOfTheSameSpace_DoesNotCarryTheEarlierAddressOrMapPoint()
        {
            var exporter = NewExporter();
            LocationMetadata.SaveAddress(Address);
            LocationMetadata.SavePosition(new Vector2(1f, 2f));
            var earlier = BuildExtras(exporter);
            Assert.AreEqual(Address, (string)earlier["cv_mapping"]["location"]["address"]);

            StartCaptureSession();
            var merged = ExtrasMergeV1.Merge(earlier, BuildExtras(exporter));

            AssertNoLocation(merged);
        }

        [Test]
        public void AReExport_AfterTheAddressIsCleared_DropsIt()
        {
            var exporter = NewExporter();
            LocationMetadata.SaveAddress(Address);
            var earlier = BuildExtras(exporter);

            LocationMetadata.SaveAddress(string.Empty);
            var merged = ExtrasMergeV1.Merge(earlier, BuildExtras(exporter));

            AssertNoLocation(merged);
        }

        [Test]
        public void AReExport_StatesOnlyItsOwnScansLocation()
        {
            var exporter = NewExporter();
            LocationMetadata.SaveAddress(Address);
            var earlier = BuildExtras(exporter);

            StartCaptureSession();
            LocationMetadata.SavePosition(new Vector2(3f, 4f));
            var merged = ExtrasMergeV1.Merge(earlier, BuildExtras(exporter));

            foreach (var holder in new[] { merged, (JObject)merged["cv_mapping"] })
            {
                Assert.IsNull(holder["address"], holder.ToString());
                Assert.IsNull(holder["location"]["address"], holder.ToString());
                Assert.AreEqual(3f, (float)holder["location"]["position_xz"][0]);
            }
        }

        private SpatialMapExporter NewExporter()
        {
            var go = new GameObject("Exporter");
            _created.Add(go);
            return go.AddComponent<SpatialMapExporter>();
        }

        /// <summary>What starting the app does: a pipeline wakes with a new capture session.</summary>
        private void StartCaptureSession()
        {
            var go = new GameObject("Pipeline");
            _created.Add(go);
            var pipeline = go.AddComponent<SpatialCapturePipeline>();
            // Awake does not run in Edit mode. Left on, this would also build an AR camera rig on Android.
            var preferAr = typeof(SpatialCapturePipeline).GetField("preferArCameraOnQuest", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(preferAr, "SpatialCapturePipeline.preferArCameraOnQuest was renamed: update this test");
            preferAr.SetValue(pipeline, false);
            var awake = typeof(SpatialCapturePipeline).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(awake, "SpatialCapturePipeline.Awake was renamed or moved: update this test");
            awake.Invoke(pipeline, null);
        }

        private static JObject BuildExtras(SpatialMapExporter exporter)
        {
            var method = typeof(SpatialMapExporter).GetMethod("BuildExtras", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(method, "SpatialMapExporter.BuildExtras was renamed or moved: update this test");
            return (JObject)method.Invoke(exporter, new object[] { exporter.transform, null, null, "room-1" });
        }

        private static void AssertNoLocation(JObject extras)
        {
            foreach (var holder in new[] { extras, (JObject)extras["cv_mapping"] })
            {
                Assert.IsNull(holder["address"], holder.ToString());
                Assert.IsNull(holder["location"], holder.ToString());
            }
        }
    }
}

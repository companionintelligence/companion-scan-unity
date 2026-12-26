using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionScan.Mapping;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace CompanionScan.Tests.Editor
{
    /// <summary>
    /// Characterization tests: they record what <see cref="SnapshotFrameStore"/> does today. A test
    /// with "Currently" in its name records a result that looks doubtful, not a requirement. The
    /// PlayMode SnapshotFrameStoreTests has the one basic test (a frame and four corners are
    /// stored); these cover the rest.
    /// </summary>
    public class SnapshotFrameStoreCharacterizationTests
    {
        private readonly List<Object> _created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (var created in _created)
            {
                if (created != null)
                {
                    Object.DestroyImmediate(created);
                }
            }

            _created.Clear();
        }

        // ---- ids ----

        [Test]
        public void AddSnapshot_ReturnsTheIdOfTheStoredFrame_ThePrefixAndAFourDigitCounterFromOne()
        {
            var store = NewStore();

            var first = store.AddSnapshot(Capture(), 1f, null);
            var second = store.AddSnapshot(Capture(), 1f, null);
            var third = store.AddSnapshot(Capture(), 1f, null);

            CollectionAssert.AreEqual(new[] { "snap_0001", "snap_0002", "snap_0003" }, new[] { first, second, third });
            CollectionAssert.AreEqual(new[] { first, second, third }, store.Frames.Select(frame => frame.id).ToArray());
        }

        [Test]
        public void AddSnapshot_UsesThePrefixOfTheStore()
        {
            var store = NewStore(idPrefix: "scan");

            Assert.AreEqual("scan_0001", store.AddSnapshot(Capture(), 1f, null));
        }

        [Test]
        public void AddSnapshot_KeepsCountingAfterClearAndConsumeFrames_SoAnIdIsNeverUsedTwice()
        {
            var store = NewStore();

            Assert.AreEqual("snap_0001", store.AddSnapshot(Capture(), 1f, null));
            store.Clear();
            Assert.AreEqual("snap_0002", store.AddSnapshot(Capture(), 1f, null));
            store.ConsumeFrames();
            Assert.AreEqual("snap_0003", store.AddSnapshot(Capture(), 1f, null));
        }

        [Test]
        public void AddSnapshot_NumbersPastNineThousandNineHundredNinetyNineWithFiveDigitsAndDoesNotWrap()
        {
            var store = NewStore();
            SetField(store, "_counter", 9998);

            Assert.AreEqual("snap_9999", store.AddSnapshot(Capture(), 1f, null));
            Assert.AreEqual("snap_10000", store.AddSnapshot(Capture(), 1f, null));
        }

        // ---- what is stored ----

        [Test]
        public void AddSnapshot_StoresTheCapturesImagePoseIntrinsicsAndTime_AndTheDistanceAsGiven()
        {
            var store = NewStore();
            var capture = Capture(timestamp: 10.0);

            var id = store.AddSnapshot(capture, 2.5f, null);

            Assert.AreEqual(1, store.Frames.Count);
            var frame = store.Frames[0];
            Assert.AreEqual(id, frame.id);
            Assert.AreEqual(10.0, frame.timestamp);
            Assert.AreSame(capture.jpegBytes, frame.jpegBytes, "the bytes are not copied");
            Assert.AreEqual(640, frame.imageWidth);
            Assert.AreEqual(480, frame.imageHeight);
            Assert.AreEqual(capture.cameraPose.position, frame.cameraPosition);
            Assert.AreEqual(capture.cameraPose.rotation, frame.cameraRotation);
            Assert.AreEqual(2.5f, frame.frustumDistance);
            Assert.AreEqual(capture.cameraIntrinsics, frame.cameraIntrinsics);
        }

        [TestCase(0.0)]
        [TestCase(-3.0)]
        public void AddSnapshot_UsesTheCurrentTimeWhenTheCapturesTimeIsNotAboveZero(double captureTime)
        {
            var store = NewStore();

            var before = Time.timeAsDouble;
            store.AddSnapshot(Capture(timestamp: captureTime), 1f, null);
            var after = Time.timeAsDouble;

            Assert.That(store.Frames[0].timestamp, Is.InRange(before, after));
        }

        [Test]
        public void AddSnapshot_WithoutAnImage_StoresNothing_ReturnsNull_AndDoesNotUseUpAnId()
        {
            var store = NewStore();

            Assert.IsNull(store.AddSnapshot(null, 1f, null));
            Assert.IsNull(store.AddSnapshot(new CaptureFrame(), 1f, null), "no jpegBytes");
            Assert.IsNull(store.AddSnapshot(Capture(jpeg: new byte[0]), 1f, null), "empty jpegBytes");
            Assert.AreEqual(0, store.Frames.Count);

            Assert.AreEqual("snap_0001", store.AddSnapshot(Capture(), 1f, null));
        }

        // ---- frustum corners ----

        [Test]
        public void AddSnapshot_StoresTheFourCornersOfTheCamerasViewAtTheDistance_BottomLeftTopLeftTopRightBottomRight()
        {
            var camera = NewCamera(new Vector3(1f, 2f, 3f), Quaternion.identity, 90f, 2f);
            var store = NewStore();

            store.AddSnapshot(Capture(intrinsics: Matrix4x4.zero), 2f, camera);

            // 2 in front of the camera a 90 degree vertical field of view is 4 high, and aspect 2 makes it 8 wide.
            AssertCorners(new[] { new Vector3(-3f, 0f, 5f), new Vector3(-3f, 4f, 5f), new Vector3(5f, 4f, 5f), new Vector3(5f, 0f, 5f) },
                store.Frames[0].frustumCorners);
        }

        [Test]
        public void AddSnapshot_PlacesTheCornersOnAPlaneInFrontOfTheCamera_WhateverItsRotationAndFieldOfView()
        {
            var camera = NewCamera(new Vector3(-2f, 1f, 4f), Quaternion.Euler(20f, 130f, 0f), 60f, 1.5f);
            var store = NewStore();

            store.AddSnapshot(Capture(intrinsics: Matrix4x4.zero), 3f, camera);

            var transform = camera.transform;
            var centre = transform.position + transform.forward * 3f;
            var up = transform.up * (3f * Mathf.Tan(30f * Mathf.Deg2Rad));
            var right = transform.right * (3f * Mathf.Tan(30f * Mathf.Deg2Rad) * 1.5f);
            AssertCorners(new[] { centre - right - up, centre - right + up, centre + right + up, centre + right - up },
                store.Frames[0].frustumCorners);
        }

        // With intrinsics the corners are the capture's own view: its pose, its focal lengths and principal point and its image size.
        // They used to come from the scene camera passed in, so a capture taken elsewhere (a replayed one) got the wrong frustum.
        [Test]
        public void AddSnapshot_TakesTheCornersFromTheCapturesPoseAndIntrinsics_NotFromTheSceneCamera()
        {
            var camera = NewCamera(new Vector3(1f, 2f, 3f), Quaternion.identity, 90f, 2f);
            var store = NewStore();
            var elsewhere = new Pose(new Vector3(50f, 60f, 70f), Quaternion.Euler(0f, 180f, 0f));

            store.AddSnapshot(Capture(pose: elsewhere, intrinsics: Intrinsics(400f, 400f, 320f, 240f)), 2f, camera);

            // 2 in front of a 640 x 480 camera with a focal length of 400 pixels and a centred principal point the view is 3.2 wide and 2.4 high.
            Vector3 Corner(float x, float y) => elsewhere.position + elsewhere.rotation * new Vector3(x, y, 2f);
            AssertCorners(new[] { Corner(-1.6f, -1.2f), Corner(-1.6f, 1.2f), Corner(1.6f, 1.2f), Corner(1.6f, -1.2f) },
                store.Frames[0].frustumCorners);
            Assert.AreEqual(elsewhere.position, store.Frames[0].cameraPosition);
        }

        [Test]
        public void AddSnapshot_WithIntrinsics_NeedsNoSceneCamera()
        {
            var store = NewStore();

            store.AddSnapshot(Capture(), 2f, null);

            Assert.AreEqual(4, store.Frames[0].frustumCorners.Length);
        }

        [Test]
        public void AddSnapshot_HonoursAPrincipalPointThatIsNotInTheMiddle()
        {
            var store = NewStore();
            var pose = Pose.identity;

            store.AddSnapshot(Capture(pose: pose, intrinsics: Intrinsics(400f, 400f, 100f, 40f)), 2f, null);

            // Pixel (0, 0) is the top left: x = (0 - 100) / 400 * 2 = -0.5 and y = -(0 - 40) / 400 * 2 = 0.2. Pixel (640, 480) is the bottom right.
            AssertCorners(new[]
                {
                    new Vector3(-0.5f, 0.2f - 2.4f, 2f), new Vector3(-0.5f, 0.2f, 2f),
                    new Vector3(-0.5f + 3.2f, 0.2f, 2f), new Vector3(-0.5f + 3.2f, 0.2f - 2.4f, 2f)
                },
                store.Frames[0].frustumCorners);
        }

        // Without intrinsics (a desktop webcam) the scene camera is all there is to take the corners from.
        [Test]
        public void AddSnapshot_WithoutIntrinsics_TakesTheCornersFromTheSceneCamera()
        {
            var camera = NewCamera(new Vector3(1f, 2f, 3f), Quaternion.identity, 90f, 2f);
            var store = NewStore();

            store.AddSnapshot(Capture(pose: new Pose(camera.transform.position, camera.transform.rotation), intrinsics: Matrix4x4.zero), 2f, camera);

            AssertCorners(new[] { new Vector3(-3f, 0f, 5f), new Vector3(-3f, 4f, 5f), new Vector3(5f, 4f, 5f), new Vector3(5f, 0f, 5f) },
                store.Frames[0].frustumCorners);
        }

        [Test]
        public void AddSnapshot_WithoutAnImageSize_TakesTheCornersFromTheSceneCameraEvenWithIntrinsics()
        {
            var camera = NewCamera(new Vector3(1f, 2f, 3f), Quaternion.identity, 90f, 2f);
            var store = NewStore();
            var capture = Capture(pose: new Pose(camera.transform.position, camera.transform.rotation));
            capture.imageWidth = 0;
            capture.imageHeight = 0;

            store.AddSnapshot(capture, 2f, camera);

            AssertCorners(new[] { new Vector3(-3f, 0f, 5f), new Vector3(-3f, 4f, 5f), new Vector3(5f, 4f, 5f), new Vector3(5f, 0f, 5f) },
                store.Frames[0].frustumCorners);
        }

        [Test]
        public void AddSnapshot_WithoutACameraAndWithoutIntrinsics_OrWithADistanceNotAboveZero_StoresTheFrameWithAnEmptyCornerList()
        {
            var camera = NewCamera(Vector3.zero, Quaternion.identity, 90f, 2f);
            var destroyed = NewCamera(Vector3.zero, Quaternion.identity, 90f, 2f);
            Object.DestroyImmediate(destroyed);
            var store = NewStore();
            var noIntrinsics = Matrix4x4.zero;

            store.AddSnapshot(Capture(intrinsics: noIntrinsics), 1f, null);
            store.AddSnapshot(Capture(intrinsics: noIntrinsics), 0f, camera);
            store.AddSnapshot(Capture(intrinsics: noIntrinsics), -2f, camera);
            store.AddSnapshot(Capture(intrinsics: noIntrinsics), 1f, destroyed);
            store.AddSnapshot(Capture(), 0f, null);
            store.AddSnapshot(Capture(), -2f, camera);

            Assert.AreEqual(6, store.Frames.Count);
            foreach (var frame in store.Frames)
            {
                Assert.IsNotNull(frame.frustumCorners);
                Assert.IsEmpty(frame.frustumCorners);
            }

            CollectionAssert.AreEqual(new[] { 1f, 0f, -2f, 1f, 0f, -2f }, store.Frames.Select(frame => frame.frustumDistance).ToArray(),
                "the distance is stored as given, even when no corners are made from it");
        }

        // ---- limit ----

        [Test]
        public void AddSnapshot_KeepsTheNewestFiftyFramesByDefault()
        {
            var store = NewStore();
            LogAssert.Expect(LogType.Warning, DroppedWarning("snap_0001", 50));

            for (int i = 0; i < 51; i++)
            {
                store.AddSnapshot(Capture(), 1f, null);
            }

            Assert.AreEqual(50, store.Frames.Count);
            Assert.AreEqual("snap_0002", store.Frames[0].id);
            Assert.AreEqual("snap_0051", store.Frames[49].id);
        }

        // The oldest snapshot is dropped, so a pin's capture id can name a snapshot that is never exported: the store says so.
        // (The last test of the group below cannot see the id of a frame that is dropped later: it is still returned.)
        [Test]
        public void AddSnapshot_DropsTheOldestFrameOnceTheLimitIsPassed_AndSaysWhichOne()
        {
            var store = NewStore(maxFrames: 3);
            LogAssert.Expect(LogType.Warning, DroppedWarning("snap_0001", 3));
            LogAssert.Expect(LogType.Warning, DroppedWarning("snap_0002", 3));

            var ids = new List<string>();
            for (int i = 0; i < 5; i++)
            {
                ids.Add(store.AddSnapshot(Capture(), 1f, null));
            }

            CollectionAssert.AreEqual(new[] { "snap_0001", "snap_0002", "snap_0003", "snap_0004", "snap_0005" }, ids,
                "the id of a frame that is dropped later is still returned");
            CollectionAssert.AreEqual(new[] { "snap_0003", "snap_0004", "snap_0005" }, store.Frames.Select(frame => frame.id).ToArray());
        }

        [TestCase(0)]
        [TestCase(-4)]
        public void AddSnapshot_WithALimitBelowOne_KeepsOnlyTheNewestFrame(int limit)
        {
            var store = NewStore(maxFrames: limit);
            LogAssert.Expect(LogType.Warning, DroppedWarning("snap_0001", 1));
            LogAssert.Expect(LogType.Warning, DroppedWarning("snap_0002", 1));

            store.AddSnapshot(Capture(), 1f, null);
            store.AddSnapshot(Capture(), 1f, null);
            store.AddSnapshot(Capture(), 1f, null);

            CollectionAssert.AreEqual(new[] { "snap_0003" }, store.Frames.Select(frame => frame.id).ToArray());
        }

        [Test]
        public void AtCapacity_KeepTranslatedAndTurnedViewsBeforeRepeatedOnes()
        {
            var store = NewStore(maxFrames: 3);
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("Dropping snap_0002: a later snapshot covers the same view"));
            for (int i = 0; i < 4; i++)
            {
                // The legacy Quest provider has a pose but no lens calibration.
                var frame = Capture(timestamp: 1 + i, intrinsics: Matrix4x4.zero,
                    pose: new Pose(i == 0 ? Vector3.zero : Vector3.right, Quaternion.Euler(0, i == 3 ? 10f : 0f, 0)));
                frame.sessionId = "room";
                frame.frameIndex = i;
                store.AddSnapshot(frame, 1f, null);
            }
            CollectionAssert.AreEqual(new[] { 0, 2, 3 }, store.Frames.Select(frame => frame.captureFrameIndex));
        }

        [Test]
        public void RepeatedViewsMustHaveTheSameLensAndSessionAndMoveForwardInTime()
        {
            var store = NewStore();
            for (int i = 0; i < 5; i++)
            {
                var frame = Capture(timestamp: i == 4 ? 1 : 10 + i);
                frame.sessionId = i == 2 ? "other" : "room";
                frame.frameIndex = i;
                if (i == 3) frame.cameraIntrinsics.m00 += 1;
                store.AddSnapshot(frame, 1f, null);
            }
            Assert.IsTrue(store.Frames[1].RepeatsViewOf(store.Frames[0]));
            for (int i = 2; i < 5; i++)
            {
                Assert.IsFalse(store.Frames[i].RepeatsViewOf(store.Frames[0]));
            }
        }

        // ---- reading and emptying ----

        [Test]
        public void ConsumeFrames_ReturnsTheFramesOldestFirstAsACopy_AndEmptiesTheStore()
        {
            var store = NewStore();
            store.AddSnapshot(Capture(), 1f, null);
            store.AddSnapshot(Capture(), 1f, null);
            store.AddSnapshot(Capture(), 1f, null);

            var consumed = store.ConsumeFrames();
            store.AddSnapshot(Capture(), 1f, null);

            CollectionAssert.AreEqual(new[] { "snap_0001", "snap_0002", "snap_0003" }, consumed.Select(frame => frame.id).ToArray());
            CollectionAssert.AreEqual(new[] { "snap_0004" }, store.Frames.Select(frame => frame.id).ToArray());
        }

        [Test]
        public void ConsumeFrames_OfAnEmptyStore_ReturnsAnEmptyListNotNull()
        {
            var consumed = NewStore().ConsumeFrames();

            Assert.IsNotNull(consumed);
            Assert.IsEmpty(consumed);
        }

        [Test]
        public void Clear_RemovesEveryFrame()
        {
            var store = NewStore();
            store.AddSnapshot(Capture(), 1f, null);
            store.AddSnapshot(Capture(), 1f, null);

            store.Clear();

            Assert.AreEqual(0, store.Frames.Count);
        }

        [Test]
        public void Frames_IsALiveViewOfTheStore_NotACopy()
        {
            var store = NewStore();
            var view = store.Frames;

            store.AddSnapshot(Capture(), 1f, null);

            Assert.AreEqual(1, view.Count);
            store.Clear();
            Assert.AreEqual(0, view.Count);
        }

        private static System.Text.RegularExpressions.Regex DroppedWarning(string id, int limit)
        {
            return new System.Text.RegularExpressions.Regex($"\\[Snapshots\\] Dropping {id}: the store keeps the newest {limit} snapshots");
        }

        private SnapshotFrameStore NewStore(int maxFrames = 50, string idPrefix = "snap")
        {
            var go = new GameObject("SnapshotFrameStore");
            _created.Add(go);
            var store = go.AddComponent<SnapshotFrameStore>();
            SetField(store, "maxFrames", maxFrames);
            SetField(store, "idPrefix", idPrefix);
            return store;
        }

        private Camera NewCamera(Vector3 position, Quaternion rotation, float fieldOfView, float aspect)
        {
            var go = new GameObject("SnapshotCamera");
            _created.Add(go);
            var camera = go.AddComponent<Camera>();
            camera.fieldOfView = fieldOfView;
            camera.aspect = aspect;
            go.transform.SetPositionAndRotation(position, rotation);
            return camera;
        }

        private static CaptureFrame Capture(double timestamp = 10.0, byte[] jpeg = null, Pose? pose = null, Matrix4x4? intrinsics = null)
        {
            return new CaptureFrame
            {
                timestamp = timestamp,
                jpegBytes = jpeg ?? new byte[] { 1, 2, 3, 4 },
                imageWidth = 640,
                imageHeight = 480,
                cameraPose = pose ?? new Pose(new Vector3(1f, 2f, 3f), Quaternion.Euler(0f, 90f, 0f)),
                cameraIntrinsics = intrinsics ?? Intrinsics(500f, 500f, 320f, 240f)
            };
        }

        private static Matrix4x4 Intrinsics(float fx, float fy, float cx, float cy)
        {
            var matrix = Matrix4x4.zero;
            matrix.m00 = fx;
            matrix.m11 = fy;
            matrix.m02 = cx;
            matrix.m12 = cy;
            matrix.m22 = 1f;
            return matrix;
        }

        private static void AssertCorners(Vector3[] expected, Vector3[] actual)
        {
            Assert.AreEqual(4, actual.Length, "corners");
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.That(Vector3.Distance(expected[i], actual[i]), Is.LessThan(1e-3f), $"corner {i}: expected {expected[i]} but was {actual[i]}");
            }
        }

        private static void SetField(object target, string name, object value)
        {
            var field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field, $"{target.GetType().Name}.{name} not found");
            field.SetValue(target, value);
        }
    }
}

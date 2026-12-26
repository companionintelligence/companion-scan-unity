using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using CompanionScan.Mapping;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityGLTF;

namespace CompanionScan.Export
{
    public class SpatialMapExporter : MonoBehaviour
    {
        [Header("Scene")]
        [SerializeField] private Transform exportRoot;
        [SerializeField] private SpatialPinManager pinManager;
        [SerializeField] private BoundaryProvider boundaryProvider;
        [Tooltip("The scene backend: any component that implements ISceneSource (MetaSceneCollector on Quest).")]
        [SerializeField] private MonoBehaviour metaSceneCollector;
        [SerializeField] private SnapshotFrameStore snapshotStore;

        private ISceneSource _sceneSourceOverride;

        /// <summary>Uses <paramref name="source"/> as the scene backend, in place of the component the scene serializes.</summary>
        public void UseSceneSource(ISceneSource source)
        {
            _sceneSourceOverride = source;
        }

        /// <summary>The scene backend in use: the one given with <see cref="UseSceneSource"/>, else the serialized component, else null.</summary>
        public ISceneSource SceneSource =>
            _sceneSourceOverride ?? (metaSceneCollector != null ? metaSceneCollector as ISceneSource : null);

        [Header("Floorplan")]
        [SerializeField] private bool includeFloorMesh = true;
        [SerializeField] private Material floorMaterial;
        [SerializeField] private float floorY = 0.0f;

        [Header("Scene Mesh")]
        [SerializeField] private bool includeSceneMeshes = true;
        [SerializeField] private Material sceneMeshMaterial;

        [Header("Output")]
        [SerializeField] private string fileName = "spatial-map";
        [SerializeField] private bool writeExtras = true;
        [SerializeField] private bool captureMetaScene = true;
        [SerializeField] private bool uploadAfterExport = false;
        [SerializeField] private GltfSyncClient syncClient;

        private struct ExportResult
        {
            public string gltfPath;
            public string binPath;
            public JObject extras;
        }

        public async void Export()
        {
            await ExportInternalAsync(captureMetaScene, false);
        }

        public async void ExportAndSync()
        {
            var result = await ExportInternalAsync(captureMetaScene, true);
            if (uploadAfterExport && syncClient != null && !string.IsNullOrEmpty(result.gltfPath))
            {
                await syncClient.UploadAsync(result.gltfPath, result.binPath, result.extras);
            }
        }

        private async Task<ExportResult> ExportInternalAsync(bool captureMeta, bool returnExtras)
        {
            Transform root = exportRoot != null ? exportRoot : transform;

            var baseOutputDir = Path.Combine(Application.persistentDataPath, "exports");
            Directory.CreateDirectory(baseOutputDir);

            MetaSceneSnapshot metaSnapshot = null;
            var sceneSource = SceneSource;
            if (captureMeta && sceneSource != null)
            {
                // A failed Space Setup read leaves that part out; it does not stop the export.
                try
                {
                    metaSnapshot = await sceneSource.CaptureSnapshotAsync();
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[Export] Reading Space Setup failed, so the export has no fresh scene data: {ex.Message}");
                }
            }

            var spaceId = ResolveSpaceId(metaSnapshot, sceneSource?.LastSnapshot);
            var spaceToken = SanitizeFileToken(spaceId);
            var outputDir = Path.Combine(baseOutputDir, spaceToken);
            Directory.CreateDirectory(outputDir);

            var exportName = BuildExportName(spaceToken);

            var floorObject = CreateFloorMesh(root);
            var sceneMeshObjects = CreateSceneMeshes(root);

            try
            {
                var gltfPath = Path.Combine(outputDir, exportName + ".gltf");
                var binPath = Path.Combine(outputDir, exportName + ".bin");
                var existingExtras = ReadExistingExtras(gltfPath);
                var snapshotExtras = BuildSnapshotExtras(outputDir);
                var extras = MergeExtras(existingExtras, BuildExtras(root, metaSnapshot, snapshotExtras, spaceId));
                if (!TryExportGltf(root, outputDir, exportName) || !File.Exists(gltfPath))
                {
                    return default;
                }

                if (writeExtras)
                {
                    GltfExtrasWriter.WriteExtras(gltfPath, extras);
                }

                // The local save is synchronous after the scene read. Keep the original frames
                // available for retry until the sidecars, glTF and requested extras all succeed.
                if (snapshotExtras != null)
                {
                    snapshotStore.Clear();
                }
                Debug.Log($"glTF export complete: {gltfPath}");
                return new ExportResult
                {
                    gltfPath = gltfPath,
                    binPath = binPath,
                    extras = returnExtras ? extras : null
                };
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is Newtonsoft.Json.JsonException)
            {
                Debug.LogError($"[Export] Local save failed. Snapshots remain available for retry. {ex.Message}");
                return default;
            }
            finally
            {
                if (floorObject != null)
                {
                    Destroy(floorObject);
                }
                if (sceneMeshObjects != null)
                {
                    foreach (var meshObject in sceneMeshObjects)
                    {
                        if (meshObject != null)
                        {
                            Destroy(meshObject);
                        }
                    }
                }
            }
        }

        private GameObject CreateFloorMesh(Transform root)
        {
            if (!includeFloorMesh)
            {
                return null;
            }

            var boundary = boundaryProvider != null ? boundaryProvider.GetBoundaryWorldPoints() : new List<Vector3>();
            var pins = pinManager != null ? pinManager.Pins : null;
            var polygon = FloorplanBuilder.BuildFloorPolygon(boundary, pins, floorY);
            var mesh = FloorplanBuilder.BuildFloorMesh(polygon, root, floorY);
            if (mesh == null)
            {
                return null;
            }

            var floorObj = new GameObject("FloorplanMesh");
            floorObj.transform.SetParent(root, false);
            var filter = floorObj.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;

            var renderer = floorObj.AddComponent<MeshRenderer>();
            if (floorMaterial != null)
            {
                renderer.sharedMaterial = floorMaterial;
            }

            return floorObj;
        }

        private List<GameObject> CreateSceneMeshes(Transform root)
        {
            var sceneSource = SceneSource;
            if (!includeSceneMeshes || sceneSource == null)
            {
                return null;
            }

            if (sceneSource.TryBuildSceneMeshes(root, sceneMeshMaterial, out var meshes))
            {
                return meshes;
            }

            return null;
        }

        private JObject BuildExtras(Transform root, MetaSceneSnapshot metaSnapshot, JArray snapshotExtras, string spaceId)
        {
            var extras = new JObject
            {
                ["schema_version"] = "1.0",
                ["timestamp_utc"] = DateTime.UtcNow.ToString("o"),
                ["units"] = "meters"
            };

            var boundary = boundaryProvider != null ? boundaryProvider.GetBoundaryWorldPoints() : new List<Vector3>();
            var pins = pinManager != null ? pinManager.Pins : new List<SpatialPin>();
            var floorPolygon = FloorplanBuilder.BuildFloorPolygon(boundary, pins, floorY);
            var bounds = FloorplanBuilder.ComputeBounds(boundary, pins);

            var cvMapping = new JObject
            {
                ["bounds"] = new JObject
                {
                    ["center"] = ToArray(bounds.center),
                    ["size"] = ToArray(bounds.size)
                },
                ["boundary"] = ToArray(boundary),
                ["floorplan"] = ToArray(floorPolygon)
            };

            // The address is user-entered metadata. It is intentionally included with the map export,
            // and the positioning panel tells the user that exports contain it.
            var address = LocationMetadata.Address;
            var location = new JObject();
            if (!string.IsNullOrWhiteSpace(address))
            {
                cvMapping["address"] = address;
                extras["address"] = address;
                location["address"] = address;
            }

            if (LocationMetadata.HasPosition)
            {
                var point = LocationMetadata.PositionXZ;
                location["position_xz"] = new JArray(point.x, point.y);
                location["position_units"] = "meters";
            }

            if (location.Count > 0)
            {
                cvMapping["location"] = location.DeepClone();
                extras["location"] = location;
            }

            var pinArray = new JArray();
            for (int i = 0; i < pins.Count; i++)
            {
                var pin = pins[i];
                var pinObj = new JObject
                {
                    ["label"] = pin.label,
                    ["semantic_label"] = pin.semanticLabel,
                    ["score"] = pin.score,
                    ["source"] = pin.source.ToString(),
                    ["position"] = ToArray(pin.position),
                    ["normal"] = ToArray(pin.normal),
                    ["rotation"] = new JArray(pin.rotation.x, pin.rotation.y, pin.rotation.z, pin.rotation.w),
                    ["bbox_pixels"] = new JArray(pin.bboxPixels.x, pin.bboxPixels.y, pin.bboxPixels.width, pin.bboxPixels.height),
                    ["bbox_normalized"] = new JArray(pin.bboxNormalized.x, pin.bboxNormalized.y, pin.bboxNormalized.width, pin.bboxNormalized.height),
                    ["plane_size"] = ToArray(pin.planeSize),
                    ["volume_size"] = ToArray(pin.volumeSize),
                    ["anchor_uuid"] = pin.anchorUuid ?? "",
                    ["prompt"] = pin.sourcePrompt,
                    ["timestamp"] = pin.timestamp,
                    ["capture_id"] = pin.captureId ?? string.Empty,
                    ["capture_session_id"] = pin.captureSessionId ?? string.Empty,
                    ["capture_frame_index"] = pin.captureFrameIndex,
                    ["track_id"] = pin.trackId,
                    ["placement_confidence"] = pin.placementConfidence,
                    ["hit_type"] = pin.hitType.ToString()
                };
                pinArray.Add(pinObj);
            }
            cvMapping["pins"] = pinArray;
            if (!string.IsNullOrWhiteSpace(spaceId))
            {
                cvMapping["space_id"] = spaceId;
            }

            if (snapshotExtras != null)
            {
                cvMapping["snapshots"] = snapshotExtras;
            }

            extras["cv_mapping"] = cvMapping;
            extras["meta_scene"] = BuildMetaSceneExtras(metaSnapshot);
            if (!string.IsNullOrWhiteSpace(spaceId))
            {
                extras["space_id"] = spaceId;
            }

            extras["bounds"] = cvMapping["bounds"];
            extras["boundary"] = cvMapping["boundary"];
            extras["floorplan"] = cvMapping["floorplan"];
            extras["pins"] = pinArray;
            if (snapshotExtras != null)
            {
                extras["snapshots"] = snapshotExtras;
            }

            return extras;
        }

        private JArray BuildSnapshotExtras(string outputDir)
        {
            if (snapshotStore == null)
            {
                return null;
            }

            var frames = snapshotStore.Frames;
            if (frames.Count == 0)
            {
                return null;
            }

            var snapshotDir = Path.Combine(outputDir, "snapshots");
            Directory.CreateDirectory(snapshotDir);

            var array = new JArray();
            SnapshotFrame lastKeyframe = null;
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < frames.Count; i++)
            {
                var frame = frames[i];
                if (frame == null || frame.jpegBytes == null || frame.jpegBytes.Length == 0)
                {
                    throw new IOException("A snapshot has no image.");
                }

                string fileId = string.IsNullOrWhiteSpace(frame.id) ? $"snap_{i:0000}" : frame.id;
                if (fileId.Contains("/") || fileId.Contains("\\") || fileId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    !ids.Add(fileId))
                {
                    throw new IOException("A snapshot has an invalid or duplicate id.");
                }
                string fileName = fileId + ".jpg";
                string filePath = Path.Combine(snapshotDir, fileName);
                File.WriteAllBytes(filePath, frame.jpegBytes);

                var entry = new JObject
                {
                    ["id"] = fileId,
                    ["timestamp"] = frame.timestamp,
                    ["image"] = Path.Combine("snapshots", fileName).Replace("\\", "/"),
                    ["image_size"] = new JArray(frame.imageWidth, frame.imageHeight),
                    ["camera"] = new JObject
                    {
                        ["position"] = ToArray(frame.cameraPosition),
                        ["rotation"] = new JArray(frame.cameraRotation.x, frame.cameraRotation.y, frame.cameraRotation.z, frame.cameraRotation.w)
                    },
                    ["frustum"] = new JObject
                    {
                        ["distance"] = frame.frustumDistance,
                        ["corners"] = ToArray(frame.frustumCorners)
                    },
                    ["intrinsics"] = new JArray(
                        frame.cameraIntrinsics.m00, frame.cameraIntrinsics.m01, frame.cameraIntrinsics.m02, frame.cameraIntrinsics.m03,
                        frame.cameraIntrinsics.m10, frame.cameraIntrinsics.m11, frame.cameraIntrinsics.m12, frame.cameraIntrinsics.m13,
                        frame.cameraIntrinsics.m20, frame.cameraIntrinsics.m21, frame.cameraIntrinsics.m22, frame.cameraIntrinsics.m23,
                        frame.cameraIntrinsics.m30, frame.cameraIntrinsics.m31, frame.cameraIntrinsics.m32, frame.cameraIntrinsics.m33)
                };

                if (!string.IsNullOrEmpty(frame.captureSessionId))
                {
                    // Keep every sidecar for pin references. This hint selects a subset for
                    // downstream matching, comparing with the last selected view so motion accumulates.
                    bool select = i == 0 || !frame.RepeatsViewOf(lastKeyframe) ||
                                  frame.timestamp <= frames[i - 1].timestamp ||
                                  frame.captureFrameIndex <= frames[i - 1].captureFrameIndex;
                    entry["capture_session_id"] = frame.captureSessionId;
                    entry["capture_frame_index"] = frame.captureFrameIndex;
                    entry["keyframe"] = select;
                    if (select)
                    {
                        lastKeyframe = frame;
                    }
                }
                else
                {
                    lastKeyframe = null;
                }
                array.Add(entry);
            }

            return array;
        }

        private JObject BuildMetaSceneExtras(MetaSceneSnapshot metaSnapshot)
        {
            if (metaSnapshot == null)
            {
                return new JObject
                {
                    ["available"] = false
                };
            }

            var anchors = new JArray();
            for (int i = 0; i < metaSnapshot.anchors.Count; i++)
            {
                var anchor = metaSnapshot.anchors[i];
                var anchorObj = new JObject
                {
                    ["uuid"] = anchor.uuid,
                    ["labels"] = new JArray(anchor.labels),
                    ["position"] = ToArray(anchor.position),
                    ["rotation"] = new JArray(anchor.rotation.x, anchor.rotation.y, anchor.rotation.z, anchor.rotation.w),
                    ["has_plane"] = anchor.hasPlane,
                    ["plane_center"] = ToArray(anchor.planeCenter),
                    ["plane_size"] = ToArray(anchor.planeSize),
                    ["plane_boundary"] = ToArray(anchor.planeBoundary),
                    ["has_volume"] = anchor.hasVolume,
                    ["volume_center"] = ToArray(anchor.volumeCenter),
                    ["volume_size"] = ToArray(anchor.volumeSize),
                    ["has_mesh"] = anchor.hasMesh,
                    ["mesh_vertex_count"] = anchor.meshVertexCount,
                    ["mesh_triangle_count"] = anchor.meshTriangleCount
                };
                anchors.Add(anchorObj);
            }

            var metaScene = new JObject
            {
                ["available"] = string.IsNullOrEmpty(metaSnapshot.error),
                ["error"] = metaSnapshot.error,
                ["timestamp"] = metaSnapshot.timestamp,
                ["supported_labels"] = new JArray(metaSnapshot.supportedLabels),
                ["room_uuids"] = new JArray(metaSnapshot.roomUuids),
                ["primary_room_uuid"] = metaSnapshot.primaryRoomUuid ?? string.Empty,
                ["anchors"] = anchors
            };

            return metaScene;
        }

        private static string ResolveSpaceId(MetaSceneSnapshot current, MetaSceneSnapshot fallback)
        {
            var snapshot = current ?? fallback;
            if (snapshot == null)
            {
                return "default";
            }

            if (!string.IsNullOrWhiteSpace(snapshot.primaryRoomUuid))
            {
                return snapshot.primaryRoomUuid;
            }

            if (snapshot.roomUuids != null && snapshot.roomUuids.Count > 0)
            {
                return snapshot.roomUuids[0];
            }

            if (snapshot.anchors != null && snapshot.anchors.Count > 0)
            {
                return snapshot.anchors[0].uuid;
            }

            return "default";
        }

        private string BuildExportName(string spaceToken)
        {
            var baseName = string.IsNullOrWhiteSpace(fileName) ? "spatial-map" : fileName;
            return string.IsNullOrWhiteSpace(spaceToken) ? baseName : $"{baseName}_{spaceToken}";
        }

        private static string SanitizeFileToken(string token)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                return "default";
            }

            var invalid = Path.GetInvalidFileNameChars();
            var chars = token.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (Array.IndexOf(invalid, chars[i]) >= 0)
                {
                    chars[i] = '-';
                }
            }

            return new string(chars);
        }

        private static JObject ReadExistingExtras(string gltfPath)
        {
            if (string.IsNullOrEmpty(gltfPath) || !File.Exists(gltfPath))
            {
                return null;
            }

            try
            {
                var root = JObject.Parse(File.ReadAllText(gltfPath));
                return root["extras"] as JObject;
            }
            catch (Exception ex) when (ex is Newtonsoft.Json.JsonException || ex is IOException || ex is UnauthorizedAccessException)
            {
                // A glTF that cannot be read (an export cut short) has no extras to keep; the export
                // writes a new one over it. Throwing here made every later export of the space fail.
                Debug.LogWarning($"[Export] Ignoring the extras of {gltfPath}, which cannot be read: {ex.Message}");
                return null;
            }
        }

        private static JObject MergeExtras(JObject existing, JObject current)
        {
            return ExtrasMergeV1.Merge(existing, current);
        }

        private static JArray ToArray(Vector3 value)
        {
            return new JArray(value.x, value.y, value.z);
        }

        private static JArray ToArray(IReadOnlyList<Vector3> values)
        {
            var array = new JArray();
            if (values == null)
            {
                return array;
            }

            for (int i = 0; i < values.Count; i++)
            {
                array.Add(ToArray(values[i]));
            }
            return array;
        }

        // UnityGLTF is called directly, not looked up by reflection: UnityGLTF 2.x has no
        // GLTFSceneExporter(Transform[]) constructor and its SaveGLTFandBin takes four parameters,
        // so the reflection lookup found neither and no export ever wrote a glTF. A signature
        // change now fails the build instead.
        private static bool TryExportGltf(Transform root, string outputDir, string exportName)
        {
            try
            {
                var exporter = new GLTFSceneExporter(new[] { root }, new ExportContext());
                exporter.SaveGLTFandBin(outputDir, exportName);
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Export] Writing the glTF failed: {ex}");
                return false;
            }
        }
    }
}


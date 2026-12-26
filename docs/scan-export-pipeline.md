# Scan and Export Pipeline

This document provides a detailed breakdown of how scans are captured,
processed, and exported to glTF with unified metadata in the Unity Quest
runtime.

For the WebXR/browser implementation of the same scan → detect → export flow,
see [`web/README.md`](../web/README.md).

## Capture Pipeline (Quest Runtime)

### Step 1: Acquire Frame

- `ICameraProvider.GetCurrentFrameJpeg()` returns JPEG bytes.
- The capture metadata should include:
  - width/height
  - camera pose
  - camera intrinsics
- The pipeline verifies that the JPEG decodes and agrees with any supplied dimensions before
  sending it for detection. Camera poses use a finite Unity position and a unit XYZW quaternion.
  Pixel intrinsics require finite focal lengths above one pixel and a principal point inside the
  image. The zero and identity lens placeholders retain pose-only capture on uncalibrated devices.
  A pose-only view needs its own calibration before use for metric depth.

### Step 2: CV Server Processing

- Florence2 caption (optional) produces a textual description.
- Florence2 OD (optional) yields coarse labels.
- GroundingDINO produces precise bboxes.
- SAM2 segmentation produces masks.
- Requests use timeout/retry settings from `ServerConfig`.

### Step 3: 2D + 3D Outputs

- `BBoxRenderer` overlays 2D rectangles onto a preview canvas.
- `ViewportRaycaster` maps bbox centers to a 3D position.
- Optional: MRUK `EnvironmentRaycastManager` provides depth-based raycasts (can be required via `ViewportRaycaster.requireEnvironmentRaycast`).
- `LabelRenderer` spawns a world-space label at each 3D position.

### Step 4: Meta Scene Capture (Parallel)

- `MetaSceneCollector.CaptureSnapshotAsync()` queries Scene Model anchors.
- Anchors include semantic labels, planes, volumes, and optional meshes.
- Each anchor is converted into a `SpatialPin` entry.

## glTF Export Pipeline

### Step 1: Build Export Scene

- `SpatialMapExporter` creates an export root.
- Optional: floor mesh created from boundary + pins.
- Optional: scene meshes created from `OVRTriangleMesh` data.

### Step 2: Export Files

- UnityGLTF writes `.gltf` + `.bin` files into
  `Application.persistentDataPath/exports/<spaceId>/`.

### Step 3: Extras Injection

- `cv_mapping` includes pins, boundary, floorplan, snapshot metadata, and optional user-entered location data.
- The positioning panel's saved crosshair is exported as `location.position_xz` in room coordinates (metres).
  An optional address is exported alongside that point; uploads include the same extras. Both are held in
  memory for the current scan (one capture session) only, and a re-export of a space does not keep an earlier
  scan's.
- `meta_scene` includes all Scene Model anchor data.
- `snapshots` include JPEG paths and frustum metadata.

### Choosing views for reconstruction

New session snapshots also carry `capture_session_id`, `capture_frame_index` and a `keyframe` flag.
Use the flag as a first pass for image matching. The first view is selected. Moving at least 2 cm
or turning at least 2 degrees from the last selected view selects another. A new session, lens,
resolution or loss of ordering starts a new selection. These are view diversity hints. Check
actual overlap, parallax, calibration and tracking continuity before attempting reconstruction.
Older snapshots may lack these fields. Keep the full ID as an opaque reference for pins.

The in-memory limit remains 50 snapshots by default. At capacity, the store prefers dropping the
earlier of two successive nearly identical views. If there is no such pair, the oldest goes.
Save before the limit to retain every photo. All retained photos are exported, including those
with `keyframe` set to false. Session GUIDs in snapshot IDs prevent a fresh session in the same
space from reusing the previous session's filenames. A failed local write keeps the queued
snapshots in memory for another attempt. They cannot survive closing the app without a save.

### Step 4: Upload

- `GltfSyncClient` uploads to `/v1/gltf` with multipart payload.

## Implemented Improvements

- Capture metadata is now stored per frame (pose + intrinsics).
- Per-capture IDs are attached to pins and exported in glTF extras.
- Placement confidence now combines model score and raycast hit quality.
- Pin de-duplication merges nearby pins with the same semantic label (for `OTHER`,
  the same detector label).
- Semantic plane hits (floor, wall, table) are preferred when available.
- Pins carry capture session/frame IDs and track IDs. The tracker (`TrackTable` in the
  `com.companion.spatial` package) matches detections of the same tag within 0.4 m across
  captures; an object that is not seen for a while is lost, not forgotten, so seen again it
  keeps its track.
- A newer pin of the same object (track ID, Space Setup anchor, or the same label
  nearby) updates its pin. Nothing in the app clears pins, so they last until
  the app is closed. Pruning by age is optional and off.

## Remaining Improvements

- Add a regression test for semantic plane projection to validate hit ordering.

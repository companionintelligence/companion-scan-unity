# Passthrough camera permission

The Quest app needs two run-time permissions for the passthrough cameras,
`horizonos.permission.HEADSET_CAMERA` and `android.permission.CAMERA`. It asks for both in one
request when capture starts, and it runs the camera only once the headset has granted them.
This spec models that request and the gate that switches the camera on and off.

The model follows `Assets/CompanionScan/Core/PassthroughCameraPermission.cs`,
`Platform/CameraPermissionGate.cs`, `Platform/MobileCameraProvider.cs` and the camera calls in
`Mapping/SpatialCapturePipeline.cs`. It covers one session of the app on a Quest.
`PassthroughCameraPermission` is the only code that asks for the two permissions: OVRManager's
request at startup is off in the shipped scene, `Scenes/CompanionCapture.unity`.
`Assets/Plugins/Android/AndroidManifest.xml` declares both permissions. The headset denies a
request for a permission the app does not declare, without a dialog. The camera needs
both permissions, so the model treats them as one: held when the headset has granted both, denied
when the user denied either, unanswered when the dialog was dismissed for either and nothing was
denied. When a permission is taken away in the headset settings, the system stops the app, so the
model never loses a grant. The gate switches off, at start, a camera that runs without the
permissions; the model starts after that, before the pipeline starts the camera.

## Story: Run the camera only with its permissions

> As the person wearing the headset, the app uses the passthrough cameras only after I allow them, asks me for both at once, and does not ask again in the same session once I have said no.

### What the model tracks

`known` is what `PassthroughCameraPermission` knows: `Unknown` until it asks, `Requesting` while
the dialog is open, then `Granted`, `Denied`, or `Unknown` again after a dismissed dialog. `held`
is what the headset has granted. `wanted` is the gate's `IsCaptureRequested`, and `cameraOn` is
whether the AR camera manager is enabled. `denied` and `dialogs` count what happened in the
session.

```quint
type Known = Unknown | Requesting | Granted | Denied
type Answer = Allow | Deny | Dismiss

type Permission = {
  held: bool,
  known: Known,
  dialogOpen: bool,
  denied: bool,
  dialogs: int,
}

type Camera = {
  perm: Permission,
  wanted: bool,
  cameraOn: bool,
}

pure val initial: Camera = {
  perm: { held: false, known: Unknown, dialogOpen: false, denied: false, dialogs: 0 },
  wanted: false,
  cameraOn: false,
}
```

### A grant made in the headset settings is seen at the next check

`PassthroughCameraPermission.IsGranted` refreshes first: once the headset holds both permissions,
the state becomes `Granted`, whatever it was.

```quint
pure def refreshed(p: Permission): Permission =
  if (p.known != Granted and p.held) { ...p, known: Granted } else p

pure def granted(p: Permission): bool = refreshed(p).known == Granted
```

### One request at a time, and none after a grant or a denial

`PassthroughCameraPermission.RequestAsync` refreshes, then does nothing once the permissions are
granted or denied. While a request is open, a second caller shares its result. Otherwise it makes
one request for the permissions that are missing.

```quint
pure def requested(p: Permission): Permission =
  val r = refreshed(p)
  if (r.known == Granted or r.known == Denied or r.dialogOpen) r
  else { ...r, known: Requesting, dialogOpen: true, dialogs: r.dialogs + 1 }
```

### Starting capture switches the camera on, or asks

The pipeline starts the camera when it is enabled and stops it when it is disabled
(`SpatialCapturePipeline.OnEnable`, `OnDisable`). `CameraPermissionGate.StartCapture` switches the
camera on when the permissions are granted. Otherwise it keeps the camera off and asks.
`StopCapture` switches the camera off.

```quint
pure def canStartCapture(c: Camera): bool = not(c.wanted)
pure def startCapture(c: Camera): Camera =
  if (granted(c.perm)) { ...c, wanted: true, cameraOn: true, perm: refreshed(c.perm) }
  else { ...c, wanted: true, cameraOn: false, perm: requested(c.perm) }

pure def canStopCapture(c: Camera): bool = c.wanted
pure def stopCapture(c: Camera): Camera = { ...c, wanted: false, cameraOn: false }
```

### The request's answers combine into one answer for both permissions

The request reports an answer for each permission it asked for. When all have answered, the state
is `Denied` if any was denied, else `Unknown` if any was dismissed, else `Granted`.

```quint
pure def canAnswer(c: Camera, a: Answer): bool = c.perm.dialogOpen
pure def answer(c: Camera, a: Answer): Camera =
  val closed = { ...c.perm, dialogOpen: false }
  val after = match a {
    | Allow => { ...closed, held: true, known: Granted }
    | Deny => { ...closed, known: Denied, denied: true }
    | Dismiss => { ...closed, known: Unknown }
  }
  { ...c, perm: after }
```

### The user can allow the cameras in the headset settings

Outside the dialog, the user can grant what is missing in the headset's privacy settings while the
app runs. The app sees it at its next check.

```quint
pure def canAllowInSettings(c: Camera): bool = not(c.perm.held) and not(c.perm.dialogOpen)
pure def allowInSettings(c: Camera): Camera = { ...c, perm: { ...c.perm, held: true } }
```

### A waiting camera switches on once the permissions are granted

While capture is wanted and the camera is off, `CameraPermissionGate.Update` checks every half
second and switches the camera on once the permissions are granted.

```quint
pure def canPoll(c: Camera): bool = c.wanted and not(c.cameraOn)
pure def poll(c: Camera): Camera =
  if (granted(c.perm)) { ...c, cameraOn: true, perm: refreshed(c.perm) } else c
```

### A capture that wants a frame while the camera waits asks again

`MobileCameraProvider.GetCurrentFrameJpeg` returns no frame while the camera waits, and calls
`CameraPermissionGate.OnFrameRequested`, which runs the request again. That asks again after a
dismissed dialog, and does nothing after a denial.

```quint
pure def canAskForFrame(c: Camera): bool = c.wanted and not(c.cameraOn)
pure def askForFrame(c: Camera): Camera = { ...c, perm: requested(c.perm) }
```

### The camera runs only while the headset holds both permissions

```quint
pure def alwaysCameraOnlyWithPermission(c: Camera): bool = not(c.cameraOn) or c.perm.held
```

### The camera runs only while capture is wanted

```quint
pure def alwaysCameraOnlyWhenWanted(c: Camera): bool = not(c.cameraOn) or c.wanted
```

### The app never takes a permission for granted that the headset does not hold

```quint
pure def alwaysGrantIsHeld(c: Camera): bool = c.perm.known != Granted or c.perm.held
```

### No dialog opens after a denial in the same session

```quint
pure def alwaysNoDialogAfterDenial(c: Camera): bool = not(c.perm.denied and c.perm.dialogOpen)
```

### Some run switches the camera on

```quint
pure def sometimesCameraOn(c: Camera): bool = c.cameraOn
```

### Some run asks again after a dismissed dialog

```quint
pure def sometimesAskedAgain(c: Camera): bool = c.perm.dialogs > 1
```

### Some run switches the camera on after a denial

```quint
pure def sometimesOnAfterDenial(c: Camera): bool = c.perm.denied and c.cameraOn
```

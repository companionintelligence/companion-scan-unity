# Camera snapshot consent

Each capture in the Quest app sends a still image from the headset's passthrough cameras to the
user's vision server. The app asks first. The camera notice says what is sent and where, and the
answer is recorded on the headset for the server the notice named. This spec models that
agreement, the notice, the settings panel that can change the server or withdraw the agreement,
and the image requests of a capture with their retries.

The model follows `Assets/CompanionScan/Core/CaptureConsent.cs`, `Core/CVServerClient.cs`,
`Core/ServerConfig.cs`, `UI/CaptureConsentPanel.cs`, `UI/SettingsPanel.cs`, `UI/ControllerInput.cs`,
`UI/ControllerMenuUI.cs` and `Mapping/SpatialCapturePipeline.cs`. A server is a string in the
normalized form that the settings save and the agreement records, and "" means none. The model
starts on a headset where a server is set and the user has agreed to send to it. A first capture
on a new headset takes the same path as a capture after the agreement is withdrawn.

The model leaves out the licences and positioning panels, the notice version (there is one), the
transport policy, which the settings check before they save a server, and a capture whose camera
gives no frame, which ends before any request.

## Story: Ask before snapshots go to a server

> As the person wearing the headset, I am asked before a capture sends a camera snapshot to a vision server I have not agreed to, and my answer covers that server only.

### What the model tracks

`agreed` is the server the recorded agreement names (`CaptureConsent.AgreedServerUrl`). A capture
is idle, reading Space Setup before its CV step, or in its CV step. The CV step has four model
steps: Florence's caption and object list, GDino and SAM2. Each runs when its model is on, and B
can change the model while a capture runs, so the model lets each step send a request or not.
`target`, `attempts` and `waiting` describe the image request in progress. `sentTo` and
`sentAgreed` record, for the last attempt that left, its server and the server the agreement named
at that moment. `RETRIES` is `retryCount` in the shipped `ServerConfig` asset.

```quint
type Phase = Idle | Starting | Sending
type Reply = Success | Retryable | NotRetryable

type Consent = {
  server: str,
  agreed: str,
  settingsOpen: bool,
  noticeOpen: bool,
  noticeServer: str,
  phase: Phase,
  stepsLeft: int,
  target: str,
  attempts: int,
  waiting: bool,
  sentTo: str,
  sentAgreed: str,
}

pure val RETRIES: int = 2
pure val CV_STEPS: int = 4

pure val initial: Consent = {
  server: "a",
  agreed: "a",
  settingsOpen: false,
  noticeOpen: false,
  noticeServer: "",
  phase: Idle,
  stepsLeft: 0,
  target: "",
  attempts: 0,
  waiting: false,
  sentTo: "",
  sentAgreed: "",
}
```

### Opening the settings closes the notice without an answer

Menu opens or closes the settings (`SettingsPanel.Toggle`). The settings open where the notice
shows, so `SettingsPanel.Open` declines an open notice: nothing is sent, and the next capture asks.

```quint
pure def canOpenSettings(s: Consent): bool = not(s.settingsOpen)
pure def openSettings(s: Consent): Consent =
  { ...s, settingsOpen: true, noticeOpen: false, noticeServer: "" }

pure def canCloseSettings(s: Consent): bool = s.settingsOpen
pure def closeSettings(s: Consent): Consent = { ...s, settingsOpen: false }
```

### Saving a server keeps the agreement for the old one

B, or Done on the keyboard, saves a valid server URL and closes the settings
(`SettingsPanel.Apply`, `TrySaveUrl`). The agreement still names the server it was given for, so it
does not cover the new one.

```quint
pure def canSaveServer(s: Consent, url: str): bool = s.settingsOpen and url != ""
pure def saveServer(s: Consent, url: str): Consent =
  { ...s, server: url, settingsOpen: false }
```

### The agreement can be withdrawn in the settings

A grip in the settings deletes the record (`SettingsPanel.WithdrawCaptureConsent`,
`CaptureConsent.Withdraw`). With no record it only says so.

```quint
pure def canWithdraw(s: Consent): bool = s.settingsOpen
pure def withdraw(s: Consent): Consent = { ...s, agreed: "" }
```

### A capture reads Space Setup before its CV step

A with no panel open starts a capture unless one is running (`ControllerMenuUI.DoCapture`,
`SpatialCapturePipeline.CaptureAll`). The capture reads Space Setup first and waits for it, so the
settings can open before the CV step starts.

```quint
pure def canPressCapture(s: Consent): bool =
  not(s.settingsOpen) and not(s.noticeOpen) and s.phase == Idle
pure def pressCapture(s: Consent): Consent = { ...s, phase: Starting }
```

### The CV step goes on only with the agreement for the server in use, and otherwise asks

`SpatialCapturePipeline.RunCvPipelineAsync` stops when no server is set. With the agreement for the
server in use it goes on to its model steps. Otherwise `CaptureConsent.EnsureGranted` raises the
request for the notice and the capture ends with nothing captured or sent. The notice opens and
names the server in use, unless the settings are open (`CaptureConsentPanel.Show`); then nothing
opens, and the next capture asks.

```quint
pure def cvStep(steps: int, s: Consent): Consent =
  if (s.server == "") { ...s, phase: Idle }
  else if (s.agreed == s.server) { ...s, phase: Sending, stepsLeft: steps }
  else if (s.settingsOpen) { ...s, phase: Idle }
  else { ...s, phase: Idle, noticeOpen: true, noticeServer: s.server }

pure def canStartCv(s: Consent): bool = s.phase == Starting
pure def startCv(s: Consent): Consent = cvStep(CV_STEPS, s)
```

### Agreeing records the server the notice names and runs the CV step again

A on the notice records the agreement for the server the notice names and closes it
(`CaptureConsentPanel.Accept`, `CaptureConsent.Grant`). The capture that asked then runs again from
its CV step (`SpatialCapturePipeline.CaptureAndPin`), which checks the agreement again and skips
Space Setup. It does nothing while another capture runs.

```quint
pure def canAccept(s: Consent): bool = s.noticeOpen and not(s.settingsOpen)
pure def accept(s: Consent): Consent =
  val answered = { ...s, agreed: s.noticeServer, noticeOpen: false, noticeServer: "" }
  if (answered.phase == Idle) cvStep(CV_STEPS, answered) else answered
```

### Declining closes the notice and sends nothing

B on the notice closes it (`CaptureConsentPanel.Decline`). Nothing is recorded or sent, and the
next capture asks again.

```quint
pure def canDecline(s: Consent): bool = s.noticeOpen and not(s.settingsOpen)
pure def decline(s: Consent): Consent = { ...s, noticeOpen: false, noticeServer: "" }
```

### The notice and the settings are never open together

They open at the same spot. Opening the settings closes the notice, and the notice does not open
while the settings are open.

```quint
pure def alwaysNoticeApartFromSettings(s: Consent): bool = not(s.noticeOpen and s.settingsOpen)
```

### An open notice names the server in use

The server changes only in the settings, and they close the notice when they open, so agreeing
always covers the server the capture sends to.

```quint
pure def alwaysNoticeNamesServerInUse(s: Consent): bool =
  not(s.noticeOpen) or s.noticeServer == s.server
```

### Some run shows the notice

```quint
pure def sometimesNoticeShown(s: Consent): bool = s.noticeOpen
```

### Some run asks again after the server changes

```quint
pure def sometimesAskedForNewServer(s: Consent): bool =
  s.noticeOpen and s.agreed != "" and s.agreed != s.server
```

## Story: Every attempt checks the agreement

> As the person wearing the headset, I know that an image request from a capture is sent to a server only while my agreement names that server, retries included.

### Each image request reads the server in use and checks the agreement before it sends

A model step that is on calls `CVServerClient.PostAsync`, which reads the server in use when it
starts and checks the agreement for that server before each attempt. Without it the request throws
`CaptureConsentRequiredException` and sends nothing. The CV step catches the error and goes on to
its next model step. A model step that is off sends nothing. The capture ends after the last model
step.

```quint
pure def phaseAfter(left: int): Phase = if (left > 0) Sending else Idle

pure def canRequest(s: Consent): bool = s.phase == Sending and s.target == "" and s.stepsLeft > 0
pure def request(s: Consent): Consent =
  if (s.server != "" and s.agreed == s.server)
    { ...s, target: s.server, attempts: 1, waiting: true, sentTo: s.server, sentAgreed: s.agreed }
  else
    { ...s, stepsLeft: s.stepsLeft - 1, phase: phaseAfter(s.stepsLeft - 1) }

pure def canSkipStep(s: Consent): bool = s.phase == Sending and s.target == "" and s.stepsLeft > 0
pure def skipStep(s: Consent): Consent =
  { ...s, stepsLeft: s.stepsLeft - 1, phase: phaseAfter(s.stepsLeft - 1) }
```

### A reply ends the request, or leaves it to retry while attempts remain

A success ends the request. So does a 401, 403, 413 or 503, which retrying cannot help, and any
error after the last attempt. Another error waits for the retry delay.

```quint
pure def canReply(s: Consent, r: Reply): bool = s.waiting
pure def reply(s: Consent, r: Reply): Consent =
  if (r == Retryable and s.attempts <= RETRIES)
    { ...s, waiting: false }
  else
    { ...s, target: "", attempts: 0, waiting: false, stepsLeft: s.stepsLeft - 1, phase: phaseAfter(s.stepsLeft - 1) }
```

### A retry checks the agreement again before it sends

After the delay the next attempt checks the agreement for the request's server again. An agreement
withdrawn in the meantime ends the request with nothing sent.

```quint
pure def canRetry(s: Consent): bool = s.target != "" and not(s.waiting)
pure def retry(s: Consent): Consent =
  if (s.agreed == s.target)
    { ...s, attempts: s.attempts + 1, waiting: true, sentTo: s.target, sentAgreed: s.agreed }
  else
    { ...s, target: "", attempts: 0, stepsLeft: s.stepsLeft - 1, phase: phaseAfter(s.stepsLeft - 1) }
```

### An image leaves only for the server the agreement names at that moment

```quint
pure def alwaysSentWithAgreement(s: Consent): bool = s.sentTo == s.sentAgreed
```

### A request makes at most three attempts

```quint
pure def alwaysAttemptsBounded(s: Consent): bool = s.attempts <= RETRIES + 1
```

### Some run sends a snapshot

```quint
pure def sometimesSent(s: Consent): bool = s.sentTo != ""
```

### Some run sends a retry

```quint
pure def sometimesRetried(s: Consent): bool = s.attempts > 1
```

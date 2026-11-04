# MAUI Designer: Preview Targets and Device Management

Status: design agreed, implementation starting with P1. Scope: how the MAUI Designer add-in inside OpenDevelop lets a macOS user switch between AppKit, iOS Simulator and Android Emulator previews.

## 1. Current state and problems

Today (`MauiDesignerViewContent.HostPanel`, `PreviewTarget`, `PreviewTargetPolicy.Available`):

- One row above the design surface: a single `ComboBox` listing every target, an orientation button and a `Frame` checkbox.
- The list is macOS + every `simctl` runtime x device pair + every AVD. The same model appears once per iOS runtime, so the list grows to dozens of entries.
- `PreviewTarget` mixes platform, device (a UDID, which is bound to one runtime) and orientation; its key is `ios:<udid>[:landscape]`.
- Size has two sources: the shared canvas' `SizePresetRequested` (generic Phone/Tablet/Desktop presets) and the child's `design/device-metrics` (the real UIScreen/AVD screen).

| # | Problem | Root cause |
|---|---|---|
| 1 | The device list is too long | Flat list; runtimes and models not layered; no search |
| 2 | No quick access to common devices | No favorites / recents concept |
| 3 | No device management UI | Devices can be listed but not created, booted, shut down, hidden or deleted |
| 4 | The resolution control does not help | For a device target the size is dictated by the device; generic presets conflict with it |
| 5 | No state indication while switching | A switch kills the child and reconnects; the canvas is blank. There is no model for "device ready / host installed / rendering / failed because..." |

Structural issues found on the way:

- Remembering UDIDs makes favorites break when a runtime is upgraded or a simulator is recreated.
- "Unavailable" is silent today (project has no `-ios` TFM, no Android SDK): the user cannot tell why a device is missing.
- There is no preflight (Xcode/simctl, Android SDK, emulator, JDK, host bundle). Failures only surface as exceptions during connect.

## 2. Goals and non-goals

Goals:

1. Frequent path: switching to a favorite device takes one click; any device takes at most three actions (open, type, Enter).
2. Devices are first-class: a dedicated manager shows each device's real state and runs actions on it.
3. Every switch shows progress, and every failure is recoverable.
4. A single size model: the device dictates size; only macOS has a "window size".

Non-goals:

- Downloading iOS runtimes or Android system images. Only installed ones are listed; when one is missing the UI shows the Xcode / `sdkmanager` command to run. Creating, deleting, booting and shutting down devices is done by this add-in's own Device Manager, not by sending the user to Xcode or Android Studio.
- Touch forwarding into the simulator (unchanged limitation).
- An editor for custom device chrome.

## 3. Concept model

Split today's `PreviewTarget` into three layers with different responsibilities:

```
DeviceProfile      a device on this machine (stable identity, manageable)
  Platform         MacOS | iOS | Android
  Id               mac | ios:<udid> | android:<avd>
  ModelKey         iOS: SimDeviceType id (iPhone-16-Pro); Android: the AVD's device definition (pixel_6)
  Name / Family    Phone | Tablet | Desktop
  Runtime          iOS 26.1 / Android API 35 (+ ABI)
  Screen           logical size + scale (from a built-in table before first connect,
                   then whatever the child reports)
  Machine state    see 6.1

PreviewTarget      the document's choice = DeviceProfile + Orientation (+ Zoom)
Favorites/Recents  user preferences, stored by ModelKey (section 5)
```

Key decision: **favorites and recents are stored by ModelKey and resolved to the best instance on the current machine** (booted first, then newest runtime). Upgrading iOS or recreating a simulator therefore does not invalidate them. A UDID is used only when the user explicitly picks one runtime instance.

Compatibility: existing keys (`mac`, `ios:<udid>[:landscape]`, `android:<avd>[:landscape]`) keep parsing; the DevFlow action `od.maui-designer.target` is unchanged.

## 4. UI design

### 4.1 Toolbar (replaces the ComboBox row)

```
[ iPhone 16 Pro . iOS 26.1  (o)Ready v ] | [Mac][iPhone 15][SE][Pixel 6][...] | Orientation  Frame  Zoom: Fit v
   target chip with state dot               favorites quick strip                 display options
```

- **Target chip**: platform icon + device name + runtime + state dot. Click opens the picker (4.2). Tooltip shows the source (project default / remembered / this session) and the full state text.
- **Quick strip**: icon buttons for Favorites; the current target is highlighted. Each button carries its own state dot (grey = not running, amber = booting, green = ready, red = unavailable). Overflow goes into a `...` menu. macOS is pinned first by default.
- **Display options**: orientation, Frame, and a new Zoom (Fit / 50 / 75 / 100 / 150%). When a device is larger than the viewport, zoom is far more useful than choosing a resolution.

### 4.2 Picker (non-modal flyout)

```
+ Search devices...                          +
| Favorites    iPhone 16 Pro  iPad Air ...   |
| Recent       iPhone SE  Pixel 6            |
| ------------------------------------------ |
| [macOS] [iOS 12] [Android 3]               |  platform tabs with counts; greyed with reason if the project does not target it
| v iPhone                                   |  grouped by Family
|     iPhone 16 Pro      iOS 26.1  (o)       |  one row per model (best runtime)
|     iPhone SE (3rd)    iOS 18.4  > 1 more runtime
| > iPad                                     |
| v Unavailable (2)                          |
|     Pixel 8 - not created  [Create...]     |
| ------------------------------------------ |
| Manage devices...                          |
+--------------------------------------------+
```

Rules:

- Collapsed to model level by default; extra runtimes of one model fold under "N more runtimes" instead of taking a row each.
- Search is fuzzy over name / runtime / platform; typing expands all groups; Enter selects the first hit.
- Keyboard: Up/Down navigate, Enter selects, Ctrl+F focuses search, Esc closes.
- Unavailable entries are greyed, not hidden, and state the reason and a possible action (for example "project does not include net10.0-android -> open project file", "Android SDK not found -> settings").
- Context menu per item: favorite, hide, reveal in manager.
- Hidden devices never appear here (see 4.3).

### 4.3 Device Manager (dedicated dialog, "Manage devices...")

A non-modal, single-instance **dialog**. Devices are machine-level resources shared by all open designers. It is the add-in's own complete Device Manager: create, delete, boot and shut down all happen here.

```
+ Device Manager --------------------------------------------+
| [iOS][Android]                        [+ New] [Refresh]     |
| Name             Model          Runtime      State    Fav   |
| iPhone 16 Pro    iPhone-16-Pro  iOS 26.1     Booted    *    |
| iPhone 16        ...            iOS 26.1     Shutdown  -    |
| maui_preview_35  pixel_6        API 35 arm64 Stopped   -    |
| ---------------------------------------------------------- |
| Details: UDID / AVD path, screen pt/px/scale, host install  |
|          state, last render time, log link                  |
| [Use as target] [Boot] [Shut down] [Reset host] [Hide] [Delete...] |
| Environment: ok Xcode simctl  ok Android SDK  ok JDK 17  ... |
+------------------------------------------------------------+
```

Actions and the commands behind them:

| Action | iOS | Android |
|---|---|---|
| Boot | `simctl boot` + `bootstatus -b` | `emulator -avd ... -no-window` (windowed optional) |
| Shut down | `simctl shutdown` | `adb emu kill` |
| Create | `simctl create` (model from `simctl list devicetypes`, system from installed runtimes) | `avdmanager create avd` (device from `list device`, system from installed system images) |
| Delete | `simctl delete` (confirm) | `avdmanager delete avd` (confirm) |
| Reset host | `simctl uninstall` the host app | `adb uninstall` |
| Hide | add-in preference only; **a hidden device is not offered or selectable anywhere, DevFlow included** | same |

New-device wizard: platform -> model (grouped by Family, searchable) -> system version (installed only; when none, show why and the install command) -> name (default `<model> - <system>`) -> create, with an optional "use as target after creating". Create/delete run in the background and show progress or the failure reason inline in the row.

The "Environment" strip at the bottom is the preflight result (6.3); each failing item gives a concrete fix, consistent with the Xcode/JDK notes in AGENTS.md.

### 4.4 In-canvas status overlay

While switching or starting, the canvas **keeps the previous frame (dimmed)** and overlays a progress card instead of going blank:

```
  + iPhone 16 Pro ----------------+
  | ok  Device ready              |
  | ok  Host installed (v 0.x)    |
  | ..  Launching host            |
  | -   Connect    -  First render|
  | [Cancel]  [Use macOS]         |
  +-------------------------------+
```

On failure the card becomes an error state: one plain-language reason plus `Retry / View log / Use macOS / Open Device Manager`. Cancel returns to the previous target; document text is unaffected (the existing code already reopens from `committedText`).

### 4.5 What happens to the size control (problem 4)

- **iOS / Android**: hide the shared canvas' generic size presets. Canvas size = device screen x orientation, with no second source. Zoom replaces what the presets were practically used for.
- **macOS (AppKit)**: keep a size control, reframed as "Window size": Fit / common desktop sizes (1024x768, 1280x800, 1440x900) / custom W x H, remembered per project.
- Generic Phone/Tablet presets no longer coexist with device targets. To see adaptive behaviour at another size, switch device. Optional later: a size-class badge (Compact/Regular) to help debug `OnIdiom` / `AdaptiveTrigger`.
- Theme (Light/Dark) stays in the display options; font scale and locale are future extension points.

## 5. Preferences and persistence

| Data | Scope | Storage |
|---|---|---|
| Current target + orientation | per project | existing `RememberPreviewTarget`, key format unchanged |
| Window size, zoom, Frame | per project | same, extended |
| Favorites (ordered, no storage cap) | per user (machine) | list of `ModelKey` |
| Recents (**5 entries only**) | per user | list of `ModelKey`, MRU on select, oldest evicted |
| Hidden devices (not selectable) | per user | set of `Id`; picker, quick strip, recents and DevFlow resolution all skip them |

The quick strip shows as many favorites as fit; the rest go into a `...` overflow menu. First-run defaults: macOS, newest iPhone, newest iPad, first AVD (same logic as `ProjectDefault`); after that the user owns the list.

## 6. State model (problem 5)

### 6.1 Device level (machine state; shown in picker, manager and quick strip)

`Missing` (model wanted but no instance) -> `Shutdown` -> `Booting` -> `Booted` -> `HostInstalled` (current host version installed). `Unavailable(reason)` is a terminal hint (runtime missing, SDK missing, project unsupported).

Sources: `simctl list -j` (state), `adb devices` + `getprop sys.boot_completed`, `simctl listapps` / `adb shell pm list packages`. Poll every 5 s while the window is visible and refresh immediately after any action. All queries run on a background thread; the UI thread only receives snapshots.

### 6.2 Session level (document x target; shown on canvas and toolbar)

```
Idle -> Preflight -> ProvisioningDevice -> BootingDevice -> InstallingHost
     -> LaunchingHost -> Connecting -> Rendering -> Ready
                         \ any stage -> Failed(stage, reason, remedies)
Ready -> Stale (child exited / device shut down) -> reconnect automatically or manually
```

- Each phase maps to one row of the overlay (4.4); `Failed` carries the stage, a plain-language reason and clickable remedies.
- Dot colours: grey Idle, blue/animated in progress, green Ready, amber Stale, red Failed.
- Stage durations are logged so "cold simulator boot takes a minute" can be told apart from a hang; each stage has a timeout and can be cancelled.
- Auto-start: selecting a device that is not running starts it. The state is always explicit: picker and strip dots turn to "booting", the overlay shows `BootingDevice` ("Starting simulator <name>...") with elapsed time and a cancel button, then `InstallingHost` -> `LaunchingHost` -> `Ready`.
- DevFlow `od.maui-designer.status` gains `session.{phase,stage,reason,elapsedMs}` and `devices[]` (with machine state). Integration tests wait for `Ready` instead of today's fixed 180 s wait.
- If the target device is shut down, deleted or hidden while a document uses it, the session goes `Stale`; the overlay says so and offers "Switch to <most recent device>". A remembered key that points to a hidden/missing device is treated as "device no longer exists": fall back to the project default and say why in the tooltip.

### 6.3 Preflight

Before connecting, check per platform and cache (re-run on refresh):

- Common: does the project TFM include the platform; is the host bundle (`Host/*.app` / `*.apk`) deployed with the add-in.
- iOS: `xcrun simctl` works; at least one usable iOS runtime exists.
- Android: `emulator`, `adb`, JDK 17, at least one AVD; whether the device must be started first.
- The result is reused by the manager's "Environment" strip and the picker's grey-out reasons. Failures are no longer silent.

## 7. Code placement

`MAUIDesigner.Preview` (no UI, unit-testable, MIT side):

- New: `DeviceProfile`, `DeviceModelKey`, `DeviceState`. `SimulatorDevice` is demoted to an intermediate result of simctl parsing.
- `DeviceCatalog`: merges mac + simctl + AVDs, groups by platform / Family / model, folds runtimes of one model, and outputs a group tree shared by picker and manager.
- `DevicePreferences`: read/write of favorites / recents / hidden and ModelKey -> instance resolution.
- `DeviceActions`: boot / shutdown / create / delete / uninstall wrappers around simctl / avdmanager / adb, with an injectable process runner for tests. Includes parsers for `simctl list devicetypes|runtimes`, `avdmanager list device|target`, `sdkmanager --list_installed`.
- `PreviewPreflight`, `PreviewSessionPhase` (new). `PreviewTargetPolicy` is rebuilt on `DeviceCatalog` and keeps key compatibility.

Add-in (`ICSharpCode.MauiDesigner.AddIn`):

- New `PreviewTargetBar` (chip + quick strip + display options), `DevicePickerFlyout`, `DeviceManagerDialog`, `SessionStatusOverlay`; the `ComboBox` / `SyncPreviewCombo` in `HostPanel` are removed step by step.
- `SwitchPreviewTargetAsync` publishes `SessionPhase` events per stage (today it only tries and connects) and accepts a cancellation token.
- Canvas size: for device targets the `SizePresetRequested` entry point is hidden (`DesignSizeForPreset` stays macOS-only).

## 7a. Ownership: shared in OpenDevelop, MAUI is a consumer

Device management is not MAUI-specific (Uno/WinUI, Stride and future designers need the same
devices), and OpenDevelop already owns part of it: `src/AddIns/Misc/AndroidDeviceManager`
(`AvdManagerService`: list/create/delete/start AVDs, device definitions, installed system images,
plus an AVD editor window) and `AndroidSdkManager`. There is no iOS counterpart yet. So the target split is:

| Piece | Lives in | Notes |
|---|---|---|
| Device model (`Device`: platform, id, model key, family, runtime, state), `DeviceCatalog` (grouping/folding/search), `DevicePreferences` (favorites, recents-5, hidden) | OpenDevelop (shared library) | Currently prototyped in `MAUIDesigner.Preview`; moves here nearly unchanged |
| Providers behind one interface (`IDeviceProvider`, add-in tree path) | OpenDevelop | Android provider **wraps the existing `AvdManagerService`** (no second avdmanager implementation); new iOS Simulator provider (`simctl`: list/create/delete/boot/shutdown/uninstall); macOS host provider |
| Device Manager window | OpenDevelop | Generalises today's Android window: tabs per provider, one place for hide/favorite; AVD editor stays Android-specific |
| Picker / quick-strip control | OpenDevelop (widgets) | Reusable by any designer's toolbar |
| Session phases, overlay, preflight display | OpenDevelop shared types; each designer reports its own stages | MAUI reports Boot/Install/Launch/Connect/Render |
| `PreviewTarget` (device + orientation), host child launch, DDP, device chrome | MAUI add-in | Maps a shared `Device` to its preview host |

Consequences:

- Android create/delete in P3 is **not** re-implemented; the MAUI add-in opens the shared manager. Only the iOS provider is new code.
- P1 as built in this repo (picker, favorites, recents) is the prototype of the shared control; once the OpenDevelop API exists the MAUI add-in swaps `PreviewTargetBar`/`DevicePreferencesStore` for the shared ones.
- The add-in is built against an OpenDevelop checkout, so the shared API must land (and be versioned/pinned as the SDK pins are) before the MAUI add-in can depend on it.

### Implementation status (branch `shared-device-manager` in OpenDevelop)

Done (P1 foundation):

- `Designer.Shell/Devices`: `Device`, `DeviceCatalog`, `DevicePreferences`, `IDeviceProvider`, `DeviceService` (shared singleton, starts with the iOS provider), `IosSimulatorProvider` (simctl list). Unit-tested in `OpenDevelop.Base.Tests` (17 tests).
- `Designer.Presentation`: `DevicePickerBar` (chip, favorite toggle, quick strip, searchable grouped picker with folded runtimes), `DeviceIcons`, `DevicePreferencesStore`.
- `AndroidDeviceManager` add-in: `AndroidDeviceProvider` wraps `AvdManagerService`; registered at startup by `RegisterDeviceProviderCommand`.
- MAUI add-in: consumes the shared service and control; the prototype copies were deleted. For device targets the canvas' generic size presets are hidden.

Done (P2):

- `Designer.Shell/Devices/DesignerSession` (+ `DesignerSessionSteps`): shared phase model and the four-row step mapping, unit-tested.
- `Designer.Presentation/SessionOverlay`: the progress card laid over the canvas (steps, elapsed seconds, Cancel while starting, failure reason with Retry / "Use macOS"). The previous frame stays visible behind it.
- MAUI add-in reports Preflight -> BootingDevice / LaunchingHost -> Rendering -> Ready, `Failed(stage, reason)` and `Stale` (host exit). A connection generation counter discards a start that was abandoned (switch, retry, Cancel), so a late host never resurrects itself. `od.maui-designer.status` has `session.{phase,stage,reason,elapsedMs}`, `devices[]` and `preflight[]`.
- Preflight (`MAUIDesigner.Preview/PreviewPreflight`, unit-tested): tooling problem reported by the provider, device still exists, host bundle deployed; the first problem is the failure text on the card.
- Picker rows carry a state dot (green running, grey otherwise). Not done: a distinct "booting" colour, and separate sub-stages for install and launch (the iOS/Android client does boot, install and launch in one call, so they are reported as one BootingDevice stage).

Done (P3):

- `Designer.Shell/Devices/DeviceManagement`: optional provider capabilities `IDeviceManagement` (start/stop/delete), `IDeviceCreation` (models and runtimes, create) and `IExternalDeviceCreator` (Android opens its own AVD window). `IosSimulatorProvider` implements the first two through simctl; `AndroidDeviceProvider` implements start/stop/delete through the emulator, adb and avdmanager and fails closed: a running or unidentifiable emulator is never deleted, and an unknown state is reported as Unknown.
- `DeviceManagerModel` (window-free, unit-tested): rows with per-device actions, routing, refresh after every action.
- `Designer.Presentation/DeviceManagerDialog`: the dialog (list with state, Start / Stop / Delete with confirmation, Hide / Show, "New iOS Simulator" form offering only runtimes that support the chosen model, the Android creator button, environment strip, 5 s poll). Opened from the picker's "Manage devices...".
- Hidden devices are not selectable anywhere: the MAUI view re-derives its lists when devices or preferences change, falls back to the project default when the current target is hidden or deleted, and DevFlow refuses a switch to a hidden device by name.
- Found by running the real tools: simulators the user named themselves were dropped (family was decided by name prefix; now by device type), and a model newer than the runtime cannot be created ("Incompatible device"), so the form filters by the runtime's supported types.

Done (P4, partial):

- macOS "Window size" picker (Default 390 x 844, 1024 x 768, 1280 x 800, 1440 x 900, Custom...), remembered per project, applied once per connection (`MAUIDesigner.Preview/WindowSizes`, unit-tested; `od.maui-designer.window-size`). The generic Phone/Tablet/Desktop presets are hidden for every MAUI target.
- Dropped / future: size-class badge, font scale and locale (kept as extension points, not built).

Verification status: macOS, iOS simulator (including a mid-start switch back to macOS) and Device Manager journeys pass against the real tools. The Android emulator journey could not be re-verified at the end of this work: the 2 GB test AVD became starved (APK install took minutes), so it is unverified for the later commits, though the first load path does not touch the new logic.

Deviations from the sections above, found while building:

- The shared canvas already has Zoom/Fit (`DesignerCanvasCapabilities.Zoom|Fit`), so no new Zoom control is needed; the P4 "Zoom" item is dropped.
- The picker uses section headers (macOS / iOS · iPhone / ...) rather than platform tabs; tabs can follow if the list is still long.
- The dialog does not offer "reset host" (reinstall the design host app on a device); a restart of the preview does that.

## 8. Phasing

| Phase | Content | Solves |
|---|---|---|
| P1 | Layered model + picker (grouping, search, same-model folding) + favorites/recents quick strip + generic size presets hidden for device targets + preference persistence | 1, 2, 4 |
| P2 | Session phases + canvas overlay + preflight + device state dots + `status` DevFlow extension | 5, and more stable tests |
| P3 | Device Manager dialog: boot / shut down / hide / reset host; create / delete for iOS and Android | 3 |
| P4 | macOS window size, size-class badge, font scale / locale | polish |

P1 and P2 data layers are independent and can proceed in parallel; P3 depends on P1's `DeviceCatalog`.

## 9. Testing

- `MAUIDesigner.Preview.Tests`: grouping and folding, search ranking, ModelKey resolution (favorites survive a runtime upgrade), key compatibility, preflight results, `DeviceActions` command lines via a fake process runner, hidden devices excluded everywhere.
- Integration (DevFlow): `status.session.phase` reaches `Ready`; shutting a device down turns the session `Stale`; with no SDK the picker reports `Unavailable` with a reason; DevFlow targeting a hidden device returns an error; keep the existing macOS / iOS / Android journeys.
- Manual: cold simulator boot shows the overlay throughout; cancel returns to the previous target; orientation / Frame are remembered per device.

## 10. Decisions

1. Device management is a **dialog**.
2. The add-in ships its **own Device Manager**: create, delete, boot and shut down for both iOS and Android (downloading runtimes / system images excepted).
3. Only the **5 most recent** devices are recorded.
4. **Hidden devices are not selectable**: picker, quick strip, recents and DevFlow treat them identically; DevFlow returns a clear error, and the user must unhide in the manager first.
5. Selecting a stopped device **starts it automatically** (current behaviour), with the state always explicitly shown (6.2).

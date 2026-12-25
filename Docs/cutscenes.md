# Cutscenes

How Gothic's cutscene cameras (`zCCSCamera`) and the hero's part in a scene work in VR. Why it is built this way:
Docs/adr/2026-12-25-cutscene-cameras-in-vr.md. Faces seen by the camera:
Docs/adr/2026-12-22-npc-faces-seen-by-the-view.md.

## Flow

1. `VobService` registers every camera of the world in `CutsceneCameraService` (PreLoad) and asks it first on
   `Wld_SendTrigger` / untrigger (`DispatchTrigger`, `DispatchUntrigger`).
2. `CutsceneCameraService.Trigger` reads the camera's keys (`CutsceneCameraReaderDomain`) into a
   `CutsceneCameraShot`, ends the one playing and runs the new one until its duration, an untrigger or 60 s without one.
   Off unless `DeveloperConfig.EnableCutsceneCameras` (logged). Events: `CutsceneCameraStarted`, `CutsceneCameraEnded`,
   `CutsceneCameraSkipped` (no listener yet).
3. `TryGetPose` gives the camera's place and look direction (`CutsceneCameraPathDomain`).
4. VR: `VrCutsceneView` (on the player rig) fades, then moves the tracking space to the camera in `LateUpdate` at
   `CutsceneCameraService.ViewOrder` and puts it back after the frame is rendered (`WaitForEndOfFrame`). Yaw only.
   It sets `CutsceneCameraService.ViewPosition`, hides the player's own renderers, shows the skip hint and the lines.
5. The camera ends: fade back, the view turns to where the hero looks.

## Who owns what

| Question | Owner |
|---|---|
| Where is the player's view (faces, fires, lights, VOB build order) | `CutsceneCameraService.TryGetViewPosition` (the camera's `ViewPosition`, else the main camera) |
| What the skip button does (the line, the camera, nothing) | `CutsceneCameraService.GetSkipTarget` / `SkipPressed`; VR reads the input (`VrSkipService`) and shows the hint |
| Is the view at a camera | `VRPlayerService.IsViewAtCutsceneCamera`, written by `VrCutsceneView` |
| Do the lines stand in front of the view | `VRPlayerService.AreLinesInFrontOfView` / `IsHeroLineInFrontOfView`, written by `VrCutsceneView`, read by `VRSubtitles`; drawn by `VrCutsceneSubtitles` |
| The hero's lines to himself | `HeroMonologueDomain` (owned by `DialogService`): one after the other, dropped on `LoadGameStart` |
| A script animation / wait on the hero | `NpcAiService` raises `HeroAnimationRequested` / `HeroWaitRequested`; `VRHeroBody` routes: whole-body ones to `VrHeroDownPose` (with or without a camera), else `VrHeroScenePose` while a camera plays |
| The view tilt in a script's animation | `VrScriptViewTilt` (part of `VrCutsceneView`), the pitch from `VrHeroDownPose` |
| Where the body stands while seen from outside | `VrHeroOutsidePose` (part of `VRHeroBody`), lips and eyes `VrHeroFace` |
| Effects on the hero during a far shot (rain) | `CutsceneCameraService.GetHeroEffectOrigin` |

## Execution order

`CutsceneCameraService.ViewOrder` (10000): after everything that reads the hero's head. `AfterViewOrder`: what
follows the view (rain, spectator camera).

## Locks and loading

- `PlayerLocks.Cutscene`: from the fade until the view is back (`VrCutsceneView`, released in `OnDisable` too).
- `PlayerLocks.ScriptAnimation`: while `VrHeroDownPose` plays a script's whole-body animation, released on
  `LoadGameStart`.
- Not saved. `VobService` ends the camera when the world is left (`CutsceneCameraService.ClearWorld`).

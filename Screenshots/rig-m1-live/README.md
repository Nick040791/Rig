# Milestone 1 play-mode evidence

Run the Unity 6000.6.12f1 Editor with a graphics display, the project closed and
`RIG_VERIFY_GAME_VIEW=1`. From this worktree the command is

```sh
RIG_VERIFY_GAME_VIEW=1 Unity -projectPath "$PWD" -force-glcore -executeMethod RigVerification.RunBatch -logFile rig-live.log
```

The verification driver opens TestArena and uses the player camera in the Game view.
It rejects a camera with a target texture. The captures use a fixed 60 fps simulation
clock, so these checks do not measure wall-clock performance. See [verification.txt](verification.txt).

## Mirza distortion

Compare the [reference](mirza_reference.png), [expansion](mirza_expanding.png)
and [later frame](mirza_peak.png) at full size. Watch the roof beams and orange floor
stripe to the right of the player. This is one isolated secondary pulse using the
air dash settings. The background refracts in an expanding band around a clear
center. On the open course the effect is subtle against uniform sky and concrete.
The actual traversal events are [launch](shockwave_super_jump_launch_followcam.png),
[dash](air_dash_launch.png) and [touchdown](heavy_landing_followcam.png).

## Fallback poses

| State | Observation |
| --- | --- |
| [Jump](super_jump_apex.png) | Both knees tuck at the apex and the weapon stays up. |
| [Dash](air_dash_launch.png) | Torso pitches forward with trailing legs. A dedicated thrust and recovery clip would distinguish it from glide. |
| [Glide](glide_over_gap.png) | The upper body stays fairly upright. A sustained prone glide loop would give it a clearer silhouette. |
| [Vertical run](wall_run.png) and [side run](side_wall_run.png) | The running stride plays. The torso is close to the tower and the side run lacks a bank. Use separate uphill and banked wall strides with synchronized foot contact. |
| [Climb](wall_climb.png) | The legs cycle but the arms stay in weapon stance. A hand-over-hand climb with alternating planted feet and a mantle clip are needed for convincing contact. |

## AgentScripts

The separate Vulkan batch run called the original tools in play mode with bots
paused. [VerifyTestArena](VerifyTestArena.txt) passed 14 of 16 checks. Texture
memory was 30.98 MB against a limit below 25 MB. The first skinned renderer failed
the motion-vector check. The shockwave pool passed. [CapturePlay](CapturePlay.txt)
produced eight P90 views. [TacticalRuntimeAudit](TacticalRuntimeAudit.txt) reports
the pose and muzzle geometry at frame 35. Unity logged a SearchDatabase indexing
exception during Editor startup, outside the play-mode checks.

# OGS-TS Bridge

> [!IMPORTANT]
> **In active development.** The Bridge works end to end and is covered by
> automated tests, but only some of its game mappings have been verified
> against the live games, because I don't own them all. The rest take their
> axis directions and units from each format's documentation (see
> [Axis conventions & verification](#axis-conventions--verification)).
> Expect rough edges, and please report what you find, especially if you
> own a game that isn't verified yet, on
> [Discord](https://discord.gg/yyCp5D2Ccp). Windows only for now.
>
> Development is funded by
> [sponsorship](https://github.com/sponsors/BrianGilbert), which moves this
> and the rest of the [OGS](https://github.com/Open-Game-Standards)
> work forward.

Translate telemetry from games that don't support the
[OGS Telemetry Standard](https://github.com/Open-Game-Standards/OGS-Telemetry-Standard)
and retransmit it as **OGS-TS UDP** (OMT1 / Cap'n Proto, multicast) — so
motion rigs, dashboards, and haptics built against the standard can consume
any game, natively.

Design priority #1: **lowest possible latency** on the forward path. Every
legacy packet is parsed, translated, and on the wire within the same
syscall-to-syscall span — no timers, no queues, no cross-thread hops.
Typical measured cost (parse → encode → send) is **tens of microseconds**,
invisible next to a game physics tick.

```
game (legacy telemetry)                     any OGS-TS receiver
   │ UDP, its own format                        ▲
   ▼                                            │ UDP multicast 239.255.17.17:40123
┌────────────────────────────────────────────────┴──────────────┐
│ ogs-ts-bridge                                                │
│  receive thread ─ zero-copy parse ─ cached-graph encode ─ send │
│  (process watcher picks the source, cold path, 2 s cadence)   │
└───────────────────────────────────────────────────────────────┘
```

Community & support: [Discord](https://discord.gg/yyCp5D2Ccp) · [Support development](https://github.com/sponsors/BrianGilbert)

Two frontends share one engine:

- **GUI** (`OgsTsBridge.Gui.exe`, WPF) — shows which game is being
  translated with live rates and this app's own latency percentiles,
  lets you manually pick a game when auto-detection finds nothing, edits
  the output endpoint, and carries the donation links. The UI only ever
  reads snapshots and issues supervisor commands — nothing it does can
  touch the forward path.
- **Console** (`ogs-ts-bridge`) — same engine, for headless/service use.

![GUI](docs/gui.png)

## Getting the app

**Release download**: every push to `main` auto-cuts a CalVer release
(`vYYYY.MM.DD`, run-number suffixed on same-day repeats) — grab
`ogs_ts_bridge-[YYYY.MM.DD]-win64.zip` from GitHub Releases, unzip
anywhere, and run `OgsTsBridge.Gui.exe` (desktop app) or
`ogs-ts-bridge.exe` (headless console). Self-contained — no .NET
install needed.

**From source** (needs the .NET 8 SDK):

```bash
dotnet publish src/OgsTsBridge    -c Release -r win-x64 --self-contained true -o artifacts/release
dotnet publish src/OgsTsBridge.Gui -c Release -r win-x64 --self-contained true -o artifacts/release
```

Both executables land in `artifacts/release/` (gitignored). For dev
runs without publishing: `dotnet run --project src/OgsTsBridge.Gui` or
`dotnet run --project src/OgsTsBridge -- run` (bare
`ogs-ts-bridge.exe` launches the GUI when both are published together).
Releases are CalVer and
cut automatically by CI on merge to `main` — never push unverified work
to `main` (a push publishes).

## Quick start

```bash
dotnet build
dotnet run --project src/OgsTsBridge -- run
```

With no further arguments the app runs in **auto mode**: it watches for
known game executables, matching plain process names, and activates the matching source
when a game launches, stopping it when the game exits. No telemetry
probing, no Steam dependency; non-Steam games work identically.

```
11:15:55 ForzaHorizon5 running - forwarding Forza (Sled format) (0.0.0.0:5300 -> 239.255.17.17:40123)
in    60/s  out    60/s  rej 0  |  fwd us p50      61  p95     94  p99    120  max    210
11:16:11 ForzaHorizon5 exited - source stopped, watching again
```

The status line's `fwd us` percentiles measure this app's own processing
(receive-syscall return → send-syscall return) — the only latency it adds
to the chain.

Pin a source manually with `--source` (the console equivalent of the
GUI's "Forward this game"):

```bash
dotnet run --project src/OgsTsBridge -- run --source beamng
ogs-ts-bridge list          # source catalogue, watched processes, options
ogs-ts-bridge list beamng   # one source's options (--set key=value)
```

| Option | Default | Meaning |
|---|---|---|
| `--source <id>` | auto | pin one source, skip process watching |
| `--in-port <n>` | source default | UDP port the game sends to |
| `--out <ip:port>` | `239.255.17.17:40123` | OGS-TS endpoint (multicast or unicast) |
| `--ttl <n>` | 1 | multicast scope (1 = local subnet) |
| `--max-hz <n>` | 1000 | motion frame cap; below it, output cadence = input cadence |
| `--priority <p>` | above | forwarder thread priority (`normal`/`above`/`high`) |
| `--instance <label>` | "" | names this instance in receivers' session pickers ("Rig 2"); the host name is sent automatically |
| `--no-stats` | off | silence the 1 Hz status line |

## Sources

| Source | Games (watched executables) | Input | Object payload |
|---|---|---|---|
| `beamng` | BeamNG.drive | 88-byte UDP (port 4444), telemetry output ON in Options → Gameplay | pose + world kinematics |
| `forza-sled` | Forza Horizon 4/5/6, Forza Motorsport 7+ | 232-byte "Sled" UDP (port 5300), Settings → Data Out → this machine, packet type Sled | pose + body dynamics + 4 wheel drive points + channels |
| `ego` | Dirt Rally 2 (`dirtrally2`), DiRT 4 (`dirt4`), TDU Solar Crown (`TDUSC`) | EGO UDP (port 20777), byte order auto-detected; `patch --source ego` enables it in the game configs | pose + world kinematics + wheels + g-force channels |
| `sms` | pCARS2 (`pCARS2AVX`), AMS2 (`AMS2AVX`), pCARS3 (`pCARS3`) | SMS UDP (port 5606) | pose + body dynamics + channels |
| `f1` | F1 2020–2024, F1 25 (`F1_25`, formats 2025 and 2026) | Codemasters UDP (port 20777), motion + telemetry packets | pose + body dynamics + channels (2023+) |
| `wrc` | WRC (Generations-era, `WRC`) | WRC UDP (port 20777) | pose + world kinematics + channels |
| `lfs` | Live for Speed (`LFS`) | OutSim UDP (port 3156) | pose + body dynamics (derived specific force) |
| `ac-family` | Assetto Corsa (`acs`), ACC (`acc`), AC EVO (`AssettoCorsaEVO`) | `Local\acpmf_physics` (EVO: `Local\acevo_pmf_physics`) shared memory, 2 ms poll | pose + body dynamics + wheels + channels |
| `msfs` | Microsoft Flight Simulator 2020 (`FlightSimulator`), 2024 (`FlightSimulator2024`), FSX: Steam Edition (`fsx`, unverified) | SimConnect, every sim frame; no in-sim setup | pose + body dynamics + environment + wheel, propeller and jet drive points + pilot/engine points + ~110 channels |
| `r3e` | RaceRoom (`RRRE64`, `RRRE`) | `$R3E` shared memory, 2 ms poll; no in-game setup | pose + body dynamics (derived specific force) + wheels + channels |
| `rf2` | rFactor 2 (`rFactor2`), Le Mans Ultimate (`Le Mans Ultimate`) | rF2 Shared Memory Map Plugin (`$rFactor2SMMP_*`: telemetry, scoring, extended, force feedback), 2 ms poll; enable the plugin in-game | pose + body dynamics (derived specific force) + wheels with rpm and surface + channels |
| `scs` | Euro Truck Simulator 2 (`eurotrucks2`), American Truck Simulator (`amtrucks`) | `Local\Ets2TelemetryServer` shared memory from the ets2-telemetry-server plugin DLL (install it into `bin\win_x64\plugins`) | pose + body dynamics (derived specific force) + channels |
| `xplane` | X-Plane 11/12 (`X-Plane`) | RREF dataref subscriptions: no setup in the sim; the Bridge asks X-Plane (`--set host=`, default 127.0.0.1:49000) and listens on 49100 | pose + body dynamics, the curated channel set of the standard's X-Plane 12 reference, wheel and engine drive points |
| `il2` | IL-2 Great Battles (`Il-2`) | `motiondevice` + `telemetrydevice` UDP (port 4321), enabled in `data\startup.cfg` | pose + body dynamics + engine/air channels |
| `dcs` | DCS World (`DCS`) | export-script UDP (port 42424); `patch --source dcs` installs the script into Saved Games, chained from Export.lua | pose + body dynamics + air-data channels |
| `condor` | Condor 2 (`Condor`) | key=value UDP (port 55278), `Settings\UDP.ini` Enabled=1 | pose + body dynamics (load factor only) + soaring channels |
| `aceshigh` | Aces High III (`aceshighsteam`) | CSV UDP (port 556): Offline → Options → Controls → Force Feedback | pose + body dynamics (derived specific force) + channels |
| `flatout4` | FlatOut 4: Total Insanity VR (`Flatout`) | JSON UDP (port 20777), on by default via `Data\flatout_telemetry.cfg`; `patch --source flatout4` enables every group | pose + channels |
| `thecrew2` | The Crew 2 (`TheCrew2`) | `phys_out_sim` UDP (port 1337); `patch --source thecrew2` writes `Documents\The Crew 2\ExtraConfig.xml` | pose + body dynamics (derived specific force) + channels |
| `rushofblood` | Until Dawn: Rush of Blood on BloodRush shadPS4 (`shadps4`) | cart UDP (port 25151) from BloodRush b002+ | pose + body dynamics + channels |
| `pmr` | Project Motor Racing (`ProjectMotorRacingGame`) | multicast UDP 224.0.0.150 port 7576 | pose + body dynamics (derived specific force) + wheels + ~250 channels |
| `gt7` | Gran Turismo 7 (PS4/PS5 on the network; pinned or picked in the GUI) | Simulator Interface UDP (port 33740); heartbeats to the console (`--set console=IP`, default broadcast), Salsa20-decrypted | pose + body dynamics + wheels + channels |
| `maniaplanet` | ManiaPlanet (`ManiaPlanet`), Trackmania Turbo (`TrackmaniaTurbo`) | `ManiaPlanet_Telemetry` shared memory, 2 ms poll; no setup | pose + world kinematics + wheels + channels |
| `falconbms` | Falcon BMS 4 (`Falcon BMS`) | `FalconSharedMemoryArea` (+ Area2, IntelliVibe) shared memory, 2 ms poll; no setup | pose + world kinematics + ~400 channels |
| `iracing` | iRacing (`iRacingSim64DX11`) | irsdk shared memory, 2 ms poll; no setup | pose + body dynamics + wheels + every irsdk variable |
| `warthunder` | War Thunder (`aces`) | local web server `127.0.0.1:8111` (`/state`, `/indicators`), polled every 20 ms | pose + body dynamics (load factor, roll rate) + channels |
| `nolimits2` | NoLimits 2 (`nolimits2stm`) | telemetry server TCP 15151, polled; start with `--telemetry` (`patch --source nolimits2` makes the shortcut) | pose + body dynamics + channels |
| `elite` | Elite Dangerous (`EliteDangerous64`) | process memory via a community `EliteDangerous64_Offsets.xml` (`--set offsets=path`), polled every 10 ms | channels (pose and dynamics with `--set motion=true`) |
| `kartkraft` | KartKraft (`project_k`) | FlatBuffers UDP (port 5000), Settings → Telemetry (UDP) → this machine, or `OutputEndpoints` in `Game.ini` | pose + body dynamics + dashboard, lap, session and per-wheel surface/slip channels |
| `srs` | G-Rebels (`G_Rebels-Win64-Shipping`), Whitewater VR (`WhitewaterVR-Win64-Shipping`), Kayak VR: Mirage (`KayakVR-Win64-Shipping`) | SimRacingStudio motion output UDP (port 33001) from the Motion Platform Linker: the 236-byte `api` packet or the plain motion block | pose + body dynamics (rates derived from the attitude) + channels |
| `fernbus` | Fernbus Simulator (`Fernbus-Win64-Shipping`) | local REST API `127.0.0.1:37337/Vehicles/Current`, polled every 20 ms; no setup | pose + channels |
| `distance` | Distance (`Distance`) | 128-byte struct UDP (port 12345) from the telemetry mod | pose + angular rates + channels |
| `newstargp` | New Star GP (`NSGP`) | 100-byte struct UDP (port 12345) from the telemetry output | pose + angular rates + channels |
| `ironrebellion` | Iron Rebellion (`Iron Rebellion`) | 80-byte struct UDP (port 6969) from the BepInEx telemetry mod | pose + angular rates + walker event channels |
| `xwa` | X-Wing Alliance (`xwingalliance`) | X-Wing Alliance Upgrade CockpitLook JSON UDP (port 1138) | pose + ~30 channels |
| `aerofly` | Aerofly FS 2 (`aerofly_fs_2`) | text UDP (port 4123) from the community [Aerofly_FS_2_GamePlugin_Telemetry.dll](https://github.com/ashupp/AeroflyFS2TelemetryProvider) (GPL-3.0, not shipped): `patch --source aerofly` downloads the pinned release, checks its SHA-256 and puts it in `Documents\Aerofly FS 2\external_dll`, or copy it there yourself | pose + body dynamics (derived specific force) + speed channels |
| `gta5` | Grand Theft Auto V, single player (`GTA5`) | text UDP (port 20777) from the community [GTAScriptHookPlugin.dll](https://github.com/knaufinator/GTAV-Telemetry-Simtools-plugin) ScriptHookVDotNet script (no license, not shipped). Install [ScriptHook V](https://www.dev-c.com/gtav/scripthookv/) and [ScriptHookVDotNet 3](https://github.com/scripthookvdotnet/scripthookvdotnet/releases) yourself, then `patch --source gta5` downloads the pinned script into the game's `scripts` folder after a SHA-256 check (Steam installs) | pose + body dynamics (derived specific force) + speed, rpm, gear and driving channels |
| `squadrons` | Star Wars: Squadrons (`starwarssquadrons`, `starwarssquadrons_launcher`) | process memory through built-in pointer chains for the final game build, polled every 20 ms; Easy Anti-Cheat must be off, the Bridge never disables it | channels (pose and surge with `--set motion=true`) |

A **source is a format, not a game** — when a new title is confirmed to
emit a covered format, it joins the executable watch list with no new
code. What is still uncovered (games that need a game-side add-on of
our own and the engine-mod titles) is on the roadmap in [docs/PLUGINS.md](docs/PLUGINS.md)
— the full guide to writing and registering new sources.

Every datagram the Bridge sends is at most 1,400 bytes, the standard's
[datagram budget](https://github.com/Open-Game-Standards/OGS-Telemetry-Standard/blob/main/implementation-udp.md#datagram-budget):
a large discovery goes out as pages (every page at start and after a
change, then spread across each 2-second re-send, so no single tick pays
for the whole set), a tick with many values goes out as parts with the
pose first, and the discovery generation increments when the vehicle or
location changes.

Channel mapping follows the standard's [Common Channels Annex] where a
concept is ratified (`engine.rpm`, `vehicle.speed`, …); wheel-level data
rides schema `WheelState` drive points rather than flat channels.

`msfs` maps the standard's [MSFS sender reference]: air data, wind,
controls, per-engine data (`engine[n].*`), fuel, electrics, radios,
lights, cabin, pushback, touchdown and session state, alongside the
schema fields. Its discovery spans several pages; motion frames carry
only the channels that changed, plus `session.paused` on every frame. When
the sim pauses, or sits in its menus, frames keep flowing with
`session.paused` set and no dynamics (CONVENTIONS C-11). The
`SimConnect.dll` client ships with the Bridge
([lib/SimConnect/NOTICE.md](lib/SimConnect/NOTICE.md));
`--set simconnect=<path>` points it at another copy.

## Games the Bridge doesn't cover yet

A source is only written where a game emits something to translate.
These games don't have a Bridge source today. Most are reachable another
way.

### Unity games: BepInEx plugin

[bepinex-ogs-ts](https://github.com/BrianGilbert/bepinex-ogs-ts) is a
BepInEx plugin that publishes OGS-TS motion from a Unity game directly,
with no game modification beyond installing it. It is a separate project
from the Bridge. It has been validated in Subnautica Below Zero and Hyper
Storm; the other games below use the same loader but have not been checked
against it yet.

1976 Back to Midway, GravitreX Arcade, Hyper Storm, Vector 36, Overload,
VTOL VR (through its mod loader), Helicopter Simulator 2021, Touring
Karts, VRace Hover Bike, Warplanes WW1, Subnautica.

A native Bridge source is only worth adding where a game's own output
carries more than the plugin can read from the player's body.

### Unreal games: UE4SS and UEVR plugins

- [ue4ss-ogs-ts](https://github.com/BrianGilbert/ue4ss-ogs-ts) for
  flatscreen UE4/UE5 games that [UE4SS](https://github.com/UE4SS-RE/RE-UE4SS)
  can inject.
- [uevr-ogs-ts](https://github.com/BrianGilbert/uevr-ogs-ts) for the same
  games in VR through [UEVR](https://github.com/praydog/UEVR).

Both are separate projects from the Bridge and have not been checked
against the games below yet: Ace Combat 7, MotoGP 18, Project Wingman,
Redout.

### Unverified

FSX: Steam Edition is on the `msfs` watch list, but FSX is 32-bit and the
bundled client is the MSFS SimConnect.dll. If it can't talk to FSX, a small
x86 SimConnect relay is the fallback.

## For game developers

Does your game already output telemetry, over UDP, shared memory or
another format? If you'd like it supported by the Bridge, get in touch on
[Discord](https://discord.gg/yyCp5D2Ccp). Documentation of your format and
a game key, so the mapping can be verified against the live game, are the
main things needed. The Bridge then serves every OGS-TS receiver with no
changes to your game.

For new or updated games, sending OGS-TS directly removes the need for a
bridge altogether: the
[engine plugins](https://github.com/Open-Game-Standards) for
Unity, Unreal and Godot, and the .NET and C++ cores for custom engines,
make that a small integration.

## Latency design notes

The whole point of this app is to not be visible in the latency budget:

- **One thread owns the path.** A dedicated, above-normal-priority thread
  blocks in `ReceiveFrom`; the kernel wakes it the instant a datagram
  lands. From there it parses, translates, encodes, and `SendTo`s on the
  same thread — zero hand-offs.
- **Pass-through cadence.** Every accepted input packet produces exactly
  one motion frame (capped by `--max-hz` as a guardrail). No rate
  quantisation, no batching delay. The loopback tests assert 1:1
  input:output.
- **Zero-allocation parse.** `MemoryMarshal.Read<T>` over the receive
  buffer — no per-packet marshalling, no struct copies to the heap.
- **Cached wire graphs.** The frame graph (the vendored core's generated
  schema writers) is built once at declaration and rewritten in place
  each tick (the upstream `TelemetryPublisher` technique); the only
  per-frame allocations are the encoder's small word buffer and the
  datagram. No Cap'n Proto runtime ships with the app.
- **Windows traps handled.** `SIO_UDP_CONNRESET` disabled (ICMP
  port-unreachable replies must not stall receives), `SIO_LOOPBACK_FAST_PATH`
  on loopback binds where the stack allows it, 1 MiB receive buffer so bursts queue in the kernel
  instead of dropping (a drop costs a full source interval; buffering
  costs microseconds).
- **Request-driven games are polled tight.** Games that only answer
  requests (War Thunder's web server, NoLimits 2's TCP server) or expose
  nothing (Elite's memory) are polled on the same single thread, over
  one kept-alive connection and reused buffers; a sample waits at most
  the poll interval plus the round trip — the floor those games set.
- **Discovery double-send + keepalive.** The sender's first multicast
  datagrams can be dropped by stack warm-up (observed on Windows);
  `Start` sends discovery twice, and a 500 ms receive timeout drives the
  standard's 2 s discovery re-send even when the game stream pauses
  (e.g. Forza menus), so late-joining receivers never wait longer than
  the standard's cadence.

Receiver-side liveness follows the standard: motion frames are the
heartbeat; ~1 s of silence (5× a 60 Hz tick) marks the session stale.

## Axis conventions & verification

OGS-TS world frame is left-handed (+X right, +Y up, +Z forward); body
rotations: +pitch nose-up, +yaw nose-right, +roll right-side-down
(CONVENTIONS C-1/C-4). `OgsMath.EulerToQuaternion` implements exactly
this and is locked by unit tests against the C-4 definitions.

Only some games have been checked against the live game, since not every
title is owned by the maintainer. Source mappings that are **derived from
the format docs, not yet verified against the live games** (all have
`--set flip*` escape hatches; see `ogs-ts-bridge list <id>`) are listed
below; a source missing from this list has been verified:

- `beamng` — world vectors mapped `(x, y, z) → (−y, z, x)` (RH Z-up →
  LH Y-up); Euler assumed radians with direct sign mapping.
- `forza-sled` — local vectors match OGS body axes 1:1 per the Sled
  docs; Euler assumed radians (`--set euler=deg` if a title disagrees);
  Forza's local acceleration is treated as accelerometer-style specific
  force.
- `ego` — world is RH/Y-up, vectors mapped `(z, y, x)`; orientation from
  the forward/right vectors; rpm scaled ÷30.
- `sms` — orientation channel order (pitch, yaw, roll); local acceleration treated as g (`accUnit=ms2` to
  override).
- `f1` — g-forces treated as accelerometer-style (gravity included,
  `gravIncluded` semantics); world position omitted (frame unverified).
- `wrc` — world vectors mapped `(z, y, x)`; throttle/brake assumed 0..1.
- `lfs` — local axes assumed X-forward/Y-left/Z-up; acceleration assumed
  gravity-free g (`accUnit`, `gravIncluded` to override).
- `ac-family` — AccG order assumed (lateral, longitudinal, vertical) in
  g, gravity included; heading/pitch/roll direct; fuel/gear emitted raw
  (game encoding unverified).
  AC EVO is assumed to share the AC/ACC physics-page prefix.
- `ego` (TDU Solar Crown) — same layout as DR2, but rpm is ÷10: set
  `--set rpmScale=10` when pinning `ego` for Solar Crown.
- `r3e` — axes per r3e.h (+X left, +Y up, +Z back, left-handed): vectors
  `(−x, y, −z)`, rates `(−ωx, ωy, −ωz)`, Euler pitch −X / yaw Y / roll −Z
  (rotation signs unverified); `LocalAcceleration` assumed gravity-free
  (`gravIncluded` to override); raw steering assumed + right; front
  road-wheel angle = SteerInputRaw × SteerLockDegrees; `TireWear` taken
  as fraction remaining; the other cars (the per-driver array) are not
  mapped.
- `rf2` — ISI axes assumed LH X-left/Y-up/Z-back for local and world
  vectors: `(−x, y, −z)`, rates `(−ωx, ωy, −ωz)`; `mLocalAccel` assumed
  gravity-free; the player's slot comes from the scoring page
  (`mIsPlayer`); per-wheel steer angle from `mToe`, damper velocity
  derived from the deflection change, `mWear` taken as fraction
  remaining; steering shaft torque sent as read for `ffb.steering.torque`
  (+ = right).
- `scs` — SDK vehicle space RH X-right/Y-up/Z-back: `(x, y, −z)`;
  heading counter-clockwise (negated), roll taken as counter-clockwise
  looking forward (negated); acceleration gravity-free; the page has no
  angular rates, and holds nothing past plugin revision 4 (no wheel
  arrays).
- `xplane` — position from X-Plane's local OpenGL frame as (x, y, −z);
  attitude and Q/P/R rates aerospace-standard, mapped direct; g-loads
  accelerometer-style with axial + forward and side + right (`flipAxial`,
  `flipSide`). Gear and engine layout arrive as datarefs: the session is
  redeclared with one wheel per gear and a drive point per engine (up to
  four), and again on an aircraft swap. Text datarefs (ICAO type, tail
  number) and failures are not read.
- `il2` — body axes assumed RH X-fwd/Y-up/Z-right: vectors `(z, y, x)`,
  rates `(ωz, −ωy, ωx)`; Euler direct; acceleration assumed gravity-free;
  telemetry record types 2, 3 and 7 are published raw (meaning
  unidentified).
- `dcs` — export-API body axes X-fwd/Y-up/Z-right: `(z, y, x)`, rates
  `(ωz, −ωy, ωx)`; heading/pitch/bank direct; `LoGetAccelerationUnits`
  treated as accelerometer-style g; the export-API field names and the
  angle-of-attack unit (assumed rad) are unverified against the sim's
  Export.lua.
- `condor` — attitude and rates assumed aerospace-standard; only the
  normal load factor is reported, so surge and sway read zero; keys
  without a standard channel are published raw as `condor.<key>`.
- `aceshigh` — axes per the game's flightdata.txt (x right, y up, z
  forward) map direct; yaw is documented + left (negated); velocity and
  acceleration taken as body-frame and the acceleration as gravity-free
  (`gravIncluded` to override).
- `flatout4` — Euler degrees assumed yaw + right, pitch + up, roll +
  right; no body dynamics until the acceleration group's key names and
  frame are confirmed from a live capture (its keys are published raw).
- `thecrew2` — Euler and rates assumed in the OGS senses, acceleration
  (lateral, longitudinal, vertical) taken as m/s² and gravity-free;
  position is published as float though one older reader treats it as
  u32.
- `rushofblood` — the quaternion's frame is undocumented: Euler taken as
  yaw about Z, pitch about Y, roll about X; speed and position are in
  game units.
- `pmr` — the frame is undocumented: `axes` (default `z,y,-x`) maps the
  local and world vectors and the quaternion; local acceleration taken as
  gravity-free; power as kW, temperatures as °C; the race-state packet
  maps only the fields whose layout is confirmed (vehicle id, player
  flag, vehicle and driver names); wheel order assumed FL, FR, RL, RR.
- `gt7` — `axes` (default `x,y,z`) maps the world vectors and quaternion;
  angular velocity taken as body rates, sway/heave/surge as gravity-free
  body acceleration in m/s² (type 1 packets: the velocity derivative);
  wheel speeds as rad/s; heartbeats go to the broadcast address unless
  `console` is set.
- `maniaplanet` — the header documents +x left, so vectors and the
  quaternion map as `(−x, y, z)`; no angular rates (kinematics only);
  wheel compression taken as range-max minus damper length.
- `falconbms` — sim NED feet mapped to OGS world (east, up, north) in m;
  attitude aerospace-standard radians, direct; the 512-byte RwrInfo blob
  and the render-to-texture rectangles are not mapped.
- `iracing` — car axes taken as x forward, y left, z up: body vectors
  `(−y, z, x)`, rates `(−PitchRate, −YawRate, RollRate)`, yaw negated;
  Lat/Long/VertAccel taken as accelerometer-style; the CarIdx* arrays
  (other cars) are not mapped; variables whose irsdk unit is unknown are
  published raw; `SteeringWheelTorque` negated for `ffb.steering.torque`
  (+ = right).
- `warthunder` — pose from the instruments (compass heading, artificial
  horizon pitch, horizon roll negated); only the load factor and roll rate
  feed body dynamics; instrument keys are published raw.
- `nolimits2` — the official demo client's frame is Y-up; `axes`
  (default `x,y,z`) maps position, quaternion and g-force, taken as
  accelerometer-style g; state bit 1 is "braking" in the protocol comment
  but "onboard" in the demo's printout, so it is published as is.
- `elite` — the offsets file gives no units: every entry is published
  raw; `motion` (off by default) takes Yaw/Pitch/Roll as radians and
  Sway/Heave/Surge as m/s².
- `kartkraft` — pitch/roll/yaw taken as the OGS rotation senses and the
  local acceleration (X forward, Y right, Z up) as gravity-free linear
  acceleration (`gravIncluded` to override).
- `srs` — Euler angles in degrees (pitch, roll, yaw in the `api` packet;
  yaw, pitch, roll in the plain block, `euler=rad` if it sends radians);
  sway/heave/surge taken as m/s² (`accUnit=g`) and gravity-free
  (`gravIncluded`); the two clients disagree on the `api` pitch/roll order,
  pitch first is used; rates are derived from the attitude change.
- `distance`, `newstargp`, `ironrebellion` — struct fields assumed 4
  bytes each (32-bit booleans); Euler degrees, signs unverified; angular
  rates assumed rad/s (`rates=deg`); the acceleration vectors have no
  documented frame and ride channels only.
- `aerofly` — angles are radians × 1000 and map direct (`flip*` to override);
  sway, heave (negated to up) and surge are taken as m/s² and gravity-free
  (`gravIncluded` to override); the speed units are unconfirmed; the process
  name `aerofly_fs_2` is assumed. Aerofly FS 4 is not covered.
- `gta5` — the script divides velocity change by milliseconds, so its accelerations
  are scaled by 1000 (`accScale`) and taken as gravity-free body acceleration;
  Rotation X/Y/Z taken as pitch/roll/heading with the heading negated
  (`flip*`); numbers are written in the player's culture, so a decimal-comma
  locale is not parsed.
- `squadrons` — the pointer chains are the final build's and unverified; pitch and
  roll taken as radians, yaw as a per-sample increment that is integrated,
  forward acceleration as surge in m/s² (all behind `motion`, off by default).
- `xwa` — `abs_yaw/pitch/roll` taken as degrees (`euler=rad`); the inertia
  values ride channels only.
- `fernbus` — `Rotation` taken as Unreal degrees; Speed and Steering
  published as sent.
- `msfs` — `PLANE PITCH DEGREES` taken as positive nose-down and
  `PLANE BANK DEGREES` as positive left-down (both negated), with
  `ROTATION VELOCITY BODY` / `ROTATION ACCELERATION BODY` X and Z negated
  to match; body axes taken as OGS's (x right, y up, z forward);
  `ACCELERATION BODY` assumed gravity-free (`gravIncluded` to override);
  control positions (`ctrl.*`, elevator trim excepted), wind vector
  components and the nose steer angle mapped direct; named points and engine offsets are in the
  aircraft's datum frame; a menu is detected as `CAMERA STATE` ≥ 11.

Per-axis escape hatches exist for live verification
(`--set flipYaw/flipPitch/flipRoll=true` flips an Euler axis *and* its
angular rate consistently). To verify with a real game:

1. Drive slowly in a straight line — surge should be forward (+z).
2. Brake gently — nose should dip (pitch), decelerate (−z surge).
3. Bank left — roll right-side-down sign check.
4. Sit stationary — dashboards should show ~1 g up (specific force
   includes gravity reaction); if a game reports gravity-free linear
   acceleration instead, note it in this file.

## Layout

| Path | Contents |
|---|---|
| `src/OgsTsBridge.Core` | The engine: `Forwarder` (hot path), `MmfForwarder` / `SimConnectForwarder` (shared-memory and SimConnect inputs), `OgsSession` (frame writer), `EngineHost` (control surface for GUI/console), `GameProcessWatcher`, `AutoSupervisor`, `UdpInputSocket`, `LatencyMeter`, `OgsMath`, `SimConnect/*` (native binding, library search), `Sources/*` |
| `lib/SimConnect` | Microsoft's SimConnect client library, copied next to both executables ([NOTICE](lib/SimConnect/NOTICE.md)) |
| `src/OgsTsBridge` | Console host (CLI, auto mode, pinned mode) |
| `src/OgsTsBridge.Gui` | WPF desktop shell over the engine |
| `OgsTelemetry/` | Vendored engine-agnostic core from [ogs-ts-dotnet] (envelope, UDP sender, units, generated schema) — `sync-core.ps1` refreshes it |
| `tests/OgsTsBridge.Tests/Vendored` | Capnp.Net readers from [ogs-ts-dotnet] and the conformance corpus from [OGS-Telemetry-Standard] (`conformance/`), test-only — `sync-core.ps1` refreshes them |
| `tests/OgsTsBridge.Tests` | xunit: Euler-convention locks, wire-level translation decode checks, and real-UDP loopback tests that forge legacy packets and assert the OGS-TS output (values *and* 1:1 cadence) |

## Adding a source

See **[docs/PLUGINS.md](docs/PLUGINS.md)** — the complete guide: the
format-not-game principle, the `ILegacySource` contract, a full UDP
example, the shared-memory variant, axis conventions, options, testing,
and registration.

## Development

```bash
dotnet build
dotnet test
dotnet run --project src/OgsTsBridge.Gui   # desktop app (Windows)
dotnet run --project src/OgsTsBridge -- run # headless engine
pwsh ./sync-core.ps1                         # re-vendor core + corpus from GitHub (-Ref / -StandardRef to pin)
```

## License

Source-available under the [PolyForm Shield License 1.0.0](LICENSE): you
can use, study, modify and share the code, and contributions are welcome,
but you can't use it to build a product that competes with OGS-TS Bridge,
including a free one. The OGS-TS core vendored from [ogs-ts-dotnet] stays
MIT licensed, as do the standard and its SDKs.

Wire compatibility follows the standard's evolution rules
(unknown fields/frame types are skipped by receivers).

[Common Channels Annex]: https://github.com/Open-Game-Standards/OGS-Telemetry-Standard/blob/main/CHANNELS.md
[MSFS sender reference]: https://github.com/Open-Game-Standards/OGS-Telemetry-Standard/blob/main/reference-msfs2024.md
[ogs-ts-dotnet]: https://github.com/Open-Game-Standards/ogs-ts-dotnet
[OGS-Telemetry-Standard]: https://github.com/Open-Game-Standards/OGS-Telemetry-Standard

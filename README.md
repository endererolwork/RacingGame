# RacingGame – Online Multiplayer Kart Racing (Unity)

Online multiplayer kart racing prototype built in Unity. It started as my master's thesis project
(Hacettepe University, Computer Animation and Game Technologies) and has since been reworked
around a server-authoritative netcode model.

<!-- TODO: add a 15-20 s gameplay GIF here: ![Gameplay](docs/gameplay.gif) -->

## Features

- **Arcade kart physics**: WheelColliders, drift with reduced tyre grip, downforce that grows with
  speed and sideways slip, weight transfer, banking and skid marks
- **Server-authoritative multiplayer** (Netcode for GameObjects)
  - Client-side prediction for the local kart, so steering feels instant at any ping
  - Server reconciliation: when the server disagrees, the client rewinds to the server state
    and replays its unacknowledged inputs
  - Physics stepped on the network tick (`Physics.Simulate`), so client and server move in
    the same fixed steps
  - Snapshot interpolation for other players' and AI karts, with short extrapolation on packet loss
  - Redundant input packets over an unreliable channel (each packet carries the last 4 inputs)
  - Quantized input (2 bytes for the stick) and server-side input validation
  - Connection approval: each player gets a free grid slot, the race refuses players when full
- **AI opponents** run only on the server: they follow circuit waypoints, brake and drift into
  corners and counter-steer out of spins
- Works offline too: without a NetworkManager in the scene the same karts drive locally
- On-screen network stats (role, RTT, tick, number of corrections)
- 4 stylized low-poly tracks, Cinemachine camera, Input System (keyboard and gamepad)

## Tech

| | |
|---|---|
| Engine | Unity 2022.3.9f1 (LTS) |
| Networking | Netcode for GameObjects 1.4, Unity Transport |
| Other | Cinemachine 2.9, Input System 1.7 |

## How the netcode works

```
            owning client                                 server
 ┌──────────────────────────────┐            ┌──────────────────────────────┐
 │ tick N: read input           │  inputs    │ ServerInputBuffer            │
 │   → KartMotor.Simulate       │ ─────────► │   one input per tick         │
 │   → Physics.Simulate         │ (last 4,   │   → KartMotor.Simulate       │
 │   → remember input + state   │ unreliable)│   → Physics.Simulate         │
 │                              │            │                              │
 │ ClientPrediction             │  state     │ send state                   │
 │   predicted ≠ server?        │ ◄───────── │   (tagged with input tick)   │
 │   → rewind + replay inputs   │            │                              │
 └──────────────────────────────┘            └──────────────┬───────────────┘
                                                            │ snapshots
                                             ┌──────────────▼───────────────┐
                                             │ other clients                │
                                             │ SnapshotInterpolator draws   │
                                             │ the kart ~100 ms in the past │
                                             └──────────────────────────────┘
```

| Class | Job |
|---|---|
| `CarController` | Kart component: tuning values, wires the parts below, RPCs |
| `KartMotor` | Driving model. No hidden state, so the same input gives the same result on replay |
| `KartSimulation` | Steps physics on every Netcode tick: reconcile → apply inputs → `Physics.Simulate` → record |
| `ClientPrediction` | Input and state history for the local kart, decides when to correct |
| `ServerInputBuffer` | Per-client input queue on the server: drops duplicates, limits latency, repeats the last input when starved |
| `SnapshotInterpolator` | Buffers server snapshots and blends between them |
| `IDrive` / `ITickedDrive` | Anything that can drive a kart: `InputReader` (player) or `AIInput` (AI) |
| `KartSpawner` / `AIKartBuilder` | Grid slots, connection approval, AI spawning |

## How to run

1. Clone the repo and open it with **Unity 2022.3.9f1** (or a later 2022.3 LTS).
2. Open `Assets/Scenes/Level1.unity` and press Play.
3. Click **Host**. AI karts fill the grid slots that are not reserved for players.
4. For a second player, make a build (File > Build and Run) and click **Client** in it.

To test a bad connection, set *NetworkManager > Unity Transport > Debug Simulator*
(for example 100 ms delay, 20 ms jitter, 3% drop) and watch the corrections counter.

### Controls

| Action | Keyboard | Gamepad |
|---|---|---|
| Accelerate / reverse | W / S or ↑ / ↓ | Left stick |
| Steer | A / D or ← / → | Left stick |
| Brake / drift | Space | South button (A / Cross) |

## Roadmap

- [ ] Lobby + Relay: join with a code, no IP needed (packages are already in the project)
- [ ] Race loop: countdown, laps, checkpoints, live positions, results screen
- [ ] Visual smoothing of corrections for the local kart
- [ ] Rotation compression and delta-compressed snapshots
- [ ] Edit Mode tests for the netcode classes

## Art assets

Modular Karts Pack, Simple Racer, Cartoon Low Poly Trees and Racing Game UI Pack from the Unity Asset Store.

## Author

Ender Erol, Unity / XR developer

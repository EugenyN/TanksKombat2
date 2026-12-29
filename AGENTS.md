# AGENTS.md

Guidance for AI assistants (and humans) working in this repository.

## 1. Project Overview

- **Goal**: R&D project exploring Unity NetCode in a competitive multiplayer game with fast-paced gameplay.
- **Genre / style**: 2D retro pixel-art (NES/SNES era) tank battles.
- **Language**: English — everywhere. Code, identifiers, comments and documentation.

## 2. Environment & Platforms

- **Engine and core packages**: Unity 6000.7, URP 17.7, Entities 6.7, NetCode 7.3, Unity Services Multiplayer (Relay and Direct Connection).
- **Platforms**: Windows Self-Hosted (primary platform), Android Self-Hosted, Linux Self-Hosted (eg. Steam Deck), Windows Dedicated Server

## 3. Directory Layout

```
Assets/
  Audio/                  game SFX/music (ogg/mp3)
  Configs/                MapSizesConfig.asset, TileSetConfig.asset (shared data assets)
  Font/                   PressStart2P (retro font)
  Maps/                   CustomMapConfig assets (custom maps)
  Materials/              .mat assets + Shaders/
    Shaders/TiledAtlasUnlit.shader   custom URP Unlit sprite/tile shader
  Prefabs/                gameplay + UI prefabs (Tank, Bullet, Bonus, Wall, ...)
  Scenes/                 Frontend.unity, GameScene.unity (+ SubScene/)
  Settings/               Build Profiles/
  TextMesh Pro/           TMP Essential Resources (Settings, default font, shaders) — committed, required.
  Textures/               source textures (gameplay sprites)
    UI/                   UI textures + status_icons SpriteAtlas (+ OnScreenControls/)
  Default.globalconfig    NetCode source-generator global config (write_files_to_disk, logging, timing)
  Scripts/
    Bootstrap/            GameBootstrap, CLI utils, ClientServerBootstrap override
    Shared/               code built into BOTH client and server worlds
    Client/               client-only code (input, presentation, UI, audio, camera)
    Server/               server-only code (spawning, bots, match state, level)
    Authoring/            editor-time authoring/baking (+ Client/, Server/ subfolders)
    MapEditor/            custom map editor (EditorWindow, Editor-only assembly)
    NetCodeGen/           NetCode source-generator templates + user-defined types
  Tests/
    EditMode/             PureLogicTests (helpers/config/CLI logic) + SystemTests (fake worlds)
    PlayMode/             end-to-end tests (HostedGameTests, DiagTests, PlayModeGame helper)
```

Never touch generated/cache folders: `Library/`, `Temp/`, `Obj/`, `UserSettings/`, `SceneDependencyCache/`.

## 4. Assembly & World Architecture

Each major folder is its own assembly via `.asmdef`. NetCode creates separate
**Client world** and **Server world** (plus a thin Local world in Frontend); code is
filtered into them by `defineConstraints`:

| Assembly                      | defineConstraints            | Purpose                                                  |
|-------------------------------|------------------------------|----------------------------------------------------------|
| `TanksKombat2.Shared`         | —                            | Shared simulation: components, systems, RPCs, helpers.   |
| `TanksKombat2.Client`         | `!UNITY_SERVER \|\| UNITY_EDITOR` | Client-only: input, presentation, UI, camera, audio. |
| `TanksKombat2.Server`         | `!UNITY_CLIENT`              | Server-only: spawn, match flow, bots, level loading.     |
| `TanksKombat2.Authoring`      | `UNITY_EDITOR`               | Editor authoring/baking components.                      |
| `TanksKombat2.Client.Authoring` | (client)                   | Client-side authoring.                                   |
| `TanksKombat2.Server.Authoring` | (server)                   | Server-side authoring.                                   |
| `TanksKombat2.MapEditor`      | (Editor platform)            | Custom map editor: `EditorWindow`, read-only inspector.  |
| `TanksKombat2.Bootstrap`      | —                            | `ClientServerBootstrap` override + CLI parsing.          |
| `TanksKombat2.Tests.EditMode` | `UNITY_INCLUDE_TESTS` (Editor) | EditMode test suite (pure logic + system tests).       |
| `TanksKombat2.Tests.PlayMode` | `UNITY_INCLUDE_TESTS`        | PlayMode test suite (end-to-end hosted game).            |

## 5. Rendering

- All tiles & sprites use the custom URP Unlit shader `TanksKombat2/TiledAtlasUnlit`
  (`Assets/Materials/Shaders/TiledAtlasUnlit.shader`) with atlas-frame selection
  (`_Columns`/`_Rows`/`_Frame`) and DOTS-instancing support.
- Sprite animation is driven per-entity via the `_Frame` material property
  (`SpriteAnimationSystem`, `MaterialPropertyFrame`, `PlayAnimation`).
- Orthographic camera with fixed logical resolution 864×480 (18:10) and
  32 units per tile, enforced by `FixedAspectCamera`.

## 6. ECS & NetCode Conventions

- Default to `ISystem` (`partial struct`, `[BurstCompile]`, `IJobEntity`) for all
  simulation & presentation systems. Use **`SystemBase`** (partial class) only for
  managed code or service-consumed systems (`World.GetExistingSystemManaged<>` — UI, audio, camera).
- **No managed components.** Don't create class-based `IComponentData`, don't use
  `SystemAPI.ManagedAPI` / `AddComponentObject`. Store a `UnityObjectRef<T>` field in a normal
  unmanaged struct, fill it in a Baker via implicit conversion, dereference via `.Value` —
  see `ServerMapSizesComponent` / `AudioSettingsData` and `ServerLevelLoadSystem` for usage.
- **Naming**: systems → `*System`, components → `*Component`, tags → `*Tag`.
  RPCs / commands / events live in `Shared/Gameplay/Commands` and `Shared/Gameplay/Components`.
- **Comments**: every system and component gets a 1–2 line `//` header describing what it does
  (note the owner — server authority, client presentation, shared prediction — where non-obvious).
  Comments and `Debug.Log`/error messages must be in English.
- **Update groups**: shared, predicted gameplay systems declare
  `[UpdateInGroup(typeof(PredictedSimulationSystemGroup))]` (see `TankMovementSystem`).
- **Helpers** (re-use, don't reinvent): `LevelHelper`, `CollisionWorld`, `GameUtils`,
  `PlayerScoreHelper` — all in `Shared/Gameplay/Helpers`.

**Level data:**
- `LevelDataComponent` holds only `int2 Size` and a `BlobAssetReference<LevelData>` (tiles +
  reachable cells live in the blob). Build it with `LevelHelper.BuildLevelData`, read tiles
  through `LevelHelper.GetTile`, free it with `LevelHelper.DisposeLevel`. Whoever builds a
  level owns its blob (`ServerLevelLoadSystem`, `ClientLevelLoadSystem`).
- A `BlobArray`/`BlobPtr` offset is relative to the field itself, so a copy of one still points
  into the blob — the hazard is the blob's lifetime: every copy (and every `LevelDataComponent`)
  is dangling once the owner frees the blob. Never declare a `BlobArray` as a field outside a
  blob (`[MayOnlyLiveInBlobStorage]`); read blob data through `ref` where you can.
- Cave maps are generated by the shared, deterministic `MapGenerator`: the server sends
  `LoadLevelRpc` with the generation parameters (seed resolved) or the `CustomMap`, plus a
  checksum; every client rebuilds the same level itself.

## 7. Network Architecture

- **Model**: authoritative server with **client-side prediction**.
  - Clients send **input** to the server and continuously receive a **world snapshot**;
    on receipt they perform **world reconciliation** (rollback/replay as needed).
  - Clients and server also exchange **RPCs** for discrete events (join, ready, shoot,
    hit, bonus, disconnect — see `Shared/Gameplay/Commands`).
- **Server topologies supported**: both **self-hosted** (a player hosts client + server
  in one process) and **dedicated server** (`Windows Server` build profile).
- **Host world modes**: the self-host default is the **single-world host** one `HostWorld`
  acts as both client and server, a fake `LocalConnection` represents the host player,
  there is no IPC self-connect and no approval round trip for the host (see
  `Docs/connection-flow.md`). The **binary worlds** model (`ClientWorld` + `ServerWorld`
  joined over IPC) remains available via the same config; client code already keys off 
  the `LocalConnection` singleton, so both modes work.
- **Connection types** (selected at runtime via `GameSettings.ConnectionMode`):
  1. **Direct IP** — connect to a host by IP address + port (default port **7979**).
  2. **Unity Relay** — routed through **Unity Multiplayer Services** + **Unity Relay**.
- **Host migration**: not implemented — scaffolding exists (`HostMigrationSystem`) but
  the feature is disabled / unfinished; do not assume it works.

## 8. Scenes & Bootstrap

The project has two entry scenes, both launchable from the Editor Play button:

- **`Assets/Scenes/Frontend.unity`** — main menu flow. `GameBootstrap` detects the
  `Frontend` scene name and creates **only the Local world**; connection is started manually
  from the menu (`ConnectionManager`).
- **`Assets/Scenes/GameScene.unity`** (+ `SubScene/GameEntityScene.unity` for baking) —
  quick-start: bootstrap runs `CreateDefaultClientServerWorlds()` with auto-connect on port 7979.

Runtime behavior is dispatched in `GameBootstrap.Initialize()` based on the active scene name.
The port can be overridden on a build via the `-port <n>` command-line argument (`CommandLineUtils`).

## 9. Testing

Tests live in `Assets/Tests/` (`TanksKombat2.Tests.EditMode` / `.PlayMode` assemblies,
gated by `UNITY_INCLUDE_TESTS` — never shipped in builds). Where to put new tests:

- `EditMode/PureLogicTests/` — pure logic: helpers, config parsing, CLI args, enums.
- `EditMode/SystemTests/` — gameplay systems in fake worlds; use the existing
  `SystemTestWorld` / `PredictedGameplayWorld` / `TestLevelBuilder` helpers.
- `PlayMode/` — end-to-end tests with real client/server/host worlds
  (`HostedGameTests`, diagnostics in `DiagTests`, shared setup in `PlayModeGame`).

Add a test for new shared-simulation logic where practical.

**Run tests from CLI**: `unity test . --mode EditMode` / `unity test . --mode PlayMode`
(`--filter "Namespace.Test"` to narrow, `--output <path>` for the NUnit report).

## 10. Build & Run

The project builds with the **Unity CLI** (`unity`, install: `irm https://unity.com/install.ps1 | iex` on Windows).
Build Profiles live in `Assets/Settings/Build Profiles/` (see `unity build --list-profiles .`).
`--output` is the **executable/artifact file path** (not a folder), so each platform gets its
own folder under `Build/` and the executable is named `TanksKombat2`:

- **Client (Windows Self-Hosted)**: `unity build . --profile "Windows Self-Hosted" --output ./Build/TanksKombat2_Windows/TanksKombat2.exe`
- **Dedicated Server (Windows)**: `unity build . --profile "Windows Server" --output ./Build/TanksKombat2_WindowsServer/TanksKombat2.exe`
- **Linux Self-Hosted**: `unity build . --profile "Linux Self-Hosted" --output ./Build/TanksKombat2_Linux/TanksKombat2.x86_64`
- **Android Self-Hosted**: `unity build . --profile "Android Self-Hosted" --output ./Build/TanksKombat2_Android/TanksKombat2.apk`
  (signing: `--android-debug-key` for verification builds, keystore flags for release).

## 11. Git Conventions

- Commit messages: free-form (e.g. `Tanks WIP`, `PlayerReady logic, build configs`).
- Never commit unless the user explicitly asks for it. Making changes in the
  working tree is fine, but `git commit` (and push) happens only on an explicit request.

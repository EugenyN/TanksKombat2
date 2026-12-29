using TanksKombat2.Shared;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Netcode;
using Unity.Transforms;
using UnityEngine;

namespace TanksKombat2.Client
{
    // Client presentation: fits the main camera to the loaded level, which is seen through the window of
    // FixedAspectCamera. The window follows the local player's tank: it scrolls only once the tank leaves
    // the dead zone and never past the level edge, so a level that fits the window stays centred. While the
    // player has no tank (lobby spectator, destroyed) the window follows another tank instead. +/- and the
    // mouse wheel switch between the zoom levels of CameraConfig.
    [WorldSystemFilter(WorldSystemFilterFlags.Presentation)]
    [UpdateInGroup(typeof(PresentationSystemGroup), OrderLast = true)]
    public partial class FixedAspectCameraSystem : SystemBase
    {
        private CameraFollow _follow;
        private Entity _followedTank;
        private EntityQuery _tanksQuery;
        private int _zoomIndex = -1;

        protected override void OnCreate()
        {
            _tanksQuery = GetEntityQuery(ComponentType.ReadOnly<TankStateComponent>(), ComponentType.ReadOnly<LocalTransform>());
        }

        protected override void OnUpdate()
        {
            if (!SystemAPI.TryGetSingleton<ClientSettingsComponent>(out var clientSettings))
                return;

            var camera = Camera.main != null ? Camera.main.GetComponent<FixedAspectCamera>() : null;
            if (camera == null)
                return;

            var cameraConfig = clientSettings.CameraConfig.Value;

            foreach (var (levelData, matchConfig) in SystemAPI
                         .Query<RefRO<LevelDataComponent>, RefRO<MatchConfigComponent>>()
                         .WithChangeFilter<LevelDataComponent>())
            {
                var levelSize = levelData.ValueRO.Size;
                var defaultZoomIndex = 0;
                if (cameraConfig.DefaultZoomIndices.TryGetValue(matchConfig.ValueRO.MapSizePreset, out var index))
                    defaultZoomIndex = index;
                defaultZoomIndex = math.clamp(defaultZoomIndex, 0, cameraConfig.ZoomLevels.Length - 1);

                // Level changed -> fit the camera to it and to its default zoom.
                camera.SetLevel(levelSize, cameraConfig.ZoomLevels[defaultZoomIndex]);
                _zoomIndex = defaultZoomIndex;

                // The window starts on the level centre and jumps to a tank as soon as there is one.
                _follow.Snap((float2)levelSize * 0.5f, camera.WindowSize, levelSize);
                _followedTank = Entity.Null;
                camera.SetWorldPosition(_follow.Centre);
            }

            // Nothing to scroll over before the first level is loaded.
            var size = camera.LevelSize;
            if (size.x == 0)
                return;

            var hasTank = TryGetLocalTank(out var tank, out var position);
            if (!hasTank)
                hasTank = TryGetStandInTank(out tank, out position);

            if (hasTank && tank != _followedTank)
            {
                // A tank that just (re)spawned or was just picked somewhere else: jump to it instead of gliding
                // across the level.
                _follow.Snap(position, camera.WindowSize, size);
                _followedTank = tank;
                camera.SetWorldPosition(_follow.Centre);
            }

            if (GameInput.IsPlayerInputAllowed)
                ApplyZoom(camera, cameraConfig, hasTank, position, size);

            // Without any tank (the lobby) the window stays where it is.
            if (!hasTank)
                return;

            var deadZoneIndex = math.clamp(_zoomIndex, 0, cameraConfig.DeadZoneCells.Length - 1);
            var deadZoneCells = cameraConfig.DeadZoneCells[deadZoneIndex];
            var centre = _follow.Step(position, camera.WindowSize, new float2(deadZoneCells.x, deadZoneCells.y), size,
                camera.UnitsPerPixel, camera.FollowSmoothing, SystemAPI.Time.DeltaTime);
            camera.SetWorldPosition(centre);
        }

        // Switches the camera to the next/previous zoom level for this frame's zoom input, keeping the
        // followed tank at the same screen position.
        private void ApplyZoom(FixedAspectCamera camera, CameraConfig cameraConfig, bool hasTank, float2 tankPosition,
            int2 levelSize)
        {
            var delta = ReadZoomDelta();
            if (delta == 0)
                return;

            var levels = cameraConfig.ZoomLevels;
            if (_zoomIndex < 0)
                _zoomIndex = CameraZoom.NearestIndex(levels, camera.PixelsPerTile);

            var nextIndex = CameraZoom.Step(_zoomIndex, delta, levels.Length);
            if (nextIndex == _zoomIndex)
                return;

            var oldPixelsPerTile = camera.PixelsPerTile;
            var newPixelsPerTile = levels[nextIndex];
            var centre = hasTank
                ? CameraZoom.KeepScreenPosition(_follow.Centre, tankPosition, oldPixelsPerTile, newPixelsPerTile)
                : _follow.Centre;

            _zoomIndex = nextIndex;
            camera.SetZoom(newPixelsPerTile);
            _follow.MoveTo(centre, camera.WindowSize, levelSize);
            camera.SetWorldPosition(_follow.Centre);
        }

        // One zoom step per frame from the Player input map (disabled while UI blocks player input):
        // + / numpad + zoom in, - / numpad - zoom out, wheel up zooms in and wheel down zooms out.
        private static int ReadZoomDelta()
        {
            var player = GameInput.Actions.Player;
            var delta = 0;

            if (player.ZoomIn.WasPressedThisFrame())
                delta++;
            if (player.ZoomOut.WasPressedThisFrame())
                delta--;

            var scroll = player.ZoomScroll.ReadValue<Vector2>().y;
            if (scroll > 0f)
                delta++;
            else if (scroll < 0f)
                delta--;

            return math.clamp(delta, -1, 1);
        }

        // The local player's tank, as NetCode marks it (GhostOwnerIsLocal, kept current every tick).
        private bool TryGetLocalTank(out Entity tank, out float2 position)
        {
            foreach (var (transform, entity) in SystemAPI.Query<RefRO<LocalTransform>>()
                         .WithAll<TankStateComponent, GhostOwnerIsLocal>()
                         .WithEntityAccess())
            {
                tank = entity;
                position = transform.ValueRO.Position.xy;
                return true;
            }

            tank = Entity.Null;
            position = default;
            return false;
        }

        // Another tank for a player without one of their own, which one being CameraFollow.PickStandIn's decision.
        // False when there is no tank at all.
        private bool TryGetStandInTank(out Entity tank, out float2 position)
        {
            using var tanks = _tanksQuery.ToEntityArray(Allocator.Temp);
            using var transforms = _tanksQuery.ToComponentDataArray<LocalTransform>(Allocator.Temp);

            var picked = CameraFollow.PickStandIn(_followedTank, _follow.Centre, tanks, transforms);
            tank = picked >= 0 ? tanks[picked] : Entity.Null;
            position = picked >= 0 ? transforms[picked].Position.xy : default;
            return picked >= 0;
        }
    }
}

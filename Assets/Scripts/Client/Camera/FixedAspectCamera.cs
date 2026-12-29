using Unity.Mathematics;
using UnityEngine;

namespace TanksKombat2.Client
{
    // Client MonoBehaviour: fits the camera to the fixed 864x480 (18:10) logical resolution, letterboxed into
    // the screen. Every level is seen through a window as large as a single-screen map, the same whatever the
    // size of its tiles: the main camera renders only the window, a background camera behind it clears the
    // rest of the screen in the clear colour, and FixedAspectCameraSystem scrolls the window over the level.
    [RequireComponent(typeof(Camera))]
    public class FixedAspectCamera : MonoBehaviour
    {
        [SerializeField] private float _targetWidth = 864;
        [SerializeField] private float _targetHeight = 480;
        [SerializeField] private float _depthZ = 0f;

        // Logical pixels per tile at the current zoom; FixedAspectCameraSystem sets the tile size of the
        // loaded level and changes it when the player zooms.
        [SerializeField] private float _spriteSize = 32;

        [Tooltip("Size of the window into a level, in logical pixels: where a single-screen map sits, whatever the size of its tiles.")]
        [SerializeField] private Vector2Int _windowSize = new Vector2Int(608, 416);

        [Tooltip("Time constant, in seconds, of the window easing to its target position.")]
        [SerializeField] private float _followSmoothing = 0.05f;

        private Camera _camera;
        private Vector2Int _screenSize;

        // The size, in tiles, of the level the camera looks at.
        public int2 LevelSize { get; private set; }

        // Logical pixels per tile at the current zoom (larger = closer).
        public float PixelsPerTile => _spriteSize;

        // One logical pixel in world units (a tile is one).
        public float UnitsPerPixel => 1f / Mathf.Max(1f, _spriteSize);

        // The window in logical pixels: the same whatever the tile size.
        public Vector2Int WindowSizePixels => _windowSize;

        // The window in world units: its size in logical pixels, so it takes fewer tiles the larger the tiles
        // of the level are (38x26 tiles at 16 pixels, 19x13 at 32).
        public float2 WindowSize => new float2(_windowSize.x, _windowSize.y) * UnitsPerPixel;

        public float FollowSmoothing => _followSmoothing;

        private void Awake()
        {
            _camera = GetComponent<Camera>();
        }

        private void OnEnable()
        {
            UpdateCamera();
        }

        private void Update()
        {
            // A resized screen means another letterbox.
            if (Screen.width == _screenSize.x && Screen.height == _screenSize.y)
                return;

            UpdateCamera();
        }

        // Fits the camera to a level of the given size whose tiles are spriteSize pixels at the default
        // zoom. The level is seen through the window, which the caller scrolls over it with SetWorldPosition.
        public void SetLevel(int2 size, float spriteSize)
        {
            LevelSize = size;
            SetZoom(spriteSize);
        }

        // Changes the zoom to the given logical pixels per tile: the window keeps its place on the screen
        // and only shows more or fewer tiles of the level.
        public void SetZoom(float pixelsPerTile)
        {
            _spriteSize = pixelsPerTile;
            UpdateCamera();
        }

        // Where the camera looks, in world units.
        public void SetWorldPosition(float2 position)
        {
            transform.position = new Vector3(position.x, position.y, _depthZ);
        }

        // Applies everything to the cameras: the main one shows the window inside the logical screen.
        private void UpdateCamera()
        {
            _screenSize = new Vector2Int(Screen.width, Screen.height);
            var frame = ComputeFrameRect();

            // The window takes the same part of the frame whatever the tile size.
            var window = new Vector2(
                frame.width * (_windowSize.x / _targetWidth),
                frame.height * (_windowSize.y / _targetHeight));
            _camera.rect = new Rect(frame.center - window * 0.5f, window);
            _camera.orthographicSize = WindowSize.y * 0.5f;
        }

        // The logical screen, letterboxed into the real one: the largest centred rectangle of its aspect ratio.
        private Rect ComputeFrameRect()
        {
            float targetAspect = _targetWidth / _targetHeight;
            float screenAspect = (float)Screen.width / Screen.height;

            // A wider screen gets bars at the sides, a taller one above and below.
            if (screenAspect > targetAspect)
            {
                var width = targetAspect / screenAspect;
                return new Rect(0.5f - width * 0.5f, 0f, width, 1f);
            }

            var height = screenAspect / targetAspect;
            return new Rect(0f, 0.5f - height * 0.5f, 1f, height);
        }
    }
}

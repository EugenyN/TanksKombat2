using System;

namespace TanksKombat2.Shared
{
    // Classification of the map types: the built-in caves are generated (server and clients alike), every
    // other map type plays one of the custom maps baked into CustomMapsComponent.
    public static class MapTypeExtensions
    {
        public static bool IsGeneratedCave(this MapType mapType)
        {
            return mapType is MapType.SmallCave or MapType.LargeCave or MapType.ExtraLargeCave or MapType.RoyalCave;
        }

        // The size preset a cave map is generated at.
        public static MapSizePreset CaveSizePreset(this MapType mapType)
        {
            return mapType switch
            {
                MapType.SmallCave => MapSizePreset.Small,
                MapType.LargeCave => MapSizePreset.Large,
                MapType.ExtraLargeCave => MapSizePreset.ExtraLarge,
                MapType.RoyalCave => MapSizePreset.Royal,
                _ => throw new ArgumentOutOfRangeException(nameof(mapType), mapType, "Not a cave map.")
            };
        }
    }
}

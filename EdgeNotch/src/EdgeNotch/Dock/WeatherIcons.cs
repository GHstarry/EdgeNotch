using System.Collections.Generic;
using System.Windows.Media;
using EdgeNotch.Services;

namespace EdgeNotch.Dock
{
    /// <summary>
    /// Stroke-drawn weather icons on a 24x24 canvas. Segoe Fluent only ships a sun and a
    /// cloud -- rain, snow, storm and fog are all missing -- so these are drawn to keep the
    /// set visually consistent with the font's line-icon weight.
    /// </summary>
    internal static class WeatherIcons
    {
        private const string Sun =
            "M 8.5,12 A 3.5,3.5 0 1,1 15.5,12 A 3.5,3.5 0 1,1 8.5,12 Z " +
            "M12,2.6 V4.6 M12,19.4 V21.4 M2.6,12 H4.6 M19.4,12 H21.4 " +
            "M5.5,5.5 L6.9,6.9 M17.1,17.1 L18.5,18.5 M18.5,5.5 L17.1,6.9 M6.9,17.1 L5.5,18.5";

        private const string CloudHigh =
            "M7.4,16.6 A3.6,3.6 0 0,1 7.8,9.4 A5.2,5.2 0 0,1 17.6,10.6 A3.1,3.1 0 0,1 17.2,16.6 Z";

        private const string CloudCentred =
            "M7.4,18 A3.6,3.6 0 0,1 7.8,10.8 A5.2,5.2 0 0,1 17.6,12 A3.1,3.1 0 0,1 17.2,18 Z";

        private static readonly Dictionary<WeatherKind, Geometry> Cache = new();

        private static string PathFor(WeatherKind kind) => kind switch
        {
            WeatherKind.Clear => Sun,
            WeatherKind.Cloudy => CloudCentred,
            WeatherKind.Rain => CloudHigh + " M9,18.6 L8,21.4 M13,18.6 L12,21.4 M17,18.6 L16,21.4",
            WeatherKind.Snow => CloudHigh + " M8.6,19.6 L8.6,19.7 M12.4,19.6 L12.4,19.7 " +
                                "M16.2,19.6 L16.2,19.7 M10.5,21.6 L10.5,21.7 M14.3,21.6 L14.3,21.7",
            WeatherKind.Storm => CloudHigh + " M13.4,18 L10.4,21.4 L12.8,21.4 L11.4,23.6",
            WeatherKind.Fog => "M4.5,9.5 H19.5 M3.5,13 H20.5 M6,16.5 H18 M8,20 H16",
            _ => CloudCentred
        };

        public static Geometry For(WeatherKind kind)
        {
            if (Cache.TryGetValue(kind, out var cached)) return cached;

            var geometry = Geometry.Parse(PathFor(kind));
            geometry.Freeze();
            Cache[kind] = geometry;
            return geometry;
        }
    }
}

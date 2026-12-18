using System.Collections.Immutable;

namespace SimEngine.Game.Weather;

public static class EarthExamples
{
    // JMA ClimatView 1991-2020 station normals, January through December (tenths of C and mm).
    public static ImmutableArray<WeatherRegion> Regions { get; } =
    [
        new("Bergen", [
            new(26, 2530), new(23, 2080), new(38, 2071), new(71, 1389), new(105, 1088), new(135, 1272),
            new(155, 1594), new(154, 2060), new(126, 2533), new(87, 2594), new(53, 2777), new(31, 2900),
        ], AtlanticExposurePercent: 80, LongitudeE6: 5_330_000, LatitudeE6: 60_370_000, Surface: ThermalSurface.Coast),
        new("Oslo", [
            new(-23, 575), new(-20, 461), new(13, 436), new(61, 499), new(114, 601), new(152, 797),
            new(176, 861), new(164, 1039), new(120, 808), new(65, 941), new(21, 837), new(-14, 537),
        ], UpwindIndex: 0, RidgeBlockPercent: 70, AtlanticExposurePercent: 20,
            LongitudeE6: 10_720_000, LatitudeE6: 59_930_000, Surface: ThermalSurface.Forest),
        new("Bangkok", [
            new(276, 242), new(287, 194), new(298, 536), new(308, 927), new(305, 2154), new(298, 2099),
            new(293, 1829), new(291, 2120), new(287, 3436), new(285, 3040), new(284, 465), new(274, 135),
        ], Monsoon: true, LongitudeE6: 100_550_000, LatitudeE6: 13_720_000),
        new("Singapore", [
            new(268, 2210), new(273, 1049), new(279, 1511), new(282, 1640), new(286, 1643), new(285, 1365),
            new(282, 1449), new(281, 1488), new(280, 1334), new(279, 1665), new(272, 2542), new(268, 3331),
        ], Monsoon: true, LongitudeE6: 103_980_000, LatitudeE6: 1_370_000, Surface: ThermalSurface.Coast),
        new("New Orleans", [
            new(122, 1316), new(143, 1039), new(175, 1111), new(209, 1316), new(249, 1425), new(277, 1935),
            new(286, 1689), new(286, 1798), new(269, 1324), new(223, 938), new(167, 984), new(135, 1040),
        ], LouisianaCoast: true, LongitudeE6: -90_250_000, LatitudeE6: 29_980_000, Surface: ThermalSurface.Coast),
    ];
}

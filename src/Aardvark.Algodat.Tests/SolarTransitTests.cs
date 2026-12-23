using Aardvark.Base;
using NUnit.Framework;
using System;

namespace Aardvark.Physics.Sky
{
    [TestFixture]
    public class SolarTransitTests
    {
        private const double Second = 1.0 / 86400;
        private static readonly double[] Longitudes = { 120, -120, 0, 180, -180, 90, -90, 16.37, -74 };
        private static readonly DateTime[] Dates =
        {
            new DateTime(2024, 3, 20), new DateTime(2024, 6, 21),
            new DateTime(2024, 9, 22), new DateTime(2024, 12, 21),
            new DateTime(2000, 2, 11), new DateTime(2021, 11, 3),
            new DateTime(9999, 4, 16) // large correction to the mean cycle far from J2000
        };

        // Scan independently of the cycle estimate. Only rising zero crossings are
        // transits: the jump from +180 to -180 degrees is not a root.
        private static (double Before, double After) Bracket(double jd, double longitude)
        {
            var before = double.NaN;
            for (var start = jd - 1.25; start < jd + 1.25; start += 0.25)
            {
                var lo = start;
                var hi = start + 0.25;
                if (!(SunPosition.HourAngleDeg(lo, longitude) <= 0 && SunPosition.HourAngleDeg(hi, longitude) > 0))
                    continue;

                for (int i = 0; i < 32; i++)
                {
                    var mid = (lo + hi) / 2;
                    if (SunPosition.HourAngleDeg(mid, longitude) < 0) lo = mid;
                    else hi = mid;
                }

                var root = (lo + hi) / 2;
                Assert.That(Math.Abs(SunPosition.HourAngleDeg(root, longitude)) < 1e-6, Is.True,
                    $"jd={jd:R}, longitude={longitude}, root={root:R}");
                if (root <= jd) before = root;
                else if (double.IsFinite(before)) return (before, root);
            }
            throw new AssertionException($"Missing transit bracket: jd={jd:R}, longitude={longitude}");
        }

        private static double NearestRoot(double jd, double longitude)
        {
            var (before, after) = Bracket(jd, longitude);
            return jd - before < after - jd ? before : after;
        }

        [Test]
        public void TransitIsNearestHourAngleCrossingAtDifferentUtcHours()
        {
            foreach (var date in Dates)
            foreach (var longitude in Longitudes)
            foreach (var minute in new[] { 0, 1, 240, 360, 480, 720, 960, 1080, 1200, 1439 })
            {
                var utc = date.AddMinutes(minute);
                var jd = utc.ComputeJulianDay();
                Assert.That(SunPosition.SolarTransit(jd, longitude), Is.EqualTo(NearestRoot(jd, longitude)).Within(Second),
                    $"UTC={utc:s}, longitude={longitude}");
            }
        }

        [Test]
        public void SelectionSwitchesAtTheMidpointOfSuccessiveTransits()
        {
            foreach (var date in Dates)
            foreach (var longitude in Longitudes)
            {
                var (before, after) = Bracket(date.ComputeJulianDay(), longitude);
                var midpoint = (before + after) / 2;
                foreach (var offset in new[] { -0.001, 0.001 })
                {
                    var jd = midpoint + offset * Second;
                    var expected = offset < 0 ? before : after;
                    Assert.That(SunPosition.SolarTransit(jd, longitude), Is.EqualTo(expected).Within(Second),
                        $"longitude={longitude}, roots={before:R}/{after:R}, offset={offset}s");
                }
            }
        }

        [Test]
        public void RiseSetAndTwilightUseNearestNoonEvenWhenPolarEventsAreAbsent()
        {
            foreach (var month in new[] { 6, 12 })
            foreach (var hour in new[] { 0, 12 })
            foreach (var longitude in new[] { 120.0, -120.0, 0.0 })
            foreach (var latitude in new[] { 48.0, 89.0, -89.0 })
            {
                var utc = new DateTime(2024, month, 21, hour, 0, 0, DateTimeKind.Utc);
                var jd = utc.ComputeJulianDay();
                var context = $"UTC={utc:s}, longitude={longitude}, latitude={latitude}";
                var (rise, noon, set) = SunPosition.SunRiseAndSet(jd, longitude, latitude);
                var times = SunPosition.GetTwilightTimes(jd, longitude, latitude);
                Assert.That(noon, Is.EqualTo(NearestRoot(jd, longitude)).Within(Second), context);
                Assert.That(times.Noon, Is.EqualTo(noon), context);
                if (Math.Abs(latitude) == 89)
                {
                    Assert.That(rise, Is.NaN, context);
                    Assert.That(set, Is.NaN, context);
                    Assert.That(times.SunRise, Is.NaN, context);
                    Assert.That(times.SunSet, Is.NaN, context);
                    Assert.That(times.CivilDawn, Is.NaN, context);
                    Assert.That(times.CivilDusk, Is.NaN, context);
                }
                else
                {
                    Assert.That(rise < noon && noon < set, Is.True, context);
                    Assert.That(times.SunRise, Is.EqualTo(rise), context);
                    Assert.That(times.SunSet, Is.EqualTo(set), context);
                }
            }
        }
    }
}

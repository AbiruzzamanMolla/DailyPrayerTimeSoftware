using System;

namespace DailyPrayerTime.Native.Services
{
    public static class QiblaCalculator
    {
        private const double KaabaLat = 21.4225;
        private const double KaabaLon = 39.8262;

        public static double CalculateDirection(double userLat, double userLon)
        {
            double lat1 = DegToRad(KaabaLat);
            double lon1 = DegToRad(KaabaLon);
            double lat2 = DegToRad(userLat);
            double lon2 = DegToRad(userLon);

            double dLon = lon1 - lon2;

            double y = Math.Sin(dLon);
            // Great-circle initial bearing from the user (lat2) towards the Kaaba (lat1).
            double x = Math.Cos(lat2) * Math.Tan(lat1) - Math.Sin(lat2) * Math.Cos(dLon);

            double bearing = Math.Atan2(y, x);
            bearing = RadToDeg(bearing);
            bearing = (bearing + 360) % 360;

            return bearing;
        }

        private static double DegToRad(double deg) => deg * Math.PI / 180.0;
        private static double RadToDeg(double rad) => rad * 180.0 / Math.PI;
    }
}

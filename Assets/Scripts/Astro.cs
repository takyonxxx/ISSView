using System;
using System.Globalization;
using UnityEngine;

namespace IssView
{
    /// <summary>Double precision 3D vector (sky maths is done in kilometres).</summary>
    public struct V3d
    {
        public double x, y, z;
        public V3d(double x, double y, double z) { this.x = x; this.y = y; this.z = z; }
        public double Length { get { return Math.Sqrt(x * x + y * y + z * z); } }
        public V3d Normalized { get { double l = Length; return l > 0 ? new V3d(x / l, y / l, z / l) : this; } }
        public static V3d operator +(V3d a, V3d b) { return new V3d(a.x + b.x, a.y + b.y, a.z + b.z); }
        public static V3d operator -(V3d a, V3d b) { return new V3d(a.x - b.x, a.y - b.y, a.z - b.z); }
        public static V3d operator *(V3d a, double k) { return new V3d(a.x * k, a.y * k, a.z * k); }
        public static double Dot(V3d a, V3d b) { return a.x * b.x + a.y * b.y + a.z * b.z; }
        public static V3d Cross(V3d a, V3d b) { return new V3d(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x); }

        /// <summary>
        /// Earth-centred axes (X: 0° longitude on the equator, Z: north pole, right-handed) to Unity axes (left-handed):
        /// Y and Z are swapped. Swapping two axes flips handedness, so the globe is not mirrored in Unity.
        /// </summary>
        public Vector3 ToUnity() { return new Vector3((float)x, (float)z, (float)y); }
    }

    /// <summary>Orbital elements of a satellite, read from a two-line element set (TLE).</summary>
    public class Tle
    {
        public double epochJd, incl, raan, ecc, argp, m0, n;      // radians, radians per second

        /// <summary>Parses a two-line element set (fixed columns).</summary>
        public static bool TryParse(string l1, string l2, out Tle t)
        {
            t = null;
            try
            {
                if (l1 == null || l2 == null || l1.Length < 63 || l2.Length < 63 || l1[0] != '1' || l2[0] != '2') return false;
                CultureInfo inv = CultureInfo.InvariantCulture;
                int yy = int.Parse(l1.Substring(18, 2), inv);
                double doy = double.Parse(l1.Substring(20, 12).Trim(), inv);
                int year = yy < 57 ? 2000 + yy : 1900 + yy;
                Tle r = new Tle();
                r.epochJd = Astro.JulianDate(new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Utc)) + doy - 1.0;
                r.incl = double.Parse(l2.Substring(8, 8).Trim(), inv) * Astro.Deg;
                r.raan = double.Parse(l2.Substring(17, 8).Trim(), inv) * Astro.Deg;
                r.ecc = double.Parse("0." + l2.Substring(26, 7).Trim(), inv);
                r.argp = double.Parse(l2.Substring(34, 8).Trim(), inv) * Astro.Deg;
                r.m0 = double.Parse(l2.Substring(43, 8).Trim(), inv) * Astro.Deg;
                r.n = double.Parse(l2.Substring(52, 11).Trim(), inv) * 2.0 * Math.PI / 86400.0;
                if (r.n <= 0 || r.ecc < 0 || r.ecc >= 1) return false;
                t = r;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Sky maths: Julian date, Greenwich sidereal time, direction of the Sun and position of the Moon (low precision
    /// formulas of the Astronomical Almanac: Sun about 0.01°, Moon about 0.3°) and the position of a satellite.
    /// Satellite: Kepler orbit from the TLE elements plus the secular J2 drift of the node and the perigee. This is not
    /// full SGP4; with a fresh TLE the error is around ten kilometres (checked against a live ISS position service on
    /// 30 Nov 2026: 10 km, which the station covers in 1.3 seconds).
    /// </summary>
    public static class Astro
    {
        public const double Deg = Math.PI / 180.0;
        public const double EarthRadiusKm = 6378.137, Mu = 398600.4418, J2 = 1.08263e-3;

        public static double JulianDate(DateTime utc)
        {
            return utc.ToOADate() + 2415018.5;
        }

        /// <summary>Greenwich mean sidereal time (radians).</summary>
        public static double Gmst(double jd)
        {
            double d = jd - 2451545.0;
            double t = d / 36525.0;
            double deg = 280.46061837 + 360.98564736629 * d + 0.000387933 * t * t;
            deg %= 360.0;
            if (deg < 0) deg += 360.0;
            return deg * Deg;
        }

        /// <summary>Inertial (sky) axes to Earth-fixed axes: rotation about Z by -GMST.</summary>
        public static V3d EciToEcef(V3d v, double gmst)
        {
            double c = Math.Cos(gmst), s = Math.Sin(gmst);
            return new V3d(v.x * c + v.y * s, -v.x * s + v.y * c, v.z);
        }

        /// <summary>Direction of the Sun (unit vector, inertial axes).</summary>
        public static V3d SunEci(double jd)
        {
            double n = jd - 2451545.0;
            double L = (280.460 + 0.9856474 * n) * Deg;
            double g = (357.528 + 0.9856003 * n) * Deg;
            double lambda = L + (1.915 * Math.Sin(g) + 0.020 * Math.Sin(2 * g)) * Deg;
            double eps = (23.439 - 0.0000004 * n) * Deg;
            return new V3d(Math.Cos(lambda), Math.Cos(eps) * Math.Sin(lambda), Math.Sin(eps) * Math.Sin(lambda));
        }

        /// <summary>Position of the Moon from the centre of the Earth (inertial axes, kilometres).</summary>
        public static V3d MoonEci(double jd)
        {
            double T = (jd - 2451545.0) / 36525.0;
            double lambda = 218.32 + 481267.881 * T
                            + 6.29 * Sin(135.0 + 477198.87 * T) - 1.27 * Sin(259.3 - 413335.36 * T)
                            + 0.66 * Sin(235.7 + 890534.22 * T) + 0.21 * Sin(269.9 + 954397.74 * T)
                            - 0.19 * Sin(357.5 + 35999.05 * T) - 0.11 * Sin(186.5 + 966404.03 * T);
            double beta = 5.13 * Sin(93.3 + 483202.02 * T) + 0.28 * Sin(228.2 + 960400.89 * T)
                          - 0.28 * Sin(318.3 + 6003.15 * T) - 0.17 * Sin(217.6 - 407332.21 * T);
            double par = 0.9508 + 0.0518 * Cos(135.0 + 477198.87 * T) + 0.0095 * Cos(259.3 - 413335.36 * T)
                         + 0.0078 * Cos(235.7 + 890534.22 * T) + 0.0028 * Cos(269.9 + 954397.74 * T);
            double r = EarthRadiusKm / Math.Sin(par * Deg);
            double cb = Math.Cos(beta * Deg), sb = Math.Sin(beta * Deg), cl = Math.Cos(lambda * Deg), sl = Math.Sin(lambda * Deg);
            return new V3d(cb * cl, 0.9175 * cb * sl - 0.3978 * sb, 0.3978 * cb * sl + 0.9175 * sb) * r;
        }

        static double Sin(double deg) { return Math.Sin(deg * Deg); }
        static double Cos(double deg) { return Math.Cos(deg * Deg); }

        /// <summary>Position of the satellite in inertial axes (kilometres).</summary>
        public static V3d SatEci(Tle t, double jd)
        {
            double dt = (jd - t.epochJd) * 86400.0;
            double a = Math.Pow(Mu / (t.n * t.n), 1.0 / 3.0);
            double p = a * (1.0 - t.ecc * t.ecc);
            double k = J2 * (EarthRadiusKm / p) * (EarthRadiusKm / p) * t.n;
            double ci = Math.Cos(t.incl), si = Math.Sin(t.incl);
            double raan = t.raan - 1.5 * k * ci * dt;
            double argp = t.argp + 0.75 * k * (5.0 * ci * ci - 1.0) * dt;
            double M = t.m0 + t.n * dt;
            double E = M;
            for (int i = 0; i < 8; i++) E -= (E - t.ecc * Math.Sin(E) - M) / (1.0 - t.ecc * Math.Cos(E));
            double nu = 2.0 * Math.Atan2(Math.Sqrt(1.0 + t.ecc) * Math.Sin(E / 2.0), Math.Sqrt(1.0 - t.ecc) * Math.Cos(E / 2.0));
            double r = a * (1.0 - t.ecc * Math.Cos(E));
            double u = argp + nu;
            double cu = Math.Cos(u), su = Math.Sin(u), co = Math.Cos(raan), so = Math.Sin(raan);
            return new V3d(r * (co * cu - so * su * ci), r * (so * cu + co * su * ci), r * (su * si));
        }

        /// <summary>Earth-fixed position to geodetic latitude / longitude (degrees) and height above the ellipsoid (km).</summary>
        public static void Geodetic(V3d ecef, out double latDeg, out double lonDeg, out double altKm)
        {
            const double f = 1.0 / 298.257223563, e2 = f * (2.0 - f);
            double rho = Math.Sqrt(ecef.x * ecef.x + ecef.y * ecef.y);
            double lat = Math.Atan2(ecef.z, rho * (1.0 - e2));
            double N = EarthRadiusKm;
            for (int i = 0; i < 5; i++)
            {
                double s = Math.Sin(lat);
                N = EarthRadiusKm / Math.Sqrt(1.0 - e2 * s * s);
                lat = Math.Atan2(ecef.z + e2 * N * s, rho);
            }
            latDeg = lat / Deg;
            lonDeg = Math.Atan2(ecef.y, ecef.x) / Deg;
            altKm = rho / Math.Cos(lat) - N;
        }

        /// <summary>Unit direction on the globe for a latitude / longitude in degrees (Earth-fixed axes, sphere).</summary>
        public static V3d DirFromLatLon(double latDeg, double lonDeg)
        {
            double la = latDeg * Deg, lo = lonDeg * Deg;
            return new V3d(Math.Cos(la) * Math.Cos(lo), Math.Cos(la) * Math.Sin(lo), Math.Sin(la));
        }

        /// <summary>Great-circle distance between two directions (km, mean radius).</summary>
        public static double GroundDistanceKm(V3d a, V3d b)
        {
            double d = Math.Max(-1.0, Math.Min(1.0, V3d.Dot(a.Normalized, b.Normalized)));
            return Math.Acos(d) * 6371.0;
        }
    }
}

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
        /// <summary>Drag term of the TLE (B*, 1 / Earth radii).</summary>
        public double bstar;
        /// <summary>The SGP4 constants worked out from these elements (made by Astro.SatEci on first use).</summary>
        internal Sgp4 sgp;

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
                r.bstar = ParseExponent(l1.Substring(53, 8), inv);
                if (r.n <= 0 || r.ecc < 0 || r.ecc >= 1) return false;
                t = r;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>A TLE number with an implied decimal point and exponent: " 30306-3" = 0.30306e-3.</summary>
        static double ParseExponent(string field, CultureInfo inv)
        {
            string f = field.Trim();
            if (f.Length == 0) return 0.0;
            double sign = f[0] == '-' ? -1.0 : 1.0;
            f = f.TrimStart('+', '-');
            int i = Math.Max(f.LastIndexOf('-'), f.LastIndexOf('+'));
            if (i <= 0) return sign * double.Parse("0." + f, inv);
            return sign * double.Parse("0." + f.Substring(0, i), inv) * Math.Pow(10.0, int.Parse(f.Substring(i), inv));
        }
    }

    /// <summary>
    /// SGP4, the orbit model the TLE elements are made for (near-Earth part: orbits shorter than 225 minutes, which
    /// the station's is). Follows Vallado's reference version (Revisiting Spacetrack Report #3, WGS-72 constants).
    /// The result is in the TEME axes of the TLE; with a fresh TLE the position is good to about a kilometre.
    /// Checked against the reference implementation: the positions agree to better than a millimetre.
    /// </summary>
    internal class Sgp4
    {
        const double RE = 6378.135, MUK = 398600.8, J2 = 0.001082616, J3 = -0.00000253881, J4 = -0.00000165597;
        const double TwoPi = 2.0 * Math.PI, X2o3 = 2.0 / 3.0;
        static readonly double XKE = 60.0 / Math.Sqrt(RE * RE * RE / MUK);

        readonly double bstar, ecco, argpo, inclo, mo, nodeo, no, con41, eta, cc1, x1mth2, cc4, cc5, mdot, argpdot, nodedot,
            omgcof, xmcof, nodecf, t2cof, xlcof, aycof, delmo, sinmao, x7thm1, d2, d3, d4, t3cof, t4cof, t5cof;
        readonly bool isimp;

        public Sgp4(Tle t)
        {
            bstar = t.bstar; ecco = t.ecc; argpo = t.argp; inclo = t.incl; mo = t.m0; nodeo = t.raan;
            double n0 = t.n * 60.0;                                 // radians per minute
            double eccsq = ecco * ecco, omeosq = 1.0 - eccsq, rteosq = Math.Sqrt(omeosq);
            double cosio = Math.Cos(inclo), cosio2 = cosio * cosio;
            // The TLE's mean motion is Kozai's; SGP4 works with Brouwer's.
            double ak = Math.Pow(XKE / n0, X2o3);
            double d1 = 0.75 * J2 * (3.0 * cosio2 - 1.0) / (rteosq * omeosq);
            double del = d1 / (ak * ak);
            double adel = ak * (1.0 - del * del - del * (1.0 / 3.0 + 134.0 * del * del / 81.0));
            del = d1 / (adel * adel);
            n0 = n0 / (1.0 + del);
            double ao = Math.Pow(XKE / n0, X2o3);
            double sinio = Math.Sin(inclo), po = ao * omeosq, con42 = 1.0 - 5.0 * cosio2;
            con41 = -con42 - cosio2 - cosio2;
            double posq = po * po, rp = ao * (1.0 - ecco);
            no = n0;
            isimp = rp < 220.0 / RE + 1.0;
            double sfour = 78.0 / RE + 1.0, qzms24 = Math.Pow((120.0 - 78.0) / RE, 4.0), perige = (rp - 1.0) * RE;
            if (perige < 156.0)
            {
                sfour = perige - 78.0;
                if (perige < 98.0) sfour = 20.0;
                qzms24 = Math.Pow((120.0 - sfour) / RE, 4.0);
                sfour = sfour / RE + 1.0;
            }
            double pinvsq = 1.0 / posq;
            double tsi = 1.0 / (ao - sfour);
            eta = ao * ecco * tsi;
            double etasq = eta * eta, eeta = ecco * eta;
            double psisq = Math.Abs(1.0 - etasq), coef = qzms24 * Math.Pow(tsi, 4.0), coef1 = coef / Math.Pow(psisq, 3.5);
            double cc2 = coef1 * no * (ao * (1.0 + 1.5 * etasq + eeta * (4.0 + etasq))
                         + 0.375 * J2 * tsi / psisq * con41 * (8.0 + 3.0 * etasq * (8.0 + etasq)));
            cc1 = bstar * cc2;
            double cc3 = 0.0;
            if (ecco > 1.0e-4) cc3 = -2.0 * coef * tsi * (J3 / J2) * no * sinio / ecco;
            x1mth2 = 1.0 - cosio2;
            cc4 = 2.0 * no * coef1 * ao * omeosq * (eta * (2.0 + 0.5 * etasq) + ecco * (0.5 + 2.0 * etasq)
                  - J2 * tsi / (ao * psisq) * (-3.0 * con41 * (1.0 - 2.0 * eeta + etasq * (1.5 - 0.5 * eeta))
                  + 0.75 * x1mth2 * (2.0 * etasq - eeta * (1.0 + etasq)) * Math.Cos(2.0 * argpo)));
            cc5 = 2.0 * coef1 * ao * omeosq * (1.0 + 2.75 * (etasq + eeta) + eeta * etasq);
            double cosio4 = cosio2 * cosio2;
            double temp1 = 1.5 * J2 * pinvsq * no, temp2 = 0.5 * temp1 * J2 * pinvsq, temp3 = -0.46875 * J4 * pinvsq * pinvsq * no;
            mdot = no + 0.5 * temp1 * rteosq * con41 + 0.0625 * temp2 * rteosq * (13.0 - 78.0 * cosio2 + 137.0 * cosio4);
            argpdot = -0.5 * temp1 * con42 + 0.0625 * temp2 * (7.0 - 114.0 * cosio2 + 395.0 * cosio4)
                      + temp3 * (3.0 - 36.0 * cosio2 + 49.0 * cosio4);
            double xhdot1 = -temp1 * cosio;
            nodedot = xhdot1 + (0.5 * temp2 * (4.0 - 19.0 * cosio2) + 2.0 * temp3 * (3.0 - 7.0 * cosio2)) * cosio;
            omgcof = bstar * cc3 * Math.Cos(argpo);
            xmcof = 0.0;
            if (ecco > 1.0e-4) xmcof = -X2o3 * coef * bstar / eeta;
            nodecf = 3.5 * omeosq * xhdot1 * cc1;
            t2cof = 1.5 * cc1;
            double onePlusCos = Math.Abs(cosio + 1.0) > 1.5e-12 ? 1.0 + cosio : 1.5e-12;
            xlcof = -0.25 * (J3 / J2) * sinio * (3.0 + 5.0 * cosio) / onePlusCos;
            aycof = -0.5 * (J3 / J2) * sinio;
            delmo = Math.Pow(1.0 + eta * Math.Cos(mo), 3.0);
            sinmao = Math.Sin(mo);
            x7thm1 = 7.0 * cosio2 - 1.0;
            if (!isimp)
            {
                double cc1sq = cc1 * cc1;
                d2 = 4.0 * ao * tsi * cc1sq;
                double temp = d2 * tsi * cc1 / 3.0;
                d3 = (17.0 * ao + sfour) * temp;
                d4 = 0.5 * temp * ao * tsi * (221.0 * ao + 31.0 * sfour) * cc1;
                t3cof = d2 + 2.0 * cc1sq;
                t4cof = 0.25 * (3.0 * d3 + cc1 * (12.0 * d2 + 10.0 * cc1sq));
                t5cof = 0.2 * (3.0 * d4 + 12.0 * cc1 * d3 + 6.0 * d2 * d2 + 15.0 * cc1sq * (2.0 * d2 + cc1sq));
            }
        }

        /// <summary>Position (km, TEME axes) t minutes after the TLE's epoch.</summary>
        public V3d Position(double t)
        {
            // Secular effects of gravity and drag.
            double xmdf = mo + mdot * t, argpdf = argpo + argpdot * t, nodedf = nodeo + nodedot * t;
            double argpm = argpdf, mm = xmdf, t2 = t * t, nodem = nodedf + nodecf * t2;
            double tempa = 1.0 - cc1 * t, tempe = bstar * cc4 * t, templ = t2cof * t2;
            if (!isimp)
            {
                double delomg = omgcof * t;
                double delm = xmcof * (Math.Pow(1.0 + eta * Math.Cos(xmdf), 3.0) - delmo);
                double tmp = delomg + delm;
                mm = xmdf + tmp;
                argpm = argpdf - tmp;
                double t3 = t2 * t, t4 = t3 * t;
                tempa = tempa - d2 * t2 - d3 * t3 - d4 * t4;
                tempe = tempe + bstar * cc5 * (Math.Sin(mm) - sinmao);
                templ = templ + t3cof * t3 + t4 * (t4cof + t * t5cof);
            }
            double am = Math.Pow(XKE / no, X2o3) * tempa * tempa;
            double em = ecco - tempe;
            if (em < 1.0e-6) em = 1.0e-6;
            mm = mm + no * templ;
            double xlm = mm + argpm + nodem;
            double sinip = Math.Sin(inclo), cosip = Math.Cos(inclo);
            // Long-period terms.
            double axnl = em * Math.Cos(argpm);
            double temp = 1.0 / (am * (1.0 - em * em));
            double aynl = em * Math.Sin(argpm) + temp * aycof;
            double xl = xlm + temp * xlcof * axnl;
            // Kepler's equation.
            double u = Math.IEEERemainder(xl - nodem, TwoPi);
            double eo1 = u, tem5 = 9999.9, sineo1 = 0.0, coseo1 = 0.0;
            for (int ktr = 1; Math.Abs(tem5) >= 1.0e-12 && ktr <= 10; ktr++)
            {
                sineo1 = Math.Sin(eo1);
                coseo1 = Math.Cos(eo1);
                tem5 = 1.0 - coseo1 * axnl - sineo1 * aynl;
                tem5 = (u - aynl * coseo1 + axnl * sineo1 - eo1) / tem5;
                if (Math.Abs(tem5) >= 0.95) tem5 = tem5 > 0.0 ? 0.95 : -0.95;
                eo1 += tem5;
            }
            // Short-period terms.
            double ecose = axnl * coseo1 + aynl * sineo1, esine = axnl * sineo1 - aynl * coseo1;
            double el2 = axnl * axnl + aynl * aynl;
            double pl = am * (1.0 - el2);
            double rl = am * (1.0 - ecose);
            double betal = Math.Sqrt(1.0 - el2);
            temp = esine / (1.0 + betal);
            double sinu = am / rl * (sineo1 - aynl - axnl * temp);
            double cosu = am / rl * (coseo1 - axnl + aynl * temp);
            double su = Math.Atan2(sinu, cosu);
            double sin2u = (cosu + cosu) * sinu, cos2u = 1.0 - 2.0 * sinu * sinu;
            temp = 1.0 / pl;
            double tp1 = 0.5 * J2 * temp, tp2 = tp1 * temp;
            double mrt = rl * (1.0 - 1.5 * tp2 * betal * con41) + 0.5 * tp1 * x1mth2 * cos2u;
            su = su - 0.25 * tp2 * x7thm1 * sin2u;
            double xnode = nodem + 1.5 * tp2 * cosip * sin2u;
            double xinc = inclo + 1.5 * tp2 * cosip * sinip * cos2u;
            double sinsu = Math.Sin(su), cossu = Math.Cos(su), snod = Math.Sin(xnode), cnod = Math.Cos(xnode);
            double sini = Math.Sin(xinc), cosi = Math.Cos(xinc);
            double xmx = -snod * cosi, xmy = cnod * cosi;
            double k = mrt * RE;
            return new V3d(k * (xmx * sinsu + cnod * cossu), k * (xmy * sinsu + snod * cossu), k * sini * sinsu);
        }
    }

    /// <summary>
    /// Sky maths: Julian date, Greenwich sidereal time, direction of the Sun and position of the Moon (low precision
    /// formulas of the Astronomical Almanac: Sun about 0.01°, Moon about 0.3°) and the position of a satellite.
    /// Satellite: SGP4 (see the Sgp4 class), the model the TLE is made for; with a fresh TLE the error is about a
    /// kilometre. (The earlier plain Kepler orbit with J2 drift was up to 12 km off in position and 7 km in height.)
    /// </summary>
    public static class Astro
    {
        public const double Deg = Math.PI / 180.0;
        public const double EarthRadiusKm = 6378.137, Mu = 398600.4418, J2 = 1.08263e-3;

        public static double JulianDate(DateTime utc)
        {
            return utc.ToOADate() + 2415018.5;
        }

        /// <summary>
        /// Days since J2000 (1 Jan 2000, 12:00 UTC). Unlike a Julian date, which only resolves 40 microseconds in a
        /// double (0.3 m of the station's path: enough to make the ground tremble when you hover close to it), this
        /// is good to a fraction of a microsecond. The position of the station and the Earth's rotation use it.
        /// </summary>
        public static double DaysJ2000(DateTime utc)
        {
            return (utc.Ticks - J2000Ticks) / (double)TimeSpan.TicksPerDay;
        }

        static readonly long J2000Ticks = new DateTime(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc).Ticks;
        public const double J2000Jd = 2451545.0;

        /// <summary>Greenwich mean sidereal time (radians).</summary>
        public static double Gmst(double jd) { return GmstD(jd - J2000Jd); }

        /// <summary>Greenwich mean sidereal time (radians) for a time in days since J2000.</summary>
        public static double GmstD(double d)
        {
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

        /// <summary>Position of the satellite in inertial axes (kilometres), by SGP4.</summary>
        public static V3d SatEci(Tle t, double jd) { return SatEciD(t, jd - J2000Jd); }

        /// <summary>Position of the satellite in inertial axes (kilometres) for a time in days since J2000.</summary>
        public static V3d SatEciD(Tle t, double d)
        {
            if (t.sgp == null) t.sgp = new Sgp4(t);
            return t.sgp.Position((d - (t.epochJd - J2000Jd)) * 1440.0);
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

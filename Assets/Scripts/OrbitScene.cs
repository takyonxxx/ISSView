using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace IssView
{
    /// <summary>
    /// The space scene. The viewer sits where the International Space Station is right now and travels along its orbit
    /// at its speed. Viewer frame: +Y is the zenith (away from the Earth), +Z is the direction of the ground track, the
    /// Earth is below.
    ///  - Scale: 1 unit = 1 km (Earth radius 6371 units, surface about 420 units below). Angular sizes and speeds are
    ///    the real ones.
    ///  - Station position: computed from a current TLE downloaded from CelesTrak (Astro.SatEci). If the download
    ///    fails the cached TLE is used; with no TLE at all a SAMPLE orbit is used (IsRealPosition is then false).
    ///  - Earth: Esri World Imagery tiles, level of detail by ground distance (zoom 9 below the station, 8 / 7 / 6 / 5
    ///    towards the horizon, zoom 3 for the whole globe; down to zoom 19, the finest the imagery has, near the
    ///    ground). Tiles are downloaded as the station moves, cached on disk and released when they fall behind.
    ///  - Sun, Moon and stars are in their real directions for the current time. The Moon is drawn 3 times larger than
    ///    real so that its phase is visible in the headset (its direction is real).
    /// </summary>
    public class OrbitScene
    {
        public const float R = 6371f;
        const float SkyDist = 4600f;
        const float MoonScale = 3f;
        // Orbit data sources, tried in order. CelesTrak is the primary one; it answers 403 for a while to clients that
        // ask for the same data too often, so the result is cached and a second source is used as a fallback.
        public static readonly string[] TleUrls =
        {
            "https://celestrak.org/NORAD/elements/gp.php?CATNR=25544&FORMAT=TLE",
            "https://api.wheretheiss.at/v1/satellites/25544/tles?format=text",
        };
        static readonly string[] TleNames = { "CelesTrak", "wheretheiss.at" };
        /// <summary>A cached TLE younger than this is used as it is, nothing is downloaded.</summary>
        public const double TleFreshHours = 3.0;
        const string TileUrl = "https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/";

        // Levels of detail. Zoom 3 always covers the whole globe. Every finer zoom z is used within a ground radius of
        // 350 km x 2^(8 - z) around the point below you (zoom 8 within 350 km, 7 within 700 km, ...), which keeps the
        // number of tiles per level about the same. Which zooms are active depends on your height above the ground:
        // the finest one is zoom 9 at the station's height and one zoom finer every time the height halves (up to
        // zoom 19 below about 500 m); levels that would only cover ground beyond the horizon are left out.
        // Zoom 19 is the finest level the imagery service has (about 0.3 m per pixel). It is not there everywhere:
        // beyond SureZoom a tile can be missing or a grey "no data" picture; such a tile is left out and the next
        // coarser level shows in its place.
        const int BaseZoom = 3, FinestZoom = 19, SureZoom = 15;
        static float ZoomRadiusKm(int z) { return 350f * Mathf.Pow(2f, 8 - z); }

        class Tile
        {
            public int z, x, y, stamp;
            public long nightKey;           // the city lights tile its material uses (0 = none yet)
            public MeshRenderer rend;
            public Color mean;              // average colour of its picture
            public GameObject go;
            public Mesh mesh;
            public Material mat;
            public Texture2D tex;
            public UnityWebRequest req;
            public int state;               // 0 waiting, 1 downloading, 2 shown, 3 failed, 4 no imagery at this zoom
            public V3d centre;
            public V3d origin;              // where the mesh's own origin is, from the Earth's centre (km, Earth-fixed)
            public float halfDiagKm, retryAt;
        }

        readonly Dictionary<long, Tile> _tiles = new Dictionary<long, Tile>();
        readonly List<Tile> _pending = new List<Tile>();
        readonly List<long> _remove = new List<long>();
        int _stamp, _downloading, _ready, _failed;
        readonly Elevation _dem = new Elevation();
        readonly NightLights _night = new NightLights();
        readonly GoogleTiles _google = new GoogleTiles();
        GameObject _base;
        double _ownGroundKm;
        /// <summary>True while the ground is drawn with Google's 3D tiles (close to the ground, see GoogleTiles).</summary>
        public bool GoogleGround { get { return _google.Covering; } }
        public string GoogleStatus { get { return _google.Status; } }
        V3d _orbitUp = new V3d(0, 0, 1), _orbitFwd = new V3d(1, 0, 0);
        int _finest = 8;

        /// <summary>The imagery tiles get their relief from height tiles 4 zooms coarser: 16 x 16 heights per tile.</summary>
        const int DemShift = 4, DemGrid = 16, DemMinZoom = 5;
        /// <summary>You cannot fly lower than this above the real ground.</summary>
        public const double GroundClearanceKm = 0.25;
        /// <summary>... and this with Google's 3D tiles, whose ground can be looked at from close by.</summary>
        public const double GoogleClearanceKm = 0.06;
        /// <summary>Height of the ground below you above sea level (km), as far as height data is loaded.</summary>
        public double GroundHeightKm { get; private set; }
        float _selectT = 99f;

        Transform _root, _earth, _tileRoot, _stars, _sun, _moon;
        Shader _earthShader;
        Material _starMat;

        Tle _tle;
        UnityWebRequest _tleReq;
        float _tleNext;
        int _tleSource;
        double _fakeEpoch;
        V3d _up = new V3d(1, 0, 0);
        double _heightKm = 420.0;
        readonly bool[] _zoomActive = new bool[FinestZoom + 1];

        /// <summary>
        /// Test only: seconds added to the clock used for all calculations. Always zero while playing; the editor
        /// capture uses it to show a daytime pass over a known place.
        /// </summary>
        public static double DebugTimeOffsetSeconds;

        // ---- Free flight (all zero = you are exactly where the station is, in real time)
        /// <summary>Seconds added to the clock: moves you forwards / backwards along the orbit (and moves the Sun, Moon and stars with it).</summary>
        public double TimeOffsetSeconds;
        /// <summary>Distance flown ahead of the orbit position, along the direction of travel (km on the ground).</summary>
        public double AlongTrackKm;
        /// <summary>Sideways distance from the orbit, to the right of the direction of travel (km on the ground).</summary>
        public double CrossTrackKm;
        /// <summary>Height added to the station's altitude (km).</summary>
        public double AltitudeOffsetKm;
        /// <summary>How fast you are flying compared with the station (1 = its speed); only used to skip fine tiles while moving fast.</summary>
        public double WarpRate;

        /// <summary>Lowest and highest height above the (spherical) ground you can fly at.</summary>
        public const double MinAltitudeKm = 0.0, MaxAltitudeKm = 100000.0;
        /// <summary>
        /// How far the ground is holding you up at the moment (km): the height you asked for is this much lower than
        /// the lowest you may be above the ground here. 0 when you are free of the ground.
        /// </summary>
        public double GroundLiftKm { get; private set; }

        /// <summary>
        /// High up the Earth is no longer "the ground below" but a globe: from 1 500 km the whole scene is tilted so
        /// that the Earth swings from below you to in front of you (78 degrees from 20 000 km up). This is that tilt.
        /// </summary>
        public Quaternion ViewTilt { get; private set; } = Quaternion.identity;
        /// <summary>1 = the stars are fully visible, 0 = the daytime sky hides them (low in the atmosphere).</summary>
        public float StarVisibility { get; private set; } = 1f;
        public double ViewTiltDeg { get; private set; }
        Quaternion _q = Quaternion.identity;
        double _gmst;

        /// <summary>World direction of a point of the sky (right ascension and declination in degrees).</summary>
        public Vector3 SkyDirection(double raDeg, double decDeg)
        {
            double a = raDeg * Astro.Deg, d = decDeg * Astro.Deg;
            V3d eci = new V3d(Math.Cos(d) * Math.Cos(a), Math.Cos(d) * Math.Sin(a), Math.Sin(d));
            return (_q * Astro.EciToEcef(eci, _gmst).ToUnity()).normalized;
        }

        /// <summary>
        /// True (the default): the whole Earth is lit, there is no night side, so there is always something to see.
        /// False: real day / night for the shown time. The Sun, the Moon and InSunlight are always the real ones.
        /// </summary>
        public bool AlwaysDay = true;

        /// <summary>The time the scene is shown for (real time plus the free-flight offset).</summary>
        public DateTime SimulatedUtc { get; private set; }
        public double OrbitPeriodMinutes { get; private set; }
        /// <summary>Age of the orbit data in days (real time minus the TLE epoch).</summary>
        public double TleAgeDays { get; private set; }

        // ---- Last computed state (read-only for callers)
        /// <summary>True when the position comes from a real TLE; false while the sample orbit is in use.</summary>
        public bool IsRealPosition { get; private set; }
        public string TleSource { get; private set; }
        public double LatitudeDeg { get; private set; }
        public double LongitudeDeg { get; private set; }
        public double AltitudeKm { get; private set; }
        public double OrbitalSpeedKmS { get; private set; }
        public double GroundSpeedKmS { get; private set; }
        public double HeadingDeg { get; private set; }
        public bool InSunlight { get; private set; }
        /// <summary>Directions of the Sun and the Moon in the viewer frame (world space).</summary>
        public Vector3 SunDirection { get; private set; }
        public Vector3 MoonDirection { get; private set; }
        public int TilesShown { get { return _ready; } }
        public int TilesPending { get { return _pending.Count + _downloading; } }
        public Tle CurrentTle { get { return _tle; } }
        /// <summary>The Earth object: its transform maps Earth-fixed positions (in km, Unity axes) to the scene.</summary>
        public Transform EarthTransform { get { return _earth; } }
        /// <summary>Direction of the point below you (Earth-fixed axes).</summary>
        public V3d GroundDirection { get { return _up; } }
        /// <summary>Your height above the (spherical) ground in km.</summary>
        public double HeightKm { get { return _heightKm; } }

        static string CacheDir { get { return Path.Combine(Application.persistentDataPath, "esri"); } }
        public static string TlePath { get { return Path.Combine(Application.persistentDataPath, "iss.tle"); } }

        // ------------------------------------------------------------------ construction

        /// <summary>
        /// A sphere for a longitude / latitude (equirectangular) map whose centre column is longitude 0. Local +Z
        /// points at longitude 0 on the equator, +Y at the north pole; longitude grows towards -X. The scene's axes
        /// are mirrored with respect to the real ones (Y and Z are swapped), and with this layout a map that has
        /// east on the right looks right from outside (the Moon), and one that has east on the left looks right from
        /// inside (the sky; pass eastLeft).
        /// </summary>
        static Mesh MapSphere(float radius, int lon, int lat, bool inward, bool eastLeft)
        {
            Vector3[] v = new Vector3[(lon + 1) * (lat + 1)];
            Vector3[] n = new Vector3[v.Length];
            Vector2[] uv = new Vector2[v.Length];
            for (int j = 0; j <= lat; j++)
            {
                float ph = Mathf.PI * (0.5f - (float)j / lat);
                for (int i = 0; i <= lon; i++)
                {
                    float la = 2f * Mathf.PI * ((float)i / lon - 0.5f);
                    Vector3 d = new Vector3(-Mathf.Cos(ph) * Mathf.Sin(la), Mathf.Sin(ph), Mathf.Cos(ph) * Mathf.Cos(la));
                    int k = j * (lon + 1) + i;
                    v[k] = d * radius;
                    n[k] = inward ? -d : d;
                    float u = (float)i / lon;
                    uv[k] = new Vector2(eastLeft ? 1f - u : u, 1f - (float)j / lat);
                }
            }
            int[] t = new int[lon * lat * 6];
            int q = 0;
            for (int j = 0; j < lat; j++)
                for (int i = 0; i < lon; i++)
                {
                    int a = j * (lon + 1) + i, b = a + 1, c = a + lon + 1, d = c + 1;
                    t[q++] = a; t[q++] = b; t[q++] = c;
                    t[q++] = b; t[q++] = d; t[q++] = c;
                }
            // The first triangles touch the pole and are degenerate; FaceOutward skips those.
            FaceOutward(v, t, !inward);
            Mesh m = new Mesh();
            m.vertices = v;
            m.normals = n;
            m.uv = uv;
            m.triangles = t;
            m.bounds = new Bounds(Vector3.zero, Vector3.one * radius * 2.1f);
            return m;
        }

        static Mesh SphereMesh(float radius, int lon, int lat, bool inward)
        {
            Vector3[] v = new Vector3[(lon + 1) * (lat + 1)];
            Vector3[] n = new Vector3[v.Length];
            for (int j = 0; j <= lat; j++)
            {
                float th = Mathf.PI * j / lat;
                for (int i = 0; i <= lon; i++)
                {
                    float ph = 2f * Mathf.PI * i / lon;
                    Vector3 d = new Vector3(Mathf.Sin(th) * Mathf.Cos(ph), Mathf.Cos(th), Mathf.Sin(th) * Mathf.Sin(ph));
                    v[j * (lon + 1) + i] = d * radius;
                    n[j * (lon + 1) + i] = inward ? -d : d;
                }
            }
            int[] t = new int[lon * lat * 6];
            int k = 0;
            for (int j = 0; j < lat; j++)
                for (int i = 0; i < lon; i++)
                {
                    int a = j * (lon + 1) + i, b = a + 1, c = a + lon + 1, d = c + 1;
                    t[k++] = a; t[k++] = b; t[k++] = c;
                    t[k++] = b; t[k++] = d; t[k++] = c;
                }
            FaceOutward(v, t, !inward);
            Mesh m = new Mesh();
            m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.vertices = v;
            m.normals = n;
            m.triangles = t;
            m.bounds = new Bounds(Vector3.zero, Vector3.one * radius * 2.1f);
            return m;
        }

        /// <summary>
        /// Flips the winding of all triangles if needed so that front faces point outward (or inward). In Unity the
        /// front-face normal is along cross(b - a, c - a). origin = where the vertices are measured from, if that is
        /// not the centre of the sphere.
        /// </summary>
        static void FaceOutward(Vector3[] v, int[] t, bool outward, Vector3 origin = default(Vector3))
        {
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                Vector3 a = v[t[i]], b = v[t[i + 1]], c = v[t[i + 2]];
                Vector3 nrm = Vector3.Cross(b - a, c - a);
                if (nrm.sqrMagnitude < 1e-12f) continue;
                bool isOut = Vector3.Dot(nrm, a + b + c + origin * 3f) > 0f;
                if (isOut != outward)
                    for (int j = 0; j + 2 < t.Length; j += 3)
                    {
                        int tmp = t[j + 1];
                        t[j + 1] = t[j + 2];
                        t[j + 2] = tmp;
                    }
                return;
            }
        }

        static Mesh QuadMesh()
        {
            Mesh m = new Mesh();
            m.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f), new Vector3(0.5f, 0.5f, 0f) };
            m.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) };
            m.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            m.RecalculateBounds();
            return m;
        }

        static GameObject MeshObject(Transform parent, string name, Mesh mesh, Material mat)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return go;
        }

        /// <summary>Sun texture: a hard bright disc (7.5 % of the half size) with a soft halo around it.</summary>
        static Texture2D GlowTexture()
        {
            const int n = 128;
            Texture2D t = new Texture2D(n, n, TextureFormat.RGBA32, true);
            Color32[] px = new Color32[n * n];
            float c = (n - 1) * 0.5f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c)) / c;        // 0 centre, 1 edge
                    float core = Mathf.Clamp01((0.075f - d) / 0.012f);
                    float halo = Mathf.Pow(Mathf.Clamp01(1f - d), 4f) * 0.55f + Mathf.Pow(Mathf.Clamp01(1f - d * 3.2f), 2f) * 0.45f;
                    float a = Mathf.Clamp01(core + halo);
                    px[y * n + x] = new Color(1f, Mathf.Lerp(0.90f, 1f, core), Mathf.Lerp(0.72f, 0.96f, core), a);
                }
            t.SetPixels32(px);
            t.wrapMode = TextureWrapMode.Clamp;
            t.Apply(true);
            return t;
        }

        public void Build(Transform parent)
        {
            _root = new GameObject("OrbitScene").transform;
            _root.SetParent(parent, false);
            _earthShader = Resources.Load<Shader>("IssView/Earth");
            Shader starShader = Resources.Load<Shader>("IssView/Stars");
            Shader bodyShader = Resources.Load<Shader>("IssView/Body");
            Shader atmoShader = Resources.Load<Shader>("IssView/Atmosphere");
            Shader glowShader = Resources.Load<Shader>("IssView/Glow");

            // Draw order is fixed by render queue (only the Earth uses the depth buffer):
            // stars 1000, Sun 1010, Moon 1020, tiles 1100 + (finest zoom - zoom), Earth base behind them, atmosphere 1200.
            // The finest tiles are drawn first and mark their pixels (stencil), so a coarser level never draws over them.

            // Sky: a sphere around the camera, tied to the inertial (sky) axes, with a real all-sky image.
            _starMat = new Material(starShader);
            _starMat.renderQueue = 1000;
            Texture2D sky = Resources.Load<Texture2D>("IssView/StarMap");
            if (sky != null) _starMat.mainTexture = sky;
            else Debug.LogWarning("ISS View: the sky map (Resources/IssView/StarMap) is missing; the sky stays black.");
            _stars = MeshObject(_root, "Stars", MapSphere(SkyDist + 600f, 96, 48, true, true), _starMat).transform;

            // Sun: a camera-facing bright disc with a halo. The disc has the real angular radius (0.266°).
            Material sunMat = new Material(glowShader);
            sunMat.mainTexture = GlowTexture();
            sunMat.renderQueue = 1010;
            _sun = MeshObject(_root, "Sun", QuadMesh(), sunMat).transform;
            float sunHalf = SkyDist * Mathf.Tan(0.266f * Mathf.Deg2Rad) / 0.075f;
            _sun.localScale = new Vector3(sunHalf * 2f, sunHalf * 2f, 1f);

            // Moon
            Material moonMat = new Material(bodyShader);
            moonMat.renderQueue = 1020;
            float moonR = SkyDist * Mathf.Tan(0.2725f * Mathf.Deg2Rad) * MoonScale;
            Texture2D moonMap = Resources.Load<Texture2D>("IssView/MoonMap");
            if (moonMap != null) moonMat.mainTexture = moonMap;
            else moonMat.color = new Color(0.5f, 0.5f, 0.48f);
            _moon = MeshObject(_root, "Moon", MapSphere(moonR, 96, 48, false, false), moonMat).transform;

            // Earth: base sphere (ocean colour until the tiles arrive) + tiles + atmosphere shell.
            _earth = new GameObject("Earth").transform;
            _earth.SetParent(_root, false);
            // The tiles are not children of the Earth object: each one is placed by itself every frame, with its
            // position worked out in double precision (see PlaceTiles).
            _tileRoot = new GameObject("Tiles").transform;
            _tileRoot.SetParent(_root, false);
            Material baseMat = new Material(_earthShader);
            baseMat.color = new Color(0.05f, 0.13f, 0.26f);
            baseMat.renderQueue = 1101 + FinestZoom;
            // "Zoom 0": behind every tile, also the coarsest ones (their flat patches sag a little below this sphere).
            baseMat.SetFloat("_Zoom", 0f);
            _base = MeshObject(_earth, "Base", SphereMesh(R, 192, 96, false), baseMat);
            _google.Build(_root);
            Material atmoMat = new Material(atmoShader);
            atmoMat.renderQueue = 1200;
            // The shell only has to enclose the glow (it is computed per pixel from the height of the view ray).
            MeshObject(_earth, "Atmosphere", SphereMesh(R + 170f, 192, 96, false), atmoMat);

            TleSource = "no orbit data yet";
            try
            {
                if (File.Exists(TlePath) && SetTle(File.ReadAllLines(TlePath), "cached TLE"))
                {
                    // A fresh cache is good enough: do not ask the servers again on every launch.
                    double ageH = (DateTime.UtcNow - File.GetLastWriteTimeUtc(TlePath)).TotalHours;
                    if (ageH >= 0.0 && ageH < TleFreshHours) _tleNext = (float)((TleFreshHours - ageH) * 3600.0);
                }
            }
            catch (Exception) { }
            _fakeEpoch = Astro.JulianDate(DateTime.UtcNow);
        }

        // ------------------------------------------------------------------ orbit data

        /// <summary>Applies TLE text (2 or 3 lines). The editor capture calls this too.</summary>
        public bool SetTle(string[] lines, string source)
        {
            if (lines == null) return false;
            string l1 = null, l2 = null;
            for (int i = 0; i < lines.Length; i++)
            {
                string s = lines[i].TrimEnd();
                if (s.StartsWith("1 ")) l1 = s;
                else if (s.StartsWith("2 ")) l2 = s;
            }
            Tle t;
            if (!Tle.TryParse(l1, l2, out t)) return false;
            _tle = t;
            IsRealPosition = true;
            TleSource = source;
            return true;
        }

        void PumpTle(float dt)
        {
            if (!Application.isPlaying) return;
            if (_tleReq != null)
            {
                if (!_tleReq.isDone) return;
                bool ok = _tleReq.result == UnityWebRequest.Result.Success;
                string text = ok ? _tleReq.downloadHandler.text : null;
                _tleReq.Dispose();
                _tleReq = null;
                if (ok && SetTle(text.Split('\n'), TleNames[_tleSource]))
                {
                    try { File.WriteAllText(TlePath, text); } catch (Exception) { }
                    Debug.Log("ISS View: orbit data downloaded from " + TleNames[_tleSource] + ".");
                    _tleSource = 0;
                    _tleNext = 6f * 3600f;              // refresh every 6 hours
                }
                else if (_tleSource + 1 < TleUrls.Length)
                {
                    Debug.LogWarning("ISS View: " + TleNames[_tleSource] + " did not deliver orbit data, trying " + TleNames[_tleSource + 1] + ".");
                    _tleSource++;
                    _tleNext = 0f;
                }
                else
                {
                    if (!IsRealPosition) TleSource = "orbit data could not be downloaded";
                    Debug.LogWarning("ISS View: orbit data download failed; " + (IsRealPosition ? "using the cached TLE." : "showing a SAMPLE orbit, not the real position."));
                    _tleSource = 0;
                    _tleNext = 600f;                    // do not hammer the servers: try again in 10 minutes
                }
                return;
            }
            _tleNext -= dt;
            if (_tleNext > 0f) return;
            _tleReq = UnityWebRequest.Get(TleUrls[_tleSource]);
            _tleReq.timeout = 20;
            _tleReq.SendWebRequest();
        }

        /// <summary>
        /// Moves the clock to the next time the station passes within maxKm (ground distance) of a place, a little
        /// before the closest approach so that the place is ahead of you. Searches the next 5 days. Needs a real TLE.
        /// Returns false (and changes nothing) if there is no orbit data or no such pass.
        /// </summary>
        public bool JumpToPassNear(double latDeg, double lonDeg, double maxKm, DateTime utcNow)
        {
            Tle t = _tle;
            if (t == null) return false;
            V3d place = Astro.DirFromLatLon(latDeg, lonDeg);
            double jd0 = Astro.JulianDate(utcNow);
            const double step = 15.0;
            for (double off = 0; off < 5 * 86400.0; off += step)
            {
                double d = PassDistance(t, jd0, off, place);
                if (d > maxKm) continue;
                // Walk on to the closest approach of this pass.
                double best = off, bestD = d;
                for (double o = off + step; o < off + 1200.0; o += step)
                {
                    double dd = PassDistance(t, jd0, o, place);
                    if (dd > bestD) break;
                    best = o;
                    bestD = dd;
                }
                TimeOffsetSeconds = Math.Max(0.0, best - 60.0);
                return true;
            }
            return false;
        }

        static double PassDistance(Tle t, double jd0, double offsetSeconds, V3d place)
        {
            double jd = jd0 + offsetSeconds / 86400.0;
            return Astro.GroundDistanceKm(Astro.EciToEcef(Astro.SatEci(t, jd), Astro.Gmst(jd)), place);
        }

        // ------------------------------------------------------------------ every frame

        /// <summary>Computes where the station is and places the Earth, Sun, Moon and stars around the viewer.</summary>
        public void Update(DateTime utc, Vector3 camPos, float dt)
        {
            PumpTle(dt);
            double shift = DebugTimeOffsetSeconds + TimeOffsetSeconds;
            // Time in days since J2000: fine enough that the station's position does not tremble (see Astro.DaysJ2000).
            double d2000 = Astro.DaysJ2000(utc) + shift / 86400.0;
            double jd = d2000 + Astro.J2000Jd;
            SimulatedUtc = utc.AddSeconds(shift);
            Tle tle = _tle;
            if (tle == null)
            {
                // Sample orbit: shaped like the station's (51.64° inclination, 15.5 revolutions per day) but its
                // position is NOT the real one.
                tle = new Tle();
                tle.epochJd = _fakeEpoch;
                tle.incl = 51.64 * Astro.Deg;
                tle.raan = 40.0 * Astro.Deg;
                tle.ecc = 0.0005;
                tle.argp = 0.0;
                tle.m0 = 30.0 * Astro.Deg;
                tle.n = 15.5 * 2.0 * Math.PI / 86400.0;
            }
            double gmst = Astro.GmstD(d2000);
            const double step = 1.0 / 86400.0;
            V3d rEci = Astro.SatEciD(tle, d2000), rEci2 = Astro.SatEciD(tle, d2000 + step);
            V3d r = Astro.EciToEcef(rEci, gmst), r2 = Astro.EciToEcef(rEci2, Astro.GmstD(d2000 + step));
            V3d vRel = r2 - r;                                   // velocity relative to the ground (km/s)
            OrbitalSpeedKmS = (rEci2 - rEci).Length;
            // The Earth is drawn as a sphere on which every place lies at its map (geodetic) latitude. The station is
            // put on that sphere where the map has the point below it - at its geodetic latitude and longitude - and
            // at its height above the ellipsoid. (Its direction from the Earth's centre is up to 0.19 degrees, 21 km,
            // off that: taken as it is, the ground below you would be the wrong one.)
            double glat, glon, galt;
            Astro.Geodetic(r, out glat, out glon, out galt);
            V3d up = Astro.DirFromLatLon(glat, glon);
            V3d vHor = vRel - up * V3d.Dot(vRel, up);
            // Speed of the point below the station over the ground (the horizontal speed, scaled down to the surface).
            GroundSpeedKmS = vHor.Length * 6371.0 / (6371.0 + galt);
            V3d fwd = vHor.Normalized;
            r = up * (6371.0 + galt);
            OrbitPeriodMinutes = 2.0 * Math.PI / tle.n / 60.0;
            TleAgeDays = Astro.JulianDate(utc) - tle.epochJd;
            // Free flight: step sideways off the orbit and change height. "Right" of the direction of travel is
            // cross(forward, up) in the (right-handed) Earth-fixed axes.
            double rLen = r.Length;
            _orbitUp = up;
            _orbitFwd = fwd;
            if (_moveSet && _viewValid)
            {
                if (!_free)
                {
                    _free = true;
                    _freeUp = _viewUp;
                    _freeFwd = _viewFwd;
                }
                V3d vr = V3d.Cross(_freeFwd, _freeUp).Normalized;
                V3d nu = (_freeUp + (vr * _moveRight + _freeFwd * _moveForward) * (1.0 / 6371.0)).Normalized;
                // Carry the forward direction along: what is left of it once the part along the new "up" is taken out.
                _freeFwd = (_freeFwd - nu * V3d.Dot(_freeFwd, nu)).Normalized;
                _freeUp = nu;
                if (CrossTrackKm == 0.0 && AlongTrackKm == 0.0) AlongTrackKm = 1e-6;     // no longer "on the orbit"
            }
            CancelMove();
            if (CrossTrackKm != 0.0 || AlongTrackKm != 0.0 || AltitudeOffsetKm != 0.0)
            {
                if (_free)
                {
                    up = _freeUp;
                    fwd = _freeFwd;
                }
                else
                {
                    V3d right = V3d.Cross(fwd, up).Normalized;
                    double a = CrossTrackKm / 6371.0, b = AlongTrackKm / 6371.0;
                    up = (up * Math.Cos(a) + right * Math.Sin(a)).Normalized;
                    fwd = (fwd - up * V3d.Dot(fwd, up)).Normalized;
                    V3d up2 = (up * Math.Cos(b) + fwd * Math.Sin(b)).Normalized;
                    fwd = (fwd * Math.Cos(b) - up * Math.Sin(b)).Normalized;
                    up = up2;
                }
                rLen = Math.Max(6371.0 + MinAltitudeKm, Math.Min(6371.0 + MaxAltitudeKm, rLen + AltitudeOffsetKm));
                r = up * rLen;
            }
            // Real ground: stay above it (this lifts you over a mountain you fly into and lets you down behind it).
            // (With Google's 3D ground: the height of the model itself below you, as read in the last frame.)
            _ownGroundKm = _dem.HeightKm(up);
            GroundHeightKm = _google.Covering && _google.HasGround ? _google.GroundKm : _ownGroundKm;
            double clearance = _google.Covering ? GoogleClearanceKm : GroundClearanceKm;
            GroundLiftKm = 0.0;
            if (rLen < 6371.0 + GroundHeightKm + clearance)
            {
                GroundLiftKm = 6371.0 + GroundHeightKm + clearance - rLen;
                rLen = 6371.0 + GroundHeightKm + clearance;
                r = up * rLen;
            }
            _up = up;
            _heightKm = rLen - 6371.0;
            // On the scene's sphere (see above) the direction "up" is the map position itself.
            double lat = Math.Asin(Math.Max(-1.0, Math.Min(1.0, up.z))) / Astro.Deg, lon = Math.Atan2(up.y, up.x) / Astro.Deg;
            LatitudeDeg = lat;
            LongitudeDeg = lon;
            AltitudeKm = _heightKm;
            V3d east = new V3d(-Math.Sin(lon * Astro.Deg), Math.Cos(lon * Astro.Deg), 0);
            V3d north = V3d.Cross(up, east);
            double heading = Math.Atan2(V3d.Dot(fwd, east), V3d.Dot(fwd, north)) / Astro.Deg;
            HeadingDeg = heading < 0 ? heading + 360.0 : heading;

            // Viewer frame: rotation from Earth-fixed axes to world (Unity) axes. High up the frame is tilted so that
            // the Earth comes in front of you (a rotation about the world X axis that takes "down" towards "ahead").
            double tk = Math.Log(Math.Max(1.0, _heightKm) / 1500.0) / Math.Log(20000.0 / 1500.0);
            tk = Math.Max(0.0, Math.Min(1.0, tk));
            ViewTiltDeg = 78.0 * tk * tk * (3.0 - 2.0 * tk);
            ViewTilt = Quaternion.Euler(-(float)ViewTiltDeg, 0f, 0f);
            Quaternion q = ViewTilt * Quaternion.Inverse(Quaternion.LookRotation(fwd.ToUnity(), up.ToUnity()));
            _q = q;
            _gmst = gmst;
            _earth.localRotation = q;
            _earth.localPosition = -(q * r.ToUnity());
            PlaceTiles(r, up, fwd, q);
            _viewPos = r;
            _viewUp = up;
            _viewFwd = fwd;
            _viewValid = true;

            V3d sunE = Astro.EciToEcef(Astro.SunEci(jd), gmst);
            Vector3 sunW = (q * sunE.ToUnity()).normalized;
            SunDirection = sunW;
            Shader.SetGlobalVector("_IssSunDir", new Vector4(sunW.x, sunW.y, sunW.z, 0f));
            Shader.SetGlobalVector("_IssEarthCentre", _earth.position);
            Shader.SetGlobalFloat("_IssAlwaysDay", AlwaysDay ? 1f : 0f);
            Shader.SetGlobalFloat("_IssFinestZoom", _finest);
            Shader.SetGlobalFloat("_IssViewHeight", (float)_heightKm);
            // The light on rock faces comes from where the Sun is, but never from lower than 35 degrees above your
            // horizon: in the "always day" lighting the real Sun may be low or below it, and the faces would be flat.
            Vector3 upW = (q * up.ToUnity()).normalized;
            float sunEl = Vector3.Dot(sunW, upW);
            Vector3 cliffLight = sunW;
            if (sunEl < 0.5736f)
            {
                Vector3 flat = sunW - upW * sunEl;
                flat = flat.sqrMagnitude > 1e-6f ? flat.normalized : Vector3.Cross(upW, Vector3.right).normalized;
                cliffLight = flat * 0.8192f + upW * 0.5736f;
            }
            Shader.SetGlobalVector("_IssCliffLight", new Vector4(cliffLight.x, cliffLight.y, cliffLight.z, 0f));
            // The point below you in the Earth's own axes: the tiles blend into the next coarser level by their
            // distance from it.
            Vector3 upU = up.ToUnity();
            Shader.SetGlobalVector("_IssUpDir", new Vector4(upU.x, upU.y, upU.z, 0f));
            // In the Earth's shadow: on the far side from the Sun and inside the shadow cylinder.
            double along = V3d.Dot(r, sunE);
            InSunlight = along > 0 || (r - sunE * along).Length > 6371.0;

            _sun.position = camPos + sunW * SkyDist;
            _sun.rotation = Quaternion.LookRotation(sunW, Vector3.up);

            V3d moonRel = Astro.EciToEcef(Astro.MoonEci(jd), gmst) - r;       // as seen from the station
            Vector3 moonW = (q * moonRel.Normalized.ToUnity()).normalized;
            MoonDirection = moonW;
            _moon.position = camPos + moonW * (SkyDist + 100f);
            // The Moon always shows the same face to the Earth; its north pole is close to the pole of the ecliptic
            // (libration and the 1.5 degree tilt are left out).
            V3d moonE = Astro.EciToEcef(Astro.MoonEci(jd), gmst);
            const double ecl = 23.439 * Astro.Deg;
            V3d moonNorth = Astro.EciToEcef(new V3d(0, -Math.Sin(ecl), Math.Cos(ecl)), gmst);
            _moon.rotation = Quaternion.LookRotation(q * (moonE * -1.0).Normalized.ToUnity(), q * moonNorth.ToUnity());

            Vector3 sx = q * Astro.EciToEcef(new V3d(1, 0, 0), gmst).ToUnity();
            Vector3 sz = q * Astro.EciToEcef(new V3d(0, 0, 1), gmst).ToUnity();
            _stars.position = camPos;
            _stars.rotation = Quaternion.LookRotation(sx, sz);
            // Stars are a little dimmer on the day side (glare).
            // Inside the lower atmosphere the daytime sky hides them.
            bool daySky = AlwaysDay || InSunlight;
            float starFade = daySky ? Mathf.Clamp01((float)(_heightKm - 12.0) / 60f) : 1f;
            StarVisibility = starFade;
            _starMat.SetFloat("_Brightness", (InSunlight ? 1.2f : 1.8f) * starFade);

            _selectT += dt;
            if (_selectT >= 1f)
            {
                _selectT = 0f;
                SelectTiles();
            }
            PumpTiles();
            PumpNight();
            // Close to the ground Google's 3D tiles take the place of the scene's own tiles and of the sea level sphere.
            _google.Update(LatitudeDeg, LongitudeDeg, _heightKm, _heightKm - GroundHeightKm, _ownGroundKm, HeadingDeg, ViewTiltDeg > 0.01);
            bool own = !_google.Covering;
            if (_tileRoot.gameObject.activeSelf != own) _tileRoot.gameObject.SetActive(own);
            if (_base != null && _base.activeSelf != own) _base.SetActive(own);
        }

        /// <summary>
        /// City lights (real day / night lighting only): gives every shown tile the lights tile that covers it, as
        /// these arrive. The lights go down to zoom 8; a finer Earth tile uses the part of its zoom 8 ancestor.
        /// </summary>
        void PumpNight()
        {
            _night.Pump();
            if (AlwaysDay) return;
            foreach (KeyValuePair<long, Tile> kv in _tiles)
            {
                Tile t = kv.Value;
                if (t.state != 2 || t.nightKey != 0 || t.mat == null) continue;
                int zn = Math.Min(t.z, NightLights.MaxZoom), s = t.z - zn, xn = t.x >> s, yn = t.y >> s;
                Texture2D tex = _night.Get(zn, xn, yn);
                if (tex == null) continue;
                t.nightKey = NightLights.Key(zn, xn, yn);
                _night.AddRef(t.nightKey);
                float k = 1f / (1 << s);
                t.mat.SetTexture("_NightTex", tex);
                t.mat.SetVector("_NightST", new Vector4(k, k, (t.x - (xn << s)) * k, 1f - (t.y - (yn << s) + 1) * k));
            }
        }

        // ------------------------------------------------------------------ places

        /// <summary>
        /// Where a point of the Earth (from its centre, km, Earth-fixed axes) is in the scene, worked out in double
        /// precision like the tiles (see PlaceTiles), so that it does not tremble when you are close to it.
        /// </summary>
        public Vector3 ToWorld(V3d p)
        {
            V3d up = _viewUp, fwd = _viewFwd, r = _viewPos;
            double ux = up.x, uy = up.z, uz = up.y, fx = fwd.x, fy = fwd.z, fz = fwd.y;
            double rx = uy * fz - uz * fy, ry = uz * fx - ux * fz, rz = ux * fy - uy * fx;
            double tilt = -ViewTiltDeg * Astro.Deg, ct = Math.Cos(tilt), st = Math.Sin(tilt);
            double dx = p.x - r.x, dy = p.z - r.z, dz = p.y - r.y;
            double x = dx * rx + dy * ry + dz * rz, y = dx * ux + dy * uy + dz * uz, z = dx * fx + dy * fy + dz * fz;
            return new Vector3((float)x, (float)(y * ct - z * st), (float)(y * st + z * ct));
        }

        /// <summary>Height of the ground above sea level (km) at a point of the globe, as far as height data is loaded.</summary>
        public double GroundHeightAt(V3d dir) { return _dem.HeightKm(dir.Normalized); }

        /// <summary>
        /// Free flight to a place: puts you backKm short of the point above it (seen along the direction of travel),
        /// so that the place lies ahead of you. Your height is left as it is.
        /// The position is kept as a sideways and a forward step from the station's orbit: sideways first, by the
        /// angle a about the direction of travel, then forward by the angle b.
        /// </summary>
        public void GoTo(V3d place, double backKm)
        {
            EndFreeFlight();
            SolveOffsets(place, backKm);
        }

        /// <summary>Sets the sideways and forward steps from the orbit that put you above a point of the globe.</summary>
        void SolveOffsets(V3d place, double backKm)
        {
            V3d p = place.Normalized, u0 = _orbitUp, f0 = _orbitFwd, r0 = V3d.Cross(f0, u0).Normalized;
            double b = Math.Asin(Math.Max(-1.0, Math.Min(1.0, V3d.Dot(p, f0))));
            double a = Math.Atan2(V3d.Dot(p, r0), V3d.Dot(p, u0));
            CrossTrackKm = a * 6371.0;
            AlongTrackKm = b * 6371.0 - backKm;
            if (CrossTrackKm == 0.0 && AlongTrackKm == 0.0) AlongTrackKm = 1e-6;       // "on the orbit" means ISS mode
        }

        double _moveRight, _moveForward;
        bool _moveSet, _viewValid;
        // Free flight: where you are (the direction of the point below you) and which way the scene's +Z points,
        // both in the Earth's own axes. Kept as they are, not as steps from the orbit: those two angles are like
        // longitude and latitude, with a pole 10 000 km ahead of the station where the direction "forward" is
        // undefined - flying on through it made the view spin and tremble.
        bool _free;
        V3d _freeUp, _freeFwd;

        /// <summary>
        /// Free flight: move over the ground by so many km to your right and ahead, in the axes you see (the scene's
        /// +X and +Z). The step is taken from the point you are above now, in exactly that direction; your forward
        /// direction is carried along with you (kept level, not turned).
        /// From the first call on you are held against the Earth: the station's own motion no longer carries you.
        /// Call it every frame of free flight with the drift you want; EndFreeFlight or GoTo ends it.
        /// </summary>
        public void MoveKm(double rightKm, double forwardKm)
        {
            _moveRight += rightKm;
            _moveForward += forwardKm;
            _moveSet = true;
        }

        void CancelMove()
        {
            _moveRight = _moveForward = 0.0;
            _moveSet = false;
        }

        /// <summary>Back to a position given by the orbit (going back to the station, flying to a place).</summary>
        public void EndFreeFlight()
        {
            CancelMove();
            _free = false;
        }

        // ------------------------------------------------------------------ tiles

        V3d _viewPos, _viewUp = new V3d(0, 0, 1), _viewFwd = new V3d(1, 0, 0);

        /// <summary>
        /// The ground a line of sight meets: the point where a ray from your position in the given direction (world
        /// axes, e.g. through the mouse pointer) first touches the relief, found by walking along the ray over the
        /// loaded height data. Gives that point's own latitude and longitude (degrees) and the height of the ground
        /// there above sea level (km), not the values of the point below you. False if the ray misses the Earth.
        /// </summary>
        public bool GroundAlong(Vector3 worldDir, out double latDeg, out double lonDeg, out double groundKm)
        {
            latDeg = lonDeg = groundKm = 0.0;
            if (worldDir.sqrMagnitude < 1e-12f) return false;
            // With Google's 3D ground: the point of the model itself that the line of sight meets.
            Vector3 gp;
            if (_google.Raycast(worldDir, out gp))
            {
                V3d u = _viewUp, f = _viewFwd;
                V3d rgt = new V3d(u.z * f.y - u.y * f.z, u.x * f.z - u.z * f.x, u.y * f.x - u.x * f.y);    // right of the direction of travel
                V3d pe = _viewPos + rgt * gp.x + u * gp.y + f * gp.z;
                double len = pe.Length;
                latDeg = Math.Asin(Math.Max(-1.0, Math.Min(1.0, pe.z / len))) / Astro.Deg;
                lonDeg = Math.Atan2(pe.y, pe.x) / Astro.Deg;
                groundKm = len - 6371.0;
                return true;
            }
            // World axes -> viewer frame without the view tilt -> Earth-fixed axes (the inverse of PlaceTiles).
            double a = ViewTiltDeg * Astro.Deg, ca = Math.Cos(a), sa = Math.Sin(a);
            double x = worldDir.x, y = worldDir.y * ca - worldDir.z * sa, z = worldDir.y * sa + worldDir.z * ca;
            V3d up = _viewUp, fwd = _viewFwd;
            double ux = up.x, uy = up.z, uz = up.y, fx = fwd.x, fy = fwd.z, fz = fwd.y;
            double rx = uy * fz - uz * fy, ry = uz * fx - ux * fz, rz = ux * fy - uy * fx;
            V3d d = new V3d(x * rx + y * ux + z * fx, x * rz + y * uz + z * fz, x * ry + y * uy + z * fy).Normalized;
            V3d o = _viewPos;
            // Start where the ray enters the shell that holds all relief (nothing on Earth is higher than 9 km).
            const double top = 6371.0 + 9.5;
            double b = V3d.Dot(o, d), c = V3d.Dot(o, o), t = 0.0;
            if (c > top * top)
            {
                double disc = b * b - (c - top * top);
                if (disc < 0.0) return false;
                t = -b - Math.Sqrt(disc);
                if (t < 0.0) return false;
            }
            double prev = t;
            for (int i = 0; i < 600; i++)
            {
                V3d p = o + d * t;
                double len = p.Length;
                double alt = len - 6371.0 - _dem.HeightKm(p * (1.0 / len));
                if (alt <= 0.0)
                {
                    // Passed through the surface between the last two steps: close in on the crossing.
                    double lo = prev, hi = t;
                    for (int k = 0; k < 24; k++)
                    {
                        double mid = 0.5 * (lo + hi);
                        V3d m = o + d * mid;
                        double ml = m.Length;
                        if (ml - 6371.0 - _dem.HeightKm(m * (1.0 / ml)) <= 0.0) hi = mid; else lo = mid;
                    }
                    V3d hit = (o + d * hi).Normalized;
                    latDeg = Math.Asin(Math.Max(-1.0, Math.Min(1.0, hit.z))) / Astro.Deg;
                    lonDeg = Math.Atan2(hit.y, hit.x) / Astro.Deg;
                    groundKm = _dem.HeightKm(hit);
                    return true;
                }
                if (len > top + 0.01 && V3d.Dot(p, d) > 0.0) return false;      // out of the shell again: sky
                prev = t;
                t += Math.Max(0.003, alt * 0.4);
            }
            return false;
        }

        /// <summary>
        /// Puts every shown tile in its place. A tile's position relative to you is the small difference of two
        /// 6371 km long vectors; in single precision (the transform of a parent "Earth" object) that difference is only
        /// good to about a metre and changes from frame to frame, which makes the ground tremble when you are a few
        /// hundred metres above it. So it is worked out here in double precision, tile by tile.
        /// r = your position, up / fwd = the viewer frame's axes (all Earth-fixed), q = the same frame as a rotation.
        /// </summary>
        bool Shown(int z, int x, int y)
        {
            Tile c;
            return _tiles.TryGetValue(Key(z, x, y), out c) && c.state == 2;
        }

        void PlaceTiles(V3d r, V3d up, V3d fwd, Quaternion q)
        {
            // The viewer frame in Unity's axes (Y and Z swapped): right = cross(up, forward).
            double ux = up.x, uy = up.z, uz = up.y, fx = fwd.x, fy = fwd.z, fz = fwd.y;
            double rx = uy * fz - uz * fy, ry = uz * fx - ux * fz, rz = ux * fy - uy * fx;
            double tilt = -ViewTiltDeg * Astro.Deg, ct = Math.Cos(tilt), st = Math.Sin(tilt);
            foreach (KeyValuePair<long, Tile> kv in _tiles)
            {
                Tile t = kv.Value;
                if (t.state != 2 || t.go == null) continue;
                // A tile whose four quarters are all shown by finer tiles is not drawn at all. (Two levels of
                // detail have different shapes; drawn on top of each other, parts of the coarser one would stick
                // out around the finer one. Where only some quarters are there - at the edge of the finer level -
                // the finer tiles have taken the coarser shape, see the Earth shader.)
                bool covered = t.z >= BaseZoom + 2 && t.z < FinestZoom
                               && Shown(t.z + 1, t.x * 2, t.y * 2) && Shown(t.z + 1, t.x * 2 + 1, t.y * 2)
                               && Shown(t.z + 1, t.x * 2, t.y * 2 + 1) && Shown(t.z + 1, t.x * 2 + 1, t.y * 2 + 1);
                if (t.rend != null && t.rend.enabled == covered) t.rend.enabled = !covered;
                if (covered) continue;
                double dx = t.origin.x - r.x, dy = t.origin.z - r.z, dz = t.origin.y - r.y;      // Unity axes
                double x = dx * rx + dy * ry + dz * rz;
                double y = dx * ux + dy * uy + dz * uz;
                double z = dx * fx + dy * fy + dz * fz;
                // The view tilt: a rotation about the X axis.
                t.go.transform.SetLocalPositionAndRotation(
                    new Vector3((float)x, (float)(y * ct - z * st), (float)(y * st + z * ct)), q);
            }
        }

        static long Key(int z, int x, int y) { return ((long)z << 40) | ((long)x << 20) | (long)y; }

        static double TileLat(double yFrac)
        {
            return Math.Atan(Math.Sinh(Math.PI * (1.0 - 2.0 * yFrac))) / Astro.Deg;
        }

        static double LatToYFrac(double latDeg)
        {
            double la = Math.Max(-85.0, Math.Min(85.0, latDeg)) * Astro.Deg;
            return (1.0 - Math.Log(Math.Tan(la) + 1.0 / Math.Cos(la)) / Math.PI) * 0.5;
        }

        void SelectTiles()
        {
            _stamp++;
            double lat = Math.Asin(_up.z) / Astro.Deg, lon = Math.Atan2(_up.y, _up.x) / Astro.Deg;
            // By the height above the real ground: over a mountain you are closer to it than your altitude says.
            double aboveGround = Math.Max(0.15, _heightKm - GroundHeightKm);
            int finest = Mathf.Clamp(9 - Mathf.RoundToInt((float)Math.Log(aboveGround / 420.0, 2.0)), BaseZoom + 2, FinestZoom);
            // While flying fast only coarse tiles are requested, finer ones could not arrive in time anyway.
            if (Math.Abs(WarpRate) > 15.0) finest = Math.Min(finest, 5);
            // While Google's 3D tiles are shown the scene's own tiles are hidden: only the coarser ones are kept up
            // (they are what you see first when you climb out again); the fine ones would be downloaded for nothing.
            if (_google.Covering) finest = Math.Min(finest, 11);
            _finest = finest;
            // The height data around you is asked for by itself (normally it comes with the tiles): the limit above
            // the ground, the labels and the height under the pointer need it also when no fine tiles are loaded.
            for (int ze = 9; ze <= Elevation.MaxZoom; ze += 2)
            {
                int ne = 1 << ze;
                int px = (int)Math.Floor((lon + 180.0) / 360.0 * ne * Elevation.Size), py = (int)Math.Floor(LatToYFrac(lat) * ne * Elevation.Size);
                _dem.RequestArea(ze, px - 300, py - 300, px + 300, py + 300);
            }
            double horizonKm = 6371.0 * Math.Acos(6371.0 / (6371.0 + Math.Max(0.5, _heightKm)));
            for (int z = BaseZoom; z <= FinestZoom; z++)
            {
                // A level is needed if it is the base, or fine enough and the next finer level does not already
                // reach the horizon.
                bool active = z == BaseZoom || (z >= BaseZoom + 2 && z <= finest && (z == finest || ZoomRadiusKm(z + 1) < horizonKm));
                _zoomActive[z] = active;
                if (!active) continue;
                int n = 1 << z;
                if (z == BaseZoom)
                {
                    for (int y = 0; y < n; y++)
                        for (int x = 0; x < n; x++) Want(z, x, y);
                    continue;
                }
                float rad = ZoomRadiusKm(z);
                double span = Math.Min(89.0, rad / 111.19 + 360.0 / n);    // latitude range (degrees) plus one tile
                int y0 = Mathf.Clamp((int)Math.Floor(LatToYFrac(lat + span) * n), 0, n - 1);
                int y1 = Mathf.Clamp((int)Math.Floor(LatToYFrac(lat - span) * n), 0, n - 1);
                double lonSpan = Math.Min(180.0, span / Math.Max(0.12, Math.Cos(Math.Min(85.0, Math.Abs(lat) + span) * Astro.Deg)));
                int x0 = (int)Math.Floor((lon - lonSpan + 180.0) / 360.0 * n);
                int x1 = (int)Math.Floor((lon + lonSpan + 180.0) / 360.0 * n);
                if (x1 - x0 >= n) { x0 = 0; x1 = n - 1; }
                for (int y = y0; y <= y1; y++)
                    for (int xi = x0; xi <= x1; xi++)
                    {
                        int x = ((xi % n) + n) % n;
                        double latc = TileLat((y + 0.5) / n), lonc = (x + 0.5) / n * 360.0 - 180.0;
                        V3d c = Astro.DirFromLatLon(latc, lonc);
                        float half = (float)(0.75 * 40075.0 * Math.Cos(latc * Astro.Deg) / n);
                        if (Astro.GroundDistanceKm(_up, c) <= rad + half) Want(z, x, y);
                    }
            }
            // Release tiles that are no longer wanted and are clearly out of range (the margin avoids flicker at the edge).
            _remove.Clear();
            foreach (KeyValuePair<long, Tile> kv in _tiles)
            {
                Tile t = kv.Value;
                if (t.stamp == _stamp || t.z == BaseZoom) continue;
                if (!_zoomActive[t.z]
                    || Astro.GroundDistanceKm(_up, t.centre) > ZoomRadiusKm(t.z) * 1.2f + t.halfDiagKm) _remove.Add(kv.Key);
            }
            for (int i = 0; i < _remove.Count; i++)
            {
                Tile t = _tiles[_remove[i]];
                _tiles.Remove(_remove[i]);
                _pending.Remove(t);
                DestroyTile(t);
            }
        }

        void Want(int z, int x, int y)
        {
            long key = Key(z, x, y);
            Tile t;
            if (_tiles.TryGetValue(key, out t))
            {
                t.stamp = _stamp;
                return;
            }
            t = new Tile();
            t.z = z; t.x = x; t.y = y;
            t.stamp = _stamp;
            int n = 1 << z;
            double latc = TileLat((y + 0.5) / n), lonc = (x + 0.5) / n * 360.0 - 180.0;
            t.centre = Astro.DirFromLatLon(latc, lonc);
            t.halfDiagKm = (float)(0.75 * 40075.0 * Math.Cos(latc * Astro.Deg) / n);
            _tiles[key] = t;
            _pending.Add(t);
        }

        static string TilePath(Tile t)
        {
            return Path.Combine(Path.Combine(Path.Combine(CacheDir, t.z.ToString()), t.y.ToString()), t.x + ".jpg");
        }

        static string TileAddress(Tile t)
        {
            return TileUrl + t.z + "/" + t.y + "/" + t.x;
        }

        /// <summary>
        /// (address, file path) of the wanted imagery and height tiles that are not on disk yet; the editor capture
        /// downloads them itself.
        /// </summary>
        public List<KeyValuePair<string, string>> MissingTiles()
        {
            List<KeyValuePair<string, string>> list = new List<KeyValuePair<string, string>>();
            HashSet<string> seen = new HashSet<string>();
            for (int i = 0; i < _pending.Count; i++)
            {
                Tile t = _pending[i];
                if (!File.Exists(TilePath(t)))
                    list.Add(new KeyValuePair<string, string>(TileAddress(t), TilePath(t)));
                if (t.z < DemMinZoom) continue;
                int ze = t.z - DemShift, gx = t.x * DemGrid, gy = t.y * DemGrid;
                Elevation.AreaFiles(ze, gx, gy, gx + DemGrid, gy + DemGrid, list, seen);
                Elevation.AreaFiles(ze - 1, gx >> 1, gy >> 1, (gx >> 1) + DemGrid / 2, (gy >> 1) + DemGrid / 2, list, seen);
            }
            return list;
        }

        /// <summary>
        /// Are the heights for a tile there? 2 = yes (or the level is drawn flat), 0 = still on their way. A tile needs
        /// its own 17 x 17 heights (the last row and column belong to the neighbouring height tile when the tile lies
        /// on its edge) and the 9 x 9 heights of the next coarser level, which it blends into towards the edge of its
        /// level.
        /// </summary>
        int DemFor(Tile t)
        {
            if (t.z < DemMinZoom) return 2;
            int ze = t.z - DemShift, gx = t.x * DemGrid, gy = t.y * DemGrid;
            int own = _dem.RequestArea(ze, gx, gy, gx + DemGrid, gy + DemGrid);
            int coarse = _dem.RequestArea(ze - 1, gx >> 1, gy >> 1, (gx >> 1) + DemGrid / 2, (gy >> 1) + DemGrid / 2);
            return own == 0 || coarse == 0 ? 0 : 2;
        }

        /// <summary>Shown tiles per zoom and how far the nearest one is from the point below you (for the capture log).</summary>
        public string TileSummary()
        {
            int[] count = new int[FinestZoom + 1];
            double[] near = new double[FinestZoom + 1];
            for (int z = 0; z <= FinestZoom; z++) near[z] = 1e9;
            foreach (KeyValuePair<long, Tile> kv in _tiles)
            {
                Tile t = kv.Value;
                if (t.state != 2) continue;
                count[t.z]++;
                near[t.z] = Math.Min(near[t.z], Astro.GroundDistanceKm(_up, t.centre));
            }
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int z = 0; z <= FinestZoom; z++)
                if (count[z] > 0) sb.Append("z").Append(z).Append(": ").Append(count[z]).Append(" (nearest ").Append(near[z].ToString("F1")).Append(" km)  ");
            return sb.ToString();
        }

        void PumpTiles()
        {
            _dem.Pump();
            // 1) Finished downloads (decode at most 2 images per frame).
            int budget = 2;
            foreach (KeyValuePair<long, Tile> kv in _tiles)
            {
                if (budget <= 0) break;
                Tile t = kv.Value;
                if (t.state != 1 || t.req == null || !t.req.isDone) continue;
                bool ok = t.req.result == UnityWebRequest.Result.Success;
                byte[] data = ok ? t.req.downloadHandler.data : null;
                bool none = !ok && t.z > SureZoom && t.req.responseCode == 404;
                t.req.Dispose();
                t.req = null;
                _downloading--;
                if (none) t.state = 4;                              // the imagery does not go this fine here
                else if (ok && data != null && data.Length > 200)
                {
                    try
                    {
                        string path = TilePath(t);
                        Directory.CreateDirectory(Path.GetDirectoryName(path));
                        File.WriteAllBytes(path, data);
                    }
                    catch (Exception) { }
                    if (DemFor(t) != 0)
                    {
                        Show(t, data);
                        budget--;
                    }
                    else
                    {
                        // The heights are not there yet: wait in the queue; the image is read back from disk then.
                        t.state = 0;
                        _pending.Add(t);
                    }
                }
                else Fail(t);
            }
            // 2) Failed tiles go back to the queue after a while.
            if (_failed > 0)
                foreach (KeyValuePair<long, Tile> kv in _tiles)
                {
                    Tile t = kv.Value;
                    if (t.state == 3 && Time.realtimeSinceStartup > t.retryAt)
                    {
                        t.state = 0;
                        _failed--;
                        _pending.Add(t);
                    }
                }
            // 3) Waiting tiles, coarse levels first. A tile that is on disk is loaded from there; otherwise it is
            //    downloaded (at most 6 at a time). A tile that cannot start right now does not block the ones behind it.
            _pending.Sort((a, b) => a.z.CompareTo(b.z));
            for (int i = 0; i < _pending.Count; i++)
            {
                Tile t = _pending[i];
                string path = TilePath(t);
                if (File.Exists(path))
                {
                    if (budget <= 0) continue;
                    if (DemFor(t) == 0) continue;                   // wait for the heights
                    _pending.RemoveAt(i--);
                    byte[] data = null;
                    try { data = File.ReadAllBytes(path); } catch (Exception) { }
                    if (data != null && data.Length > 200)
                    {
                        Show(t, data);
                        budget--;
                    }
                    else
                    {
                        try { File.Delete(path); } catch (Exception) { }
                        Fail(t);
                    }
                }
                else if (Application.isPlaying && _downloading < 6)
                {
                    _pending.RemoveAt(i--);
                    t.req = UnityWebRequest.Get(TileAddress(t));
                    t.req.timeout = 25;
                    t.req.SendWebRequest();
                    t.state = 1;
                    _downloading++;
                }
                if (budget <= 0 && _downloading >= 6) break;
            }
        }

        void Fail(Tile t)
        {
            t.state = 3;
            t.retryAt = Time.realtimeSinceStartup + 20f;
            _failed++;
        }

        void Show(Tile t, byte[] jpg)
        {
            // The picture is looked at before it is shown (see Survey), so it is kept readable until then.
            Texture2D tex = new Texture2D(2, 2, TextureFormat.RGB24, true);
            if (!tex.LoadImage(jpg, false))
            {
                Kill(tex);
                Fail(t);
                return;
            }
            if (Survey(tex, out t.mean) && t.z > SureZoom)
            {
                Kill(tex);
                t.state = 4;
                return;
            }
            tex.Apply(true, true);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            // Sharp towards the horizon too (the ground is mostly seen at a slant).
            tex.anisoLevel = Application.isMobilePlatform ? 8 : 16;
            t.tex = tex;
            t.origin = t.centre * R;
            t.mesh = TileMesh(t, t.z >= DemMinZoom ? _dem : null);
            t.mat = new Material(_earthShader);
            t.mat.mainTexture = tex;
            t.mat.SetVector("_TileCentre", t.origin.ToUnity());
            // The colour cliffs are drawn in: the average colour of the country around, taken from the tile of zoom
            // 12 (about 10 km wide) that this one lies in, or the coarsest finer one that is shown.
            Color rock = t.mean;
            for (int za = Math.Min(12, t.z); za < t.z; za++)
            {
                Tile a;
                int sh = t.z - za;
                if (!_tiles.TryGetValue(Key(za, t.x >> sh, t.y >> sh), out a) || a.state != 2) continue;
                rock = a.mean;
                break;
            }
            t.mat.SetColor("_RockColor", rock);
            t.mat.SetFloat("_Zoom", t.z);
            t.mat.SetFloat("_MorphRadius", ZoomRadiusKm(t.z));
            t.mat.renderQueue = 1100 + FinestZoom - t.z;  // finer zoom is drawn first and keeps its pixels (stencil)
            t.go = MeshObject(_tileRoot, "Tile " + t.z + "/" + t.x + "/" + t.y, t.mesh, t.mat);
            t.rend = t.go.GetComponent<MeshRenderer>();
            // Out of sight until PlaceTiles puts it in its place (on the next frame at the latest).
            t.go.transform.localPosition = new Vector3(0f, -1e7f, 0f);
            t.state = 2;
            _ready++;
        }

        /// <summary>
        /// Looks at a tile's picture (every 8th pixel): gives its average colour, and returns true if it has no colour
        /// at all (every sampled pixel is grey). Where the imagery does not go as fine as the zoom asked for, the
        /// service sends such a grey picture with a "no data" text instead of an error; a tile of the finest levels
        /// is then left out. Real ground that happens to be pure grey only loses one level of sharpness.
        /// </summary>
        static bool Survey(Texture2D tex, out Color mean)
        {
            mean = new Color(0.5f, 0.5f, 0.5f, 1f);
            int w = tex.width, h = tex.height;
            if (w < 64 || h < 64) return true;
            Color32[] px = tex.GetPixels32();
            bool grey = true;
            long r = 0, g = 0, b = 0, count = 0;
            for (int y = 4; y < h; y += 8)
                for (int x = 4; x < w; x += 8)
                {
                    Color32 c = px[y * w + x];
                    r += c.r; g += c.g; b += c.b; count++;
                    int hi = Math.Max(c.r, Math.Max(c.g, c.b)), lo = Math.Min(c.r, Math.Min(c.g, c.b));
                    if (hi - lo > 12) grey = false;
                }
            if (count > 0) mean = new Color(r / (255f * count), g / (255f * count), b / (255f * count), 1f);
            return grey;
        }

        /// <summary>The point of a relief tile's grid (grid step i, j; may lie one step outside the tile), from the Earth's centre.</summary>
        static V3d GridPoint(Tile t, Elevation dem, int i, int j)
        {
            int n = 1 << t.z;
            double lat = TileLat((t.y + (double)j / DemGrid) / n), lon = (t.x + (double)i / DemGrid) / n * 360.0 - 180.0;
            return Astro.DirFromLatLon(lat, lon) * ((double)R + dem.Pixel(t.z - DemShift, t.x * DemGrid + i, t.y * DemGrid + j));
        }

        /// <summary>
        /// A curved patch of the globe covering one Web Mercator tile. With height data the patch gets the real
        /// relief (17 x 17 heights; the edges are read from the same pixels as the neighbouring tiles, so they fit).
        /// Every vertex also carries, in the second UV set, how much higher the next coarser level's surface is at
        /// that spot; the shader adds that towards the outer edge of the level, so that where a level ends its
        /// surface is exactly the coarser one's and the two join without a step.
        /// A skirt hangs down from the edges; it only shows while a neighbour is still loading.
        /// The vertices are measured from the tile's own origin (t.origin), not from the centre of the Earth, and are
        /// worked out in double precision: see PlaceTiles.
        /// </summary>
        static Mesh TileMesh(Tile t, Elevation dem)
        {
            bool relief = dem != null;
            int g = relief ? DemGrid : (t.z <= 5 ? 16 : 8);
            int n = 1 << t.z;
            int row = g + 1, grid = row * row;
            int ze = t.z - DemShift, gx0 = t.x * DemGrid, gy0 = t.y * DemGrid;
            Vector3[] v = new Vector3[grid + (relief ? 4 * row : 0)];
            Vector2[] uv = new Vector2[v.Length];
            Vector2[] morph = relief ? new Vector2[v.Length] : null;
            float[] h = new float[grid];
            V3d[] dir = new V3d[grid];
            Vector3[] nrm = new Vector3[v.Length];
            for (int j = 0; j <= g; j++)
            {
                double lat = TileLat((t.y + (double)j / g) / n);
                for (int i = 0; i <= g; i++)
                {
                    double lon = (t.x + (double)i / g) / n * 360.0 - 180.0;
                    int k = j * row + i;
                    if (relief)
                    {
                        int cx = gx0 + i, cy = gy0 + j;
                        h[k] = dem.Pixel(ze, cx, cy);
                        // The coarser level's surface here. Its grid points are the even ones; in between, its
                        // triangles are flat: along an edge the mean of the two ends, in the middle of a square the
                        // mean of the two corners its diagonal joins (upper right and lower left).
                        int u0 = cx >> 1, v0 = cy >> 1;
                        bool ox = (cx & 1) != 0, oy = (cy & 1) != 0;
                        float c;
                        if (!ox && !oy) c = dem.Pixel(ze - 1, u0, v0);
                        else if (ox && !oy) c = 0.5f * (dem.Pixel(ze - 1, u0, v0) + dem.Pixel(ze - 1, u0 + 1, v0));
                        else if (!ox) c = 0.5f * (dem.Pixel(ze - 1, u0, v0) + dem.Pixel(ze - 1, u0, v0 + 1));
                        else c = 0.5f * (dem.Pixel(ze - 1, u0 + 1, v0) + dem.Pixel(ze - 1, u0, v0 + 1));
                        morph[k] = new Vector2(c - h[k], 0f);
                    }
                    dir[k] = Astro.DirFromLatLon(lat, lon);
                    v[k] = (dir[k] * ((double)R + h[k]) - t.origin).ToUnity();
                    // The surface normal, from the heights one grid step to each side. These are read across the
                    // tile's edge too, so neighbouring tiles get the same normal along their shared edge (normals
                    // worked out from the tile's own triangles would not, and the shading would show every tile).
                    V3d nv = dir[k];
                    if (relief)
                    {
                        V3d c2 = V3d.Cross(GridPoint(t, dem, i + 1, j) - GridPoint(t, dem, i - 1, j),
                                           GridPoint(t, dem, i, j + 1) - GridPoint(t, dem, i, j - 1)).Normalized;
                        if (c2.Length > 0.5) nv = V3d.Dot(c2, dir[k]) < 0.0 ? c2 * -1.0 : c2;
                    }
                    nrm[k] = nv.ToUnity();
                    uv[k] = new Vector2((float)i / g, 1f - (float)j / g);
                }
            }
            int[] tri = new int[g * g * 6 + (relief ? 4 * g * 12 : 0)];
            int q = 0;
            for (int j = 0; j < g; j++)
                for (int i = 0; i < g; i++)
                {
                    int a = j * row + i, b = a + 1, c = a + row, d = c + 1;
                    tri[q++] = a; tri[q++] = b; tri[q++] = c;
                    tri[q++] = b; tri[q++] = d; tri[q++] = c;
                }
            // The surface triangles all turn the same way; make them face outward. (Done on the surface only.)
            FaceOutward(v, tri, true, t.origin.ToUnity());
            if (relief)
            {
                // Skirt: a copy of each edge, lowered, joined to the edge by a wall that is visible from both sides.
                float drop = Mathf.Max(0.05f, (float)(40075.0 / n * 0.04));
                for (int e = 0; e < 4; e++)
                    for (int s = 0; s <= g; s++)
                    {
                        int src = e == 0 ? s : e == 1 ? g * row + s : e == 2 ? s * row : s * row + g;
                        int dst = grid + e * row + s;
                        v[dst] = (dir[src] * ((double)R + h[src] - drop) - t.origin).ToUnity();
                        uv[dst] = uv[src];
                        morph[dst] = morph[src];
                        nrm[dst] = nrm[src];
                        if (s == g) continue;
                        int src2 = e == 0 ? s + 1 : e == 1 ? g * row + s + 1 : e == 2 ? (s + 1) * row : (s + 1) * row + g;
                        int dst2 = dst + 1;
                        tri[q++] = src; tri[q++] = src2; tri[q++] = dst;
                        tri[q++] = src2; tri[q++] = dst2; tri[q++] = dst;
                        tri[q++] = src; tri[q++] = dst; tri[q++] = src2;
                        tri[q++] = src2; tri[q++] = dst; tri[q++] = dst2;
                    }
            }
            Mesh m = new Mesh();
            m.vertices = v;
            m.uv = uv;
            if (relief) m.uv2 = morph;
            m.triangles = tri;
            m.RecalculateBounds();
            m.normals = nrm;                        // the shader tells cliffs from flat ground by them
            return m;
        }

        static void Kill(UnityEngine.Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(o); else UnityEngine.Object.DestroyImmediate(o);
        }

        void DestroyTile(Tile t)
        {
            if (t.req != null)
            {
                t.req.Abort();
                t.req.Dispose();
                t.req = null;
                _downloading--;
            }
            if (t.state == 2) _ready--;
            if (t.state == 3) _failed--;
            if (t.nightKey != 0) _night.Release(t.nightKey);
            Kill(t.go);
            Kill(t.mesh);
            Kill(t.mat);
            Kill(t.tex);
        }
    }
}

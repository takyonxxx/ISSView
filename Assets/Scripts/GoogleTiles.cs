using System.Threading.Tasks;
using CesiumForUnity;
using Unity.Mathematics;
using UnityEngine;

namespace IssView
{
    /// <summary>
    /// Close to the ground the Earth is drawn with Google's Photorealistic 3D Tiles (streamed through Cesium ion by
    /// Cesium for Unity) instead of the scene's own tiles: a 3D model made from photographs taken from all sides, so
    /// cliffs and buildings have their real faces and shapes. Higher up the scene's own Earth is used (it is lighter,
    /// and has the night lights and the atmosphere's haze).
    ///
    /// How the two worlds are fitted together. The scene is built around you: you are at its origin, +Y is up, +Z the
    /// direction of travel, 1 unit = 1 km. Cesium's georeference puts a chosen point of the globe (its "origin") at
    /// the georeference object, with +X east, +Y up, +Z north, in metres. So every frame the origin is set to where
    /// you are (latitude, longitude, height), the georeference stays at the scene's origin, is turned by your heading
    /// (so that north points the right way) and scaled 1 : 1000.
    /// Heights: the scene's heights are above sea level, Cesium's above the ellipsoid; the difference (the geoid, up
    /// to about +-100 m, 20 to 40 m in most places) is measured as you go: every two seconds the height of Google's
    /// ground below you is asked for and compared with the scene's own height data for the same spot, and your
    /// height is passed on with that difference added (smoothed, so that a building or a rock spire below you does
    /// not make you bob).
    /// The tiles are drawn with the scene's own shader (IssView/GoogleTile): day / night and the haze of the air.
    ///
    /// Needs a Cesium ion access token in Resources/IssView/ion_token.txt (not in the repository); without it this
    /// class does nothing and the scene's own tiles are used everywhere.
    /// </summary>
    public class GoogleTiles
    {
        const long GoogleAsset = 2275207;
        /// <summary>Switched on below this height above the ground, and off again above the second one (km).</summary>
        const double OnBelowKm = 30.0, OffAboveKm = 36.0;

        Transform _root;
        string _token;
        CesiumGeoreference _geo;
        Cesium3DTileset _tiles;
        bool _on;
        float _onSince;
        double _lat = 1e9, _lon = 1e9, _height = 1e9;
        Task<CesiumSampleHeightResult> _sample;
        float _sampleAt;
        double _sampleGroundM, _geoidM;
        bool _haveGeoid;

        /// <summary>
        /// True when the height of Google's ground below you is known (GroundKm, above sea level in the scene's own
        /// heights): the 3D model itself, read with a ray straight down, exact to the model's own detail (a rock
        /// spire, a roof), where the scene's own height data only has a point every 30 m.
        /// </summary>
        public bool HasGround { get; private set; }
        public double GroundKm { get; private set; }

        /// <summary>Reads the ground below you from Google's model (the tiles have collision meshes for this).</summary>
        void Probe(double heightKm)
        {
            HasGround = false;
            if (!Covering) return;
            // The tiles have just been moved under you (the georeference's origin follows you): tell the physics scene.
            Physics.SyncTransforms();
            const float above = 30f;
            RaycastHit hit;
            Vector3 origin = _root.TransformPoint(new Vector3(0f, above, 0f));
            if (!Physics.Raycast(origin, -_root.up, out hit, above + 30f)) return;
            GroundKm = heightKm - (hit.distance - above);
            HasGround = true;
        }

        /// <summary>
        /// Where a line of sight from you (a direction in the scene's axes) meets Google's model: the point, in the
        /// scene's axes (km from you). False if the Google ground is not shown or the ray meets nothing within 400 km.
        /// </summary>
        public bool Raycast(Vector3 dir, out Vector3 point)
        {
            point = Vector3.zero;
            if (!Covering || _root == null) return false;
            RaycastHit hit;
            if (!Physics.Raycast(_root.position, _root.TransformDirection(dir.normalized), out hit, 400f)) return false;
            point = _root.InverseTransformPoint(hit.point);
            return true;
        }

        /// <summary>Height of Google's ground above the scene's own at the same spot (m): the geoid, as measured.</summary>
        public double GeoidM { get { return _geoidM; } }

        /// <summary>True when the Google tiles are shown and loaded far enough to take the place of the scene's own tiles.</summary>
        public bool Covering { get; private set; }
        public bool Active { get { return _on; } }
        public bool Available { get { return !string.IsNullOrEmpty(_token); } }

        float _progress;
        /// <summary>One or two words on what the Google tiles are doing, for the telemetry panel.</summary>
        public string Status
        {
            get
            {
                if (!Available) return "no token";
                if (!_on) return "off (high up)";
                if (Covering) return "on";
                return "loading " + Mathf.RoundToInt(_progress) + "%";
            }
        }

        public void Build(Transform root)
        {
            _root = root;
            TextAsset t = Resources.Load<TextAsset>("IssView/ion_token");
            _token = t != null ? t.text.Trim() : null;
            if (!Available) Debug.Log("ISS View: no Cesium ion token (Resources/IssView/ion_token.txt): the Google 3D tiles are off.");
        }

        void Create()
        {
            GameObject g = new GameObject("CesiumGeoreference");
            g.transform.SetParent(_root, false);
            _geo = g.AddComponent<CesiumGeoreference>();
            _geo.scale = 0.001;                         // metres -> the scene's kilometres
            GameObject t = new GameObject("Google Photorealistic 3D Tiles");
            t.transform.SetParent(g.transform, false);
            _tiles = t.AddComponent<Cesium3DTileset>();
            Shader shader = Resources.Load<Shader>("IssView/GoogleTile");
            if (shader != null) _tiles.opaqueMaterial = new Material(shader);
            _tiles.ionAccessToken = _token;
            _tiles.showCreditsOnScreen = true;          // required by the Google Maps terms
            _tiles.createPhysicsMeshes = true;          // for the height of the ground below you and under the pointer (see Probe)
            _tiles.maximumScreenSpaceError = Application.isMobilePlatform ? 32f : 16f;
            if (Application.isMobilePlatform) _tiles.maximumCachedBytes = 256L * 1024L * 1024L;   // the headset has little memory
            _tiles.tilesetSource = CesiumDataSource.FromCesiumIon;
            _tiles.ionAssetID = GoogleAsset;
        }

        /// <summary>
        /// Call every frame. lat / lon in degrees, heightKm = your height above sea level, aboveGroundKm = above the
        /// ground below you, ownGroundKm = the ground below you by the scene's own height data, headingDeg = compass bearing of the scene's +Z axis, tilted = the scene is tilted (far view).
        /// </summary>
        public void Update(double latDeg, double lonDeg, double heightKm, double aboveGroundKm, double ownGroundKm, double headingDeg, bool tilted)
        {
            MeasureGeoid(latDeg, lonDeg, ownGroundKm * 1000.0);
            if (!Available || !Application.isPlaying) return;
            bool want = !tilted && (_on ? aboveGroundKm < OffAboveKm : aboveGroundKm < OnBelowKm);
            if (want != _on)
            {
                _on = want;
                _onSince = Time.realtimeSinceStartup;
                Covering = false;
                HasGround = false;
                Debug.Log("ISS View: Google 3D tiles " + (_on ? "switched on" : "switched off") + " at " + aboveGroundKm.ToString("F1") + " km above the ground.");
                if (_on && _geo == null) Create();
                if (_geo != null) _geo.gameObject.SetActive(_on);
            }
            if (!_on) return;
            double height = heightKm * 1000.0 + _geoidM;           // above the ellipsoid
            if (latDeg != _lat || lonDeg != _lon || height != _height)
            {
                _lat = latDeg; _lon = lonDeg; _height = height;
                _geo.SetOriginLongitudeLatitudeHeight(lonDeg, latDeg, height);
            }
            // North is "heading" degrees to the left of the scene's forward axis.
            _geo.transform.localPosition = Vector3.zero;
            _geo.transform.localRotation = Quaternion.Euler(0f, -(float)headingDeg, 0f);
            // The scene's own tiles stay until Google's are there (3 seconds at least, then when nearly all that are
            // wanted are loaded); after that Google's stay, also while more are loading as you move.
            Probe(heightKm);
            _progress = _tiles.ComputeLoadProgress();
            if (!Covering && Time.realtimeSinceStartup - _onSince > 3f && _progress >= 95f)
            {
                Covering = true;
                Debug.Log("ISS View: Google 3D tiles shown (lat " + latDeg.ToString("F3") + ", lon " + lonDeg.ToString("F3") + ").");
            }
        }

        /// <summary>See the class comment (heights). groundM = the scene's own ground height below you (m above sea level).</summary>
        void MeasureGeoid(double latDeg, double lonDeg, double groundM)
        {
            if (_sample != null && _sample.IsCompleted)
            {
                if (!_sample.IsFaulted && !_sample.IsCanceled && _sample.Result != null && _sample.Result.sampleSuccess != null
                    && _sample.Result.sampleSuccess.Length > 0 && _sample.Result.sampleSuccess[0])
                {
                    double n = math.clamp(_sample.Result.longitudeLatitudeHeightPositions[0].z - _sampleGroundM, -150.0, 150.0);
                    _geoidM = _haveGeoid ? _geoidM + (n - _geoidM) * 0.15 : n;
                    _haveGeoid = true;
                }
                _sample = null;
            }
            if (_sample != null || !Covering || _tiles == null || Time.realtimeSinceStartup < _sampleAt) return;
            _sampleAt = Time.realtimeSinceStartup + 2f;
            _sampleGroundM = groundM;
            try { _sample = _tiles.SampleHeightMostDetailed(new double3(lonDeg, latDeg, 0.0)); }
            catch (System.Exception) { _sample = null; }
        }
    }
}

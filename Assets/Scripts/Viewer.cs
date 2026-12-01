using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using CommonUsages = UnityEngine.XR.CommonUsages;
using InputDevice = UnityEngine.XR.InputDevice;

namespace IssView
{
    /// <summary>
    /// The viewer: you are the space station. The scene file is empty; this component is created at start-up, sets up
    /// the camera, builds the space scene (OrbitScene) around it and shows two telemetry panels in the upper corners
    /// of the view.
    ///
    /// The app starts on the station's real orbit, at the next time it passes over Türkiye (so there is land to look at
    /// straight away); the panel shows how far ahead of real time that is. One button takes you to the station's real
    /// position right now (ISS mode); the sticks let you fly freely:
    ///  - Right stick: fly where you are LOOKING. Forward / back moves along your line of sight, in all three
    ///    directions: look at a place on the ground and push forward to fly down towards it, look at the sky to climb.
    ///    Left / right slides sideways without changing your height. Speed grows with the push (cubic) and with
    ///    your height, so an approach slows down by itself. When you let go, you keep drifting at orbital speed in
    ///    the direction you last flew in (forward or back); ISS mode puts you back on the station's own track.
    ///  - Left stick forward / back: climb / descend, from 100 000 km down to 1 km above the ground. From
    ///    1 500 km up the view tilts step by step so that the Earth comes in front of you as a globe. Below 150 km the
    ///    orbital motion slows down with your height and stops at the ground (the clock slows with it), so you can
    ///    hover; the right stick still moves you.
    ///  - Left stick left / right: turn by 30°.
    ///  - A (right hand): ISS mode (real position, real time).
    ///  - B (right hand): lighting. The app starts with the whole Earth lit ("always day"); the button switches to the
    ///    real day / night for the shown time and back.
    ///  - X (left hand): names on / off (places on the Earth and stars / galaxies on the sky).
    ///  - Y (left hand): far view. Jumps up to 20 000 km, where the Earth is a globe in front of you; pressing it
    ///    again takes you back to the height you came from.
    /// No headset (editor / desktop): W / S fly forward / back, A / D sideways, E / Q up / down, R or Space = ISS mode,
    /// N = lighting, L = names, G = far view, hold the right mouse button to look around, mouse wheel = move towards /
    /// away from what you look at, drag with the left mouse button = slide the ground (like dragging a map).
    /// Forward (+Z) is the direction the station is travelling in; the Earth scrolls towards you from ahead.
    /// </summary>
    public class Viewer : MonoBehaviour
    {
        const float MaxFlySpeedKmS = 320f;           // ground speed at full stick at the station's height (the ISS does 7.66)
        const double TurkiyeLat = 39.0, TurkiyeLon = 35.2;
        const double SlowBelowKm = 150.0;            // below this height the orbital motion fades out
        // The two panels lie in one flat plane in front of the head (not turned towards the eye), so they look like
        // upright rectangles. Their centres are 20 degrees to the side and 5 degrees above the centre of the view.
        const float HudDistance = 1.4f, HudX = 0.51f, HudY = 0.12f;
        const float HudW = 0.64f, HudLine = 0.0326f, HudText = 0.024f, HudValueX = 0.215f;
        const int HudRows = 9;

        readonly OrbitScene _scene = new OrbitScene();
        readonly PlaceLabels _places = new PlaceLabels();
        readonly SkyLabels _sky = new SkyLabels();
        Transform _rig, _track;
        Camera _cam;
        float _yaw, _pitch = 25f, _hudT = 99f;
        bool _snapArmed = true, _originSet, _buttonPrev, _lightPrev, _namesPrev, _farPrev, _startDone;
        bool _names = true;
        // Direction of the motion that goes on while the sticks are at rest, in the viewer frame (x = to the right of
        // the station's track, y = along it). (0, 1) is the station's own direction of travel.
        Vector2 _driftDir = new Vector2(0f, 1f);
        float _wheel;                                // mouse wheel push that is still being flown off
        double _farReturnKm;                         // > 0 while in the far view: the height to go back to
        const double FarViewKm = 20000.0;
        TextMesh _leftNames, _leftValues, _rightNames, _rightValues;
        Font _font;
        readonly StringBuilder _sb = new StringBuilder(256);

        static readonly List<XRDisplaySubsystem> Displays = new List<XRDisplaySubsystem>();
        static readonly List<XRInputSubsystem> Inputs = new List<XRInputSubsystem>();
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Init()
        {
            GameObject go = new GameObject("IssViewer");
            DontDestroyOnLoad(go);
            go.AddComponent<Viewer>();
        }

        public OrbitScene Scene { get { return _scene; } }
        public Camera Camera { get { return _cam; } }

        /// <summary>True while you are exactly at the station, in real time.</summary>
        public bool IssMode
        {
            get { return _scene.TimeOffsetSeconds == 0.0 && OnOrbit; }
        }

        /// <summary>True while you are on the station's orbit (possibly at a shifted time), not flying freely.</summary>
        bool OnOrbit
        {
            get { return _scene.AlongTrackKm == 0.0 && _scene.CrossTrackKm == 0.0 && _scene.AltitudeOffsetKm == 0.0; }
        }

        // Desktop: everything written to Unity's log (this app's own lines and those of the packages it uses) is also
        // written to IssView_log.txt next to the program, where it is easy to find.
        System.IO.StreamWriter _log;
        int _logLines;

        void LogLine(string text, string stack, LogType type)
        {
            if (_log == null || _logLines > 3000) return;
            _logLines++;
            try
            {
                _log.WriteLine(DateTime.Now.ToString("HH:mm:ss") + " [" + type + "] " + text);
                if (type == LogType.Exception || type == LogType.Error) _log.WriteLine(stack);
                _log.Flush();
            }
            catch (Exception) { }
        }

        void TakeScreenshot()
        {
            try
            {
                string dir = Application.isEditor ? "Logs/Screenshots" : System.IO.Path.Combine(Application.dataPath, "../Screenshots");
                System.IO.Directory.CreateDirectory(dir);
                string path = System.IO.Path.Combine(dir, "IssView_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png");
                ScreenCapture.CaptureScreenshot(System.IO.Path.GetFullPath(path));
                Debug.Log("ISS View: screenshot " + path);
            }
            catch (Exception e) { Debug.LogWarning("ISS View: the screenshot could not be saved: " + e.Message); }
        }

        void OpenLog()
        {
            if (!Application.isPlaying || Application.isMobilePlatform || _log != null) return;
            try
            {
                string dir = Application.isEditor ? "Logs" : System.IO.Path.Combine(Application.dataPath, "..");
                _log = new System.IO.StreamWriter(System.IO.Path.Combine(dir, "IssView_log.txt"), false);
                Application.logMessageReceived += LogLine;
                // When this copy was built: the date of the program's own code file.
                string built = "";
                try
                {
                    string dll = System.IO.Path.Combine(Application.dataPath, "Managed/Assembly-CSharp.dll");
                    if (System.IO.File.Exists(dll)) built = ", built " + System.IO.File.GetLastWriteTime(dll).ToString("yyyy-MM-dd HH:mm");
                }
                catch (Exception) { }
                Debug.Log("ISS View: started, Unity " + Application.unityVersion + ", " + SystemInfo.graphicsDeviceType + built + ".");
            }
            catch (Exception) { _log = null; }
        }

        void OnDestroy()
        {
            Application.logMessageReceived -= LogLine;
            if (_log != null) { try { _log.Dispose(); } catch (Exception) { } _log = null; }
        }

        void Awake()
        {
            OpenLog();
            if (Application.isPlaying) Build();
        }

        void OnEnable() { Application.onBeforeRender += BeforeRender; }
        void OnDisable()
        {
            Application.onBeforeRender -= BeforeRender;
            if (_textHooked && Keyboard.current != null) Keyboard.current.onTextInput -= OnTextInput;
            _textHooked = false;
        }

        /// <summary>Creates the camera rig, the space scene and the telemetry panels. The editor capture calls this outside play mode.</summary>
        public void Build()
        {
            if (_rig != null) return;
            _rig = new GameObject("Rig").transform;
            _rig.SetParent(transform, false);
            _track = new GameObject("TrackingSpace").transform;
            _track.SetParent(_rig, false);

            // Use the scene's main camera if there is one, otherwise create it.
            Camera cam = Camera.main;
            if (cam == null)
            {
                GameObject cg = new GameObject("Main Camera");
                cg.tag = "MainCamera";
                cam = cg.AddComponent<Camera>();
            }
            _cam = cam;
            _cam.transform.SetParent(_track, false);
            _cam.transform.localPosition = Vector3.zero;
            _cam.transform.localRotation = Quaternion.Euler(_pitch, 0f, 0f);
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = Color.black;
            _cam.nearClipPlane = 0.05f;
            // 1 unit = 1 km. From the greatest height the far side of the Earth's disc is about 107 000 units away.
            // (Nothing here uses the depth buffer, so the huge range costs nothing.)
            _cam.farClipPlane = 300000f;
            // The display must not dim or switch off while you are only looking around.
            Screen.sleepTimeout = SleepTimeout.NeverSleep;

            _scene.Build(transform);
            _places.Build(transform);
            _sky.Build(transform);
            BuildHud();
        }

        /// <summary>
        /// Start-up: once real orbit data is there, move the clock to the station's next pass over Türkiye. Done once;
        /// it waits for the orbit data (which may still be downloading) and is skipped if you have already taken control.
        /// </summary>
        void StartOverTurkiye()
        {
            if (_startDone || !_scene.IsRealPosition) return;
            _startDone = true;
            if (!IssMode) return;
            _scene.JumpToPassNear(TurkiyeLat, TurkiyeLon, 500.0, DateTime.UtcNow);
        }

        /// <summary>Back to ISS mode: the station's real position, in real time.</summary>
        public void ResetToIss()
        {
            _startDone = true;                  // a manual reset wins over the start-up jump
            _farReturnKm = 0.0;
            _driftDir = new Vector2(0f, 1f);
            // Face the way the station travels again, so that the Earth comes towards you from straight ahead (a view
            // that was turned makes the ground slide sideways). A wheel push still in flight would take you off again.
            _wheel = 0f;
            _yaw = 0f;
            _arriveT = 0f;
            if (_rig != null) _rig.localRotation = Quaternion.identity;
            _scene.TimeOffsetSeconds = 0.0;
            _scene.EndFreeFlight();
            _scene.AlongTrackKm = 0.0;
            _scene.CrossTrackKm = 0.0;
            _scene.AltitudeOffsetKm = 0.0;
            _scene.WarpRate = 0.0;
        }

        /// <summary>Advances the scene by one step and refreshes the panels (used by the editor capture).</summary>
        public void Tick(float dt)
        {
            StartOverTurkiye();
            DateTime now = HoldOrbit();
            PlaceHud();
            _scene.Update(now, _cam.transform.position, dt);
            _places.Update(_scene, _cam, 1f);
            _sky.Update(_scene, _cam);
            UpdateHud();
        }

        // ------------------------------------------------------------------ telemetry panels

        static Mesh QuadMesh(float w, float h)
        {
            Mesh m = new Mesh();
            m.vertices = new[] { new Vector3(-w * 0.5f, -h * 0.5f, 0f), new Vector3(w * 0.5f, -h * 0.5f, 0f), new Vector3(-w * 0.5f, h * 0.5f, 0f), new Vector3(w * 0.5f, h * 0.5f, 0f) };
            m.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            m.RecalculateBounds();
            return m;
        }

        TextMesh HudText3D(Transform parent, Vector3 pos, Color c)
        {
            if (_font == null)
            {
                try { _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); }
                catch (Exception) { _font = null; }
                if (_font == null) _font = Font.CreateDynamicFontFromOSFont("Arial", 64);
            }
            GameObject go = new GameObject("Text");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            TextMesh tm = go.AddComponent<TextMesh>();
            tm.font = _font;
            tm.fontSize = 64;
            tm.characterSize = HudText / 5.2f;
            tm.anchor = TextAnchor.UpperLeft;
            tm.alignment = TextAlignment.Left;
            tm.color = c;
            Renderer r = go.GetComponent<Renderer>();
            if (_font != null) r.sharedMaterial = _font.material;
            r.sortingOrder = 50;                    // above the panel's background (40) and every name label (20 - 30)
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return tm;
        }

        const string LeftRows = "MODE\nDATE (UTC)\nTIME (UTC)\nTIME (TR)\nLATITUDE\nLONGITUDE\nALTITUDE\nLIGHT\n";
        const string RightRows = "SPEED\nGROUND\nHEADING\nORBIT\nSUN\nDATA\n";
        Transform _hudLeft, _hudRight;
        bool _hudDesktop;
        GameObject _aim;
        const float AimDistance = 20f;

        /// <summary>
        /// Where the panels sit. In the headset: left and right of the centre of the view, a little above it (the
        /// corners of the view are too far out to read there). On a flat screen: in the top left and top right
        /// corners of the window, whatever its shape.
        /// </summary>
        void PlaceHud()
        {
            if (_hudLeft == null || _hudRight == null) return;
            float x = HudX, y = HudY;
            bool desktop = !XrRunning();
            if (_aim != null && _aim.activeSelf == desktop) _aim.SetActive(!desktop);
            if (desktop != _hudDesktop && _rightNames != null)
            {
                // The last two rows name the controls: controller buttons in the headset, keys on the desktop.
                _hudDesktop = desktop;
                // The last row of the left panel is the ground you point at: with the mouse, or by looking.
                _rightNames.text = RightRows + (desktop ? "R  /  N\nL  /  G\nGO TO" : "A  /  B\nX  /  Y\nR STICK");
                if (_leftNames != null) _leftNames.text = LeftRows + (desktop ? "CURSOR" : "AIM");
            }
            if (desktop)
            {
                const float margin = 0.03f;
                float h = HudRows * HudLine + 0.03f;
                float halfH = HudDistance * Mathf.Tan(_cam.fieldOfView * 0.5f * Mathf.Deg2Rad), halfW = halfH * _cam.aspect;
                x = Mathf.Max(_hudWidth * 0.5f + 0.01f, halfW - _hudWidth * 0.5f - margin);
                y = halfH - h * 0.5f - margin;
            }
            else x = HudX + (_hudWidth - HudW) * 0.5f;     // headset: the panels grow outwards, the gap between them stays
            _hudLeft.localPosition = new Vector3(-x, y, HudDistance);
            _hudRight.localPosition = new Vector3(x, y, HudDistance);
            // The name labels stay out of the panels (see HudMask).
            HudMask.Set(_cam.transform, x, y, HudDistance, _hudWidth * 0.5f, (HudRows * HudLine + 0.03f) * 0.5f);
        }

        /// <summary>One panel fixed to the head; returns its two text columns. PlaceHud puts it in its place.</summary>
        void BuildPanel(float side, out TextMesh names, out TextMesh values)
        {
            Transform root = new GameObject("Hud").transform;
            root.SetParent(_cam.transform, false);
            root.localPosition = new Vector3(side * HudX, HudY, HudDistance);
            root.localRotation = Quaternion.identity;
            if (side < 0f) _hudLeft = root; else _hudRight = root;
            float h = HudRows * HudLine + 0.03f;
            Material back = new Material(Resources.Load<Shader>("IssView/Hud"));
            back.color = new Color(0.035f, 0.04f, 0.05f, 0.74f);       // nearly black, still see-through: white text reads on it over sky and bright land alike
            back.renderQueue = 3000;
            GameObject bg = new GameObject("Back");
            bg.transform.SetParent(root, false);
            bg.AddComponent<MeshFilter>().sharedMesh = QuadMesh(HudW, h);
            MeshRenderer mr = bg.AddComponent<MeshRenderer>();
            mr.sharedMaterial = back;
            mr.sortingOrder = 40;                   // above the place and sky names (20 - 30)
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            float left = -HudW * 0.5f + 0.018f, top = h * 0.5f - 0.014f;
            names = HudText3D(root, new Vector3(left, top, -0.002f), new Color(0.50f, 0.72f, 0.98f));
            values = HudText3D(root, new Vector3(left + HudValueX, top, -0.002f), new Color(0.95f, 0.97f, 1f));
            if (side < 0f) _backLeft = bg.transform; else _backRight = bg.transform;
        }

        // Both panels are as wide as the longest row of text needs (never narrower than HudW): no text runs out of
        // its panel. The width only ever grows, in steps, so the panels do not twitch as the figures change.
        float _hudWidth = HudW;
        Transform _backLeft, _backRight;

        void FitHud()
        {
            if (_leftValues == null || _rightValues == null || _backLeft == null || _backRight == null) return;
            float text = Mathf.Max(_leftValues.GetComponent<Renderer>().localBounds.size.x, _rightValues.GetComponent<Renderer>().localBounds.size.x);
            float need = Mathf.Min(1.2f, Mathf.Ceil((0.018f + HudValueX + text + 0.024f) / 0.04f) * 0.04f);
            if (need <= _hudWidth + 1e-4f) return;
            _hudWidth = need;
            float left = -_hudWidth * 0.5f + 0.018f;
            TextMesh[] names = { _leftNames, _rightNames }, values = { _leftValues, _rightValues };
            Transform[] backs = { _backLeft, _backRight };
            for (int i = 0; i < 2; i++)
            {
                backs[i].localScale = new Vector3(_hudWidth / HudW, 1f, 1f);
                Vector3 p = names[i].transform.localPosition;
                names[i].transform.localPosition = new Vector3(left, p.y, p.z);
                values[i].transform.localPosition = new Vector3(left + HudValueX, p.y, p.z);
            }
        }

        void BuildHud()
        {
            BuildPanel(-1f, out _leftNames, out _leftValues);
            BuildPanel(1f, out _rightNames, out _rightValues);
            BuildGoto();
            // Headset only: a small dot in the middle of the view, on the spot whose ground height the left panel
            // shows ("aim"). It is 0.12 degrees across and sits 20 km out, so that both eyes see it on the ground you
            // are looking at and not as a double image in front of it.
            Material dot = new Material(Resources.Load<Shader>("IssView/Hud"));
            dot.color = new Color(1f, 1f, 1f, 0.85f);
            dot.renderQueue = 3000;
            float dotSize = AimDistance * Mathf.Tan(0.12f * Mathf.Deg2Rad);
            _aim = new GameObject("Aim");
            _aim.transform.SetParent(_cam.transform, false);
            _aim.transform.localPosition = new Vector3(0f, 0f, AimDistance);
            _aim.AddComponent<MeshFilter>().sharedMesh = QuadMesh(dotSize, dotSize);
            MeshRenderer ar = _aim.AddComponent<MeshRenderer>();
            ar.sharedMaterial = dot;
            ar.sortingOrder = 35;                   // above the names, below the panels
            ar.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ar.receiveShadows = false;
            _aim.SetActive(false);
            _leftNames.text = LeftRows + "AIM";
            _rightNames.text = RightRows + "A  /  B\nX  /  Y\nR STICK";
        }

        static string F(double v, string format) { return v.ToString(format, Inv); }

        static string Span(double seconds)
        {
            double a = Math.Abs(seconds);
            string sign = seconds < 0 ? "-" : "+";
            if (a < 120.0) return sign + F(a, "0") + " s";
            if (a < 7200.0) return sign + F(a / 60.0, "0.0") + " min";
            if (a < 172800.0) return sign + F(a / 3600.0, "0.0") + " h";
            return sign + F(a / 86400.0, "0.0") + " d";
        }

        /// <summary>
        /// The direction you point in (world axes): through the mouse pointer on the desktop, straight ahead in the
        /// headset. False if the pointer is outside the window.
        /// </summary>
        bool AimDirection(out Vector3 dir)
        {
            dir = Vector3.forward;
            if (_cam == null) return false;
            if (XrRunning())
            {
                dir = _cam.transform.forward;
                return true;
            }
            Mouse mouse = Mouse.current;
            if (mouse == null) return false;
            Vector2 mp = mouse.position.ReadValue();
            if (mp.x < 0f || mp.y < 0f || mp.x > Screen.width || mp.y > Screen.height) return false;
            dir = _cam.ScreenPointToRay(new Vector3(mp.x, mp.y, 0f)).direction;
            return true;
        }

        // ------------------------------------------------------------------ flying to a place

        // After a jump: for a few seconds your height is kept at _arriveAgl above the ground below you (the height
        // data of the new place is still loading when you arrive), unless you start flying yourself.
        float _arriveT;
        double _arriveAgl, _arriveBrg = double.NaN;

        /// <summary>
        /// Free flight to a place (its number in the list). Normally you arrive 8 km above its ground and a little
        /// short of it, looking down at it. A place with a view of its own (Places: View) is approached from that side:
        /// you look along its compass bearing, at its height and distance.
        /// (That low the orbital motion has all but stopped, so you stay there.)
        /// </summary>
        public void GoToPlace(int place)
        {
            if (place < 0) return;
            float brg, up, back;
            bool view = _places.ViewOf(place, out brg, out up, out back);
            GoToPoint(_places.DirOf(place), view, brg, up, back);
        }

        /// <summary>Free flight to any point of the globe (latitude and longitude in degrees), see GoToPlace.</summary>
        public void GoToLatLon(double latDeg, double lonDeg)
        {
            GoToPoint(Astro.DirFromLatLon(latDeg, lonDeg), false, 0f, 0f, 0f);
        }

        void GoToPoint(V3d dir, bool view, float brg, float up, float back)
        {
            bool xr = XrRunning();
            _startDone = true;
            _farReturnKm = 0.0;
            _wheel = 0f;
            _driftDir = new Vector2(0f, 1f);
            _scene.WarpRate = 0.0;
            if (_rig != null) _rig.localRotation = Quaternion.identity;
            _yaw = 0f;
            if (view)
            {
                // The point "back" km from the place, on the side you come from (opposite to the bearing).
                double lon = Math.Atan2(dir.y, dir.x), b = brg * Astro.Deg, d = back / 6371.0;
                V3d east = new V3d(-Math.Sin(lon), Math.Cos(lon), 0.0), north = V3d.Cross(dir, east);
                V3d away = (north * Math.Cos(b) + east * Math.Sin(b)) * -1.0;
                _scene.GoTo(dir * Math.Cos(d) + away * Math.Sin(d), 0.0);
                _arriveAgl = up;
                _arriveBrg = brg;                   // the view is turned to it once the new position is worked out
                if (!xr) _pitch = Mathf.Atan2(up, back) * Mathf.Rad2Deg;
            }
            else
            {
                // Desktop: the view is set 60 degrees down, the place lies in the middle of it from 0.6 heights back.
                // Headset: you choose where to look; from 1.5 heights back the place is 34 degrees below straight ahead.
                const double above = 8.0;
                _scene.GoTo(dir, above * (xr ? 1.5 : 0.6));
                _arriveAgl = above;
                _arriveBrg = double.NaN;
                if (!xr) _pitch = 60f;
            }
            _scene.AltitudeOffsetKm += _arriveAgl + _scene.GroundHeightAt(dir) - _scene.HeightKm;
            _arriveT = 12f;
        }

        /// <summary>After a jump (see GoToPlace): keeps the height above the ground and turns the view once.</summary>
        void Arrive(float dt)
        {
            if (_arriveT <= 0f) return;
            _arriveT -= dt;
            double want = _scene.GroundHeightKm + _arriveAgl;
            if (Math.Abs(want - _scene.HeightKm) > 1e-4) _scene.AltitudeOffsetKm += want - _scene.HeightKm;
            if (double.IsNaN(_arriveBrg)) return;
            // The view's forward direction is the track's heading; turn from there to the wanted bearing.
            float turn = (float)(_arriveBrg - _scene.HeadingDeg);
            if (XrRunning()) { if (_rig != null) _rig.localRotation = Quaternion.Euler(0f, turn, 0f); }
            else _yaw = turn;
            _arriveBrg = double.NaN;
        }

        /// <summary>Flies to the shown name nearest to where you point (within a few degrees), if there is one.</summary>
        void GoToPointedName()
        {
            Vector3 aim;
            if (AimDirection(out aim)) GoToPlace(_places.Nearest(_cam.transform.position, aim, 6f));
        }

        // Desktop: Tab opens a small "go to" box; you type a part of a name and choose with the arrow keys and Enter.
        // The names come from the scene's own list (the places that have labels) as you type. The last row of the
        // list searches the whole world instead: it asks OpenStreetMap's place search (Nominatim) for what you typed
        // - once, when you choose that row, not while you type (the service asks for at most one request a second) -
        // and lists what it finds.
        bool _gotoOpen, _textHooked, _stickPrev;
        string _gotoText = "";
        int _gotoSel;
        readonly List<int> _gotoHits = new List<int>(12);

        [Serializable]
        class FoundPlace { public string display_name = "", lat = "", lon = ""; }
        [Serializable]
        class FoundPlaces { public List<FoundPlace> items = new List<FoundPlace>(); }

        readonly List<FoundPlace> _gotoFound = new List<FoundPlace>(8);
        bool _gotoOnline;                           // the list shows what the world search found
        string _gotoNote = "";
        UnityEngine.Networking.UnityWebRequest _gotoReq;

        int GotoCount { get { return _gotoOnline ? _gotoFound.Count : _gotoHits.Count + (_gotoText.Trim().Length >= 2 ? 1 : 0); } }

        void GotoTyped()
        {
            _gotoSel = 0;
            _gotoOnline = false;
            _gotoNote = "";
            _places.Find(_gotoText, _gotoHits, 8);
        }

        void OnTextInput(char c)
        {
            if (!_gotoOpen || c < ' ' || c == 127 || _gotoText.Length >= 40) return;
            _gotoText += c;
            GotoTyped();
        }

        void GotoSearchWorld()
        {
            if (_gotoReq != null) return;
            string url = "https://nominatim.openstreetmap.org/search?format=json&limit=8&accept-language=tr,en&q="
                         + UnityEngine.Networking.UnityWebRequest.EscapeURL(_gotoText.Trim());
            _gotoReq = UnityEngine.Networking.UnityWebRequest.Get(url);
            _gotoReq.SetRequestHeader("User-Agent", "IssView/1.0 (personal desktop app)");
            _gotoReq.timeout = 15;
            _gotoReq.SendWebRequest();
            _gotoNote = "searching ...";
        }

        void GotoSearchDone()
        {
            if (_gotoReq == null || !_gotoReq.isDone) return;
            bool ok = _gotoReq.result == UnityEngine.Networking.UnityWebRequest.Result.Success;
            string json = ok ? _gotoReq.downloadHandler.text : null;
            _gotoReq.Dispose();
            _gotoReq = null;
            _gotoFound.Clear();
            if (ok)
            {
                try
                {
                    FoundPlaces f = JsonUtility.FromJson<FoundPlaces>("{\"items\":" + json + "}");
                    if (f != null && f.items != null) _gotoFound.AddRange(f.items);
                }
                catch (Exception) { ok = false; }
            }
            _gotoOnline = true;
            _gotoSel = 0;
            _gotoNote = !ok ? "the search did not answer (no connection?)" : _gotoFound.Count == 0 ? "nothing found" : "";
        }

        /// <summary>The keys of the "go to" box. Returns true while the box is open (the flight keys are then off).</summary>
        bool GoToKeys(Keyboard kb)
        {
            GotoSearchDone();
            if (kb == null) return false;
            if (!_textHooked)
            {
                _textHooked = true;
                kb.onTextInput += OnTextInput;
            }
            if (kb.tabKey.wasPressedThisFrame)
            {
                _gotoOpen = !_gotoOpen;
                _gotoText = "";
                _gotoHits.Clear();
                GotoTyped();
                return _gotoOpen;
            }
            if (!_gotoOpen) return false;
            if (kb.escapeKey.wasPressedThisFrame) _gotoOpen = false;
            else if (kb.backspaceKey.wasPressedThisFrame && _gotoText.Length > 0)
            {
                _gotoText = _gotoText.Substring(0, _gotoText.Length - 1);
                GotoTyped();
            }
            else if (kb.downArrowKey.wasPressedThisFrame) _gotoSel = Mathf.Min(_gotoSel + 1, Mathf.Max(0, GotoCount - 1));
            else if (kb.upArrowKey.wasPressedThisFrame) _gotoSel = Mathf.Max(0, _gotoSel - 1);
            else if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) GotoEnter();
            return true;
        }

        /// <summary>
        /// Takes the chosen row of the "go to" list: flies to that place, or (last row of the own list) asks the
        /// world search for what was typed.
        /// </summary>
        void GotoEnter()
        {
            if (_gotoSel >= GotoCount) return;
            if (_gotoOnline)
            {
                double la, lo;
                FoundPlace f = _gotoFound[_gotoSel];
                if (double.TryParse(f.lat, NumberStyles.Float, Inv, out la) && double.TryParse(f.lon, NumberStyles.Float, Inv, out lo))
                {
                    GoToLatLon(la, lo);
                    _gotoOpen = false;
                }
            }
            else if (_gotoSel < _gotoHits.Count)
            {
                GoToPlace(_gotoHits[_gotoSel]);
                _gotoOpen = false;
            }
            else GotoSearchWorld();
        }

        // Headset: pressing the LEFT stick opens the same "go to" box and the headset's own (system) keyboard. What
        // you type there appears in the box and the list follows it; when the keyboard is closed, the right stick
        // (up / down) chooses a row and the right trigger takes it. Pressing the left stick again closes the box.
        TouchScreenKeyboard _vrKeys;
        bool _lClickPrev, _vrStepPrev, _vrPickPrev;

        /// <summary>The "go to" box in the headset. Returns true while it is open (flying is then off).</summary>
        bool GoToHeadset(Vector2 rightStick)
        {
            GotoSearchDone();
            bool click = false, trigger = false;
            InputDevice lh = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand), rh = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            if (lh.isValid) lh.TryGetFeatureValue(CommonUsages.primary2DAxisClick, out click);
            if (rh.isValid) rh.TryGetFeatureValue(CommonUsages.triggerButton, out trigger);
            if (click && !_lClickPrev)
            {
                if (_gotoOpen)
                {
                    _gotoOpen = false;
                    if (_vrKeys != null) _vrKeys.active = false;
                    _vrKeys = null;
                }
                else
                {
                    _gotoOpen = true;
                    _gotoText = "";
                    _gotoHits.Clear();
                    GotoTyped();
                    _vrKeys = TouchScreenKeyboard.isSupported
                        ? TouchScreenKeyboard.Open("", TouchScreenKeyboardType.Default, false, false, false, false, "Place name")
                        : null;
                    if (_vrKeys == null) _gotoNote = "the headset's keyboard is not available";
                }
            }
            _lClickPrev = click;
            if (!_gotoOpen) return false;
            if (_vrKeys != null)
            {
                string typed = _vrKeys.text ?? "";
                if (typed.Length > 40) typed = typed.Substring(0, 40);
                if (typed != _gotoText)
                {
                    _gotoText = typed;
                    GotoTyped();
                }
                // Closed (done, cancelled or it lost the focus): keep the list to choose from, unless nothing was typed.
                if (_vrKeys.status != TouchScreenKeyboard.Status.Visible)
                {
                    _vrKeys = null;
                    if (_gotoText.Trim().Length == 0) _gotoOpen = false;
                }
            }
            int step = rightStick.y > 0.6f ? -1 : rightStick.y < -0.6f ? 1 : 0;
            if (step != 0 && !_vrStepPrev) _gotoSel = Mathf.Clamp(_gotoSel + step, 0, Mathf.Max(0, GotoCount - 1));
            _vrStepPrev = step != 0;
            if (trigger && !_vrPickPrev && _vrKeys == null) GotoEnter();
            _vrPickPrev = trigger;
            return _gotoOpen;
        }

        GameObject _gotoPanel;
        TextMesh _gotoLabel;
        string _gotoShown;
        const int GotoRows = 14;
        const float GotoW = 0.74f;

        /// <summary>
        /// The "go to" box: a panel in the middle of the view, made like the telemetry panels (a see-through dark
        /// quad with 3D text fixed to the camera). The keys are read in GoToKeys.
        /// </summary>
        void BuildGoto()
        {
            float h = GotoRows * HudLine + 0.03f;
            _gotoPanel = new GameObject("GoTo");
            _gotoPanel.transform.SetParent(_cam.transform, false);
            _gotoPanel.transform.localPosition = new Vector3(0f, 0f, HudDistance);
            Material back = new Material(Resources.Load<Shader>("IssView/Hud"));
            back.color = new Color(0.03f, 0.04f, 0.06f, 0.85f);
            back.renderQueue = 3000;
            GameObject bg = new GameObject("Back");
            bg.transform.SetParent(_gotoPanel.transform, false);
            bg.AddComponent<MeshFilter>().sharedMesh = QuadMesh(GotoW, h);
            MeshRenderer mr = bg.AddComponent<MeshRenderer>();
            mr.sharedMaterial = back;
            mr.sortingOrder = 60;                   // above everything else, the telemetry panels included
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            _gotoLabel = HudText3D(_gotoPanel.transform, new Vector3(-GotoW * 0.5f + 0.018f, h * 0.5f - 0.014f, -0.002f), Color.white);
            _gotoLabel.GetComponent<Renderer>().sortingOrder = 70;
            _gotoPanel.SetActive(false);
        }

        /// <summary>Shows or hides the "go to" box and writes what you typed and the names found.</summary>
        void ShowGoto()
        {
            if (_gotoPanel == null) return;
            if (_gotoPanel.activeSelf != _gotoOpen) _gotoPanel.SetActive(_gotoOpen);
            if (!_gotoOpen) return;
            _sb.Length = 0;
            _sb.Append("GO TO:   ").Append(_gotoText).Append("_\n\n");
            int rows = 0;
            if (_gotoOnline)
            {
                for (int i = 0; i < _gotoFound.Count; i++, rows++)
                {
                    string n = _gotoFound[i].display_name ?? "";
                    if (n.Length > 46) n = n.Substring(0, 45) + "...";
                    _sb.Append(i == _gotoSel ? ">  " : "    ").Append(n).Append('\n');
                }
            }
            else
            {
                for (int i = 0; i < _gotoHits.Count; i++, rows++)
                    _sb.Append(i == _gotoSel ? ">  " : "    ").Append(_places.NameOf(_gotoHits[i])).Append('\n');
                if (_gotoText.Trim().Length >= 2)
                {
                    _sb.Append(_gotoSel == _gotoHits.Count ? ">  " : "    ").Append("search the whole world for \"").Append(_gotoText.Trim()).Append("\"\n");
                    rows++;
                }
                else if (_gotoHits.Count == 0)
                {
                    _sb.Append("type a name (efes, petra, bilecik ...)\n");
                    rows++;
                }
            }
            if (_gotoNote.Length > 0) { _sb.Append(_gotoNote).Append('\n'); rows++; }
            for (int i = rows; i < 10; i++) _sb.Append('\n');
            _sb.Append(XrRunning() ? "\nRIGHT STICK: choose     TRIGGER: go     LEFT STICK PRESS: close"
                                   : "\nUP / DOWN: choose     ENTER: go     ESC: close");
            string text = _sb.ToString();
            if (text != _gotoShown)
            {
                _gotoShown = text;
                _gotoLabel.text = text;
            }
        }

        void UpdateHud()
        {
            if (_leftValues == null) return;
            OrbitScene s = _scene;
            DateTime t = s.SimulatedUtc;
            string mode = IssMode ? "ISS LIVE" : OnOrbit ? "ISS ORBIT" : "FREE FLIGHT";
            if (s.TimeOffsetSeconds != 0.0) mode += "   " + Span(s.TimeOffsetSeconds);
            _sb.Length = 0;
            _sb.Append(mode).Append('\n');
            _sb.Append(t.ToString("yyyy-MM-dd", Inv)).Append('\n');
            _sb.Append(t.ToString("HH:mm:ss", Inv)).Append('\n');
            _sb.Append(t.AddHours(3).ToString("HH:mm:ss", Inv)).Append('\n');
            _sb.Append(F(Math.Abs(s.LatitudeDeg), "0.000")).Append("° ").Append(s.LatitudeDeg >= 0 ? 'N' : 'S').Append('\n');
            _sb.Append(F(Math.Abs(s.LongitudeDeg), "0.000")).Append("° ").Append(s.LongitudeDeg >= 0 ? 'E' : 'W').Append('\n');
            // High up: height above the reference ellipsoid (the usual figure for the station). Low down: height above
            // the ground as it is drawn, so that it reaches the minimum when you are at the bottom.
            double k = Math.Max(0.0, Math.Min(1.0, (s.HeightKm - 50.0) / 250.0));
            double alt = s.HeightKm + (s.AltitudeKm - s.HeightKm) * k;
            _sb.Append(F(alt, alt < 100.0 ? "0.00" : "0.0")).Append(" km\n");
            _sb.Append(s.AlwaysDay ? "ALWAYS DAY" : "REAL DAY / NIGHT").Append("   3D: ").Append(s.GoogleStatus);
            // The 3D ground is Google's: say so (in the headset Cesium's own credit line cannot be seen).
            if (s.GoogleGround) _sb.Append(" (Google)");
            _sb.Append('\n');
            // Last row: the ground you point at - under the mouse pointer on the desktop, in the middle of your view
            // (the small dot) in the headset: that very spot's latitude, longitude and height above sea level, found
            // along the line of sight - not the values of the point below you.
            Vector3 aim;
            double la, lo, gk;
            if (!AimDirection(out aim)) { }
            else if (s.GroundAlong(aim, out la, out lo, out gk))
                _sb.Append(F(Math.Abs(la), "0.000")).Append("\u00B0 ").Append(la >= 0 ? 'N' : 'S').Append("  ")
                   .Append(F(Math.Abs(lo), "0.000")).Append("\u00B0 ").Append(lo >= 0 ? 'E' : 'W').Append("  ")
                   .Append(F(gk * 1000.0, "0")).Append(" m");
            else _sb.Append("--");

            string left = _sb.ToString();
            if (_leftValues.text != left) _leftValues.text = left;

            _sb.Length = 0;
            double drift = DriftFactor;
            _sb.Append(F(s.OrbitalSpeedKmS * drift, "0.000")).Append(" km/s   ").Append(F(s.OrbitalSpeedKmS * drift * 3600.0, "0")).Append(" km/h\n");
            _sb.Append(F(s.GroundSpeedKmS * drift, "0.000")).Append(" km/s over ground\n");
            // Heading of your own motion: the track's heading turned by your direction relative to the track.
            double hdg = (s.HeadingDeg + Math.Atan2(_driftDir.x, _driftDir.y) / Astro.Deg + 720.0) % 360.0;
            _sb.Append(F(hdg, "0.0")).Append("°\n");
            _sb.Append(F(s.OrbitPeriodMinutes, "0.0")).Append(" min per orbit\n");
            _sb.Append(s.InSunlight ? "DAYLIGHT" : "ECLIPSE (Earth's shadow)").Append('\n');
            _sb.Append(s.IsRealPosition ? s.TleSource + ", " + F(s.TleAgeDays, "0.0") + " d old" : "SAMPLE ORBIT - not the real position");
            _sb.Append('\n');
            // What each button does when pressed now.
            _sb.Append(IssMode ? "at the ISS" : "to the ISS").Append("  /  ").Append(s.AlwaysDay ? "real night" : "always day").Append('\n');
            _sb.Append(_names ? "names off" : "names on").Append("  /  ").Append(InFarView ? "back down" : "far view").Append('\n');
            _sb.Append(XrRunning() ? "press: fly to the name you look at" : "TAB search   F fly to pointed name");
            string right = _sb.ToString();
            if (_rightValues.text != right) _rightValues.text = right;
            FitHud();
        }

        // ------------------------------------------------------------------ head tracking

        static bool XrRunning()
        {
            SubsystemManager.GetSubsystems(Displays);
            for (int i = 0; i < Displays.Count; i++)
                if (Displays[i] != null && Displays[i].running) return true;
            return false;
        }

        static bool HeadPose(out Vector3 pos, out Quaternion rot)
        {
            pos = Vector3.zero;
            rot = Quaternion.identity;
            InputDevice eye = InputDevices.GetDeviceAtXRNode(XRNode.CenterEye);
            if (eye.isValid && eye.TryGetFeatureValue(CommonUsages.centerEyePosition, out pos)
                && eye.TryGetFeatureValue(CommonUsages.centerEyeRotation, out rot)) return true;
            InputDevice head = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            return head.isValid && head.TryGetFeatureValue(CommonUsages.devicePosition, out pos)
                   && head.TryGetFeatureValue(CommonUsages.deviceRotation, out rot);
        }

        void BeforeRender()
        {
            // Read the head pose again right before rendering (lowest latency).
            if (_cam == null || !XrRunning()) return;
            Vector3 p;
            Quaternion r;
            if (HeadPose(out p, out r)) _cam.transform.SetLocalPositionAndRotation(p, r);
        }

        /// <summary>
        /// Uses the eye-level (device) tracking origin so that the head starts at the station's position. If only a
        /// floor origin is available the tracking space is lowered by a typical seated eye height instead.
        /// </summary>
        void EnsureOrigin()
        {
            SubsystemManager.GetSubsystems(Inputs);
            for (int i = 0; i < Inputs.Count; i++)
            {
                XRInputSubsystem ins = Inputs[i];
                if (ins == null || !ins.running) continue;
                if (!_originSet)
                {
                    _originSet = true;
                    if ((ins.GetSupportedTrackingOriginModes() & TrackingOriginModeFlags.Device) != 0)
                        ins.TrySetTrackingOriginMode(TrackingOriginModeFlags.Device);
                }
                float y = ins.GetTrackingOriginMode() == TrackingOriginModeFlags.Floor ? -1.2f : 0f;
                if (Mathf.Abs(_track.localPosition.y - y) > 1e-4f) _track.localPosition = new Vector3(0f, y, 0f);
                return;
            }
        }

        // ------------------------------------------------------------------ controls

        static Vector2 Stick(XRNode node)
        {
            Vector2 v = Vector2.zero;
            InputDevice d = InputDevices.GetDeviceAtXRNode(node);
            if (d.isValid) d.TryGetFeatureValue(CommonUsages.primary2DAxis, out v);
            return v;
        }

        /// <summary>primary = A (right hand) / X (left hand), otherwise B / Y.</summary>
        static bool Button(XRNode node, bool primary)
        {
            bool down = false;
            InputDevice d = InputDevices.GetDeviceAtXRNode(node);
            return d.isValid && d.TryGetFeatureValue(primary ? CommonUsages.primaryButton : CommonUsages.secondaryButton, out down) && down;
        }

        static float Dead(float v, float zone)
        {
            float a = Mathf.Abs(v);
            return a <= zone ? 0f : Mathf.Sign(v) * (a - zone) / (1f - zone);
        }

        /// <summary>
        /// Applies free-flight input. forward, side and climb are in -1 .. 1. Forward / side are relative to where you
        /// are looking (the view direction projected on the horizontal plane), so after turning you fly the way you
        /// face. Speed is cubic in the push, and speed and climb rate grow with height so they feel the same anywhere.
        /// </summary>
        /// <summary>
        /// Share of the orbital motion that is left at your height: 1 from 150 km up, falling smoothly to 0 at the
        /// lowest height. An orbit that low is not physical anyway; this lets you come to a stop over a place.
        /// </summary>
        double DriftFactor
        {
            get
            {
                double x = (_scene.HeightKm - OrbitScene.MinAltitudeKm) / (SlowBelowKm - OrbitScene.MinAltitudeKm);
                x = Math.Max(0.0, Math.Min(1.0, x));
                return x * x * (3.0 - 2.0 * x);
            }
        }

        DateTime _holdUtc;

        /// <summary>
        /// The position follows the clock, so holding back the clock is what slows the orbital motion. The real time
        /// that has passed is used (not the frame time), so nothing slips through on a slow frame.
        /// </summary>
        DateTime HoldOrbit()
        {
            DateTime now = DateTime.UtcNow;
            double real = _holdUtc.Ticks == 0 ? 0.0 : Math.Max(0.0, Math.Min(60.0, (now - _holdUtc).TotalSeconds));
            _holdUtc = now;
            double drift = DriftFactor;
            if (drift < 1.0) _scene.TimeOffsetSeconds -= (1.0 - drift) * real;
            // The scene must be drawn for this very reading of the clock: read again a few microseconds later, the
            // station would have moved several centimetres on and the held position would tremble.
            return now;
        }

        /// <summary>
        /// Left mouse drag: the ground follows the mouse, like dragging a map. dx, dy = mouse movement in pixels.
        /// </summary>
        void Pan(float dx, float dy)
        {
            Quaternion untilt = Quaternion.Inverse(_scene.ViewTilt);
            Vector3 right = untilt * _cam.transform.right;
            right.y = 0f;
            right = right.sqrMagnitude > 1e-4f ? right.normalized : Vector3.right;
            // "Up the screen" over the ground: your forward direction, or your up direction when you look straight down.
            Vector3 ahead = untilt * _cam.transform.forward;
            ahead.y = 0f;
            if (ahead.sqrMagnitude < 0.04f)
            {
                ahead = untilt * _cam.transform.up;
                ahead.y = 0f;
            }
            ahead = ahead.sqrMagnitude > 1e-4f ? ahead.normalized : Vector3.forward;
            // Ground distance one pixel covers below you.
            double height = Math.Max(OrbitScene.MinAltitudeKm, _scene.HeightKm - _scene.GroundHeightKm);
            double kmPerPixel = height * 2.0 * Math.Tan(_cam.fieldOfView * 0.5 * Mathf.Deg2Rad) / Math.Max(200, Screen.height);
            Vector3 move = (right * -dx + ahead * -dy) * (float)kmPerPixel;
            _scene.MoveKm(move.x, move.z);
        }

        void Fly(float forward, float side, float climb, float dt, bool steer = true)
        {
            double height = Math.Max(OrbitScene.MinAltitudeKm, _scene.HeightKm);
            // Your line of sight and your right-hand side in the untilted frame: +Y straight up from the ground,
            // +Z along the track, +X to its right.
            Quaternion untilt = Quaternion.Inverse(_scene.ViewTilt);
            Vector3 look = (untilt * _cam.transform.forward).normalized;
            Vector3 right = untilt * _cam.transform.right;
            right.y = 0f;                                           // sliding sideways keeps your height
            right = right.sqrMagnitude > 1e-4f ? right.normalized : Vector3.right;
            if (forward != 0f || side != 0f || climb != 0f) _arriveT = 0f;     // you fly yourself: the arrival is over
            float f = forward * forward * forward, sd = side * side * side;
            Vector3 move = look * f + right * sd;
            // The motion at rest keeps the direction you last flew in with the stick forward or back (over the
            // ground; looking straight down gives no direction, then the old one stays).
            if (forward != 0f && steer)
            {
                Vector2 h = new Vector2(look.x, look.z);
                if (h.sqrMagnitude > 0.01f) _driftDir = h.normalized * Mathf.Sign(forward);
            }
            // At rest you drift at orbital speed in your own direction (see MoveKm: the station's motion itself does
            // not carry you in free flight).
            double carry = _scene.GroundSpeedKmS * DriftFactor * dt;
            // Never slower than 0.15 km/s at full stick, so you can still move around near the ground - but slower
            // again within about a kilometre of it (down to 20 m/s), where 150 m/s is far too fast to look at anything.
            // Never faster than about a quarter of the way round the globe in three seconds.
            double agl = Math.Max(0.0, _scene.HeightKm - _scene.GroundHeightKm);
            double slowest = Math.Max(0.02, Math.Min(0.15, agl * 0.12));
            double speed = Math.Max(slowest, Math.Min(3500.0, MaxFlySpeedKmS * (height / 420.0)));
            // On the station's own track, going its way and with the sticks at rest, the orbit itself moves you (ISS
            // mode must stay exactly on the orbit). In every other case you move over the ground in the axes you see.
            bool onTrack = _scene.AlongTrackKm == 0.0 && _scene.CrossTrackKm == 0.0 && _driftDir.x == 0f && _driftDir.y == 1f
                           && move.x == 0f && move.z == 0f;
            if (!onTrack) _scene.MoveKm(_driftDir.x * carry + move.x * speed * dt, _driftDir.y * carry + move.z * speed * dt);
            _scene.WarpRate = new Vector2(move.x, move.z).magnitude * speed / 7.66;
            // The vertical part of the line of sight changes your height. The speed is proportional to the height,
            // so flying down towards a place slows down as you get closer instead of hitting the ground.
            double target = height + move.y * speed * dt;
            // Climbing and descending: in proportion to your height above the ground (not above sea level: over high
            // ground that would be far too fast).
            if (climb != 0f) target += Math.Max(0.05, agl) * (Math.Exp(climb * 0.9 * dt) - 1.0);
            target = Math.Max(OrbitScene.MinAltitudeKm, Math.Min(OrbitScene.MaxAltitudeKm, target));
            // While the ground is holding you up, the height you asked for is below where you are. Going down further
            // does nothing then (and must not add to that hidden depth, or you would have to climb all of it back
            // before anything happened); going up starts from where you really are.
            if (_scene.GroundLiftKm > 0.0)
            {
                if (target > height) _scene.AltitudeOffsetKm += _scene.GroundLiftKm;
                else target = height;
            }
            if (target != height)
            {
                _scene.AltitudeOffsetKm += target - height;
                if (Math.Abs(target - height) > 1e-9 && target < FarViewKm * 0.5) _farReturnKm = 0.0;
            }
        }

        bool InFarView { get { return _farReturnKm > 0.0; } }

        /// <summary>Y button: up to the far view, or back to the height you came from.</summary>
        void ToggleFarView()
        {
            double h = _scene.HeightKm, target;
            if (InFarView)
            {
                target = _farReturnKm;
                _farReturnKm = 0.0;
            }
            else
            {
                _farReturnKm = Math.Min(h, FarViewKm * 0.5);
                target = FarViewKm;
            }
            _scene.AltitudeOffsetKm += target - h;
        }

        void Update()
        {
            if (_rig == null) return;
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            bool reset, light, names = false, far = false;
            if (XrRunning())
            {
                EnsureOrigin();
                Vector3 hp;
                Quaternion hr;
                if (HeadPose(out hp, out hr)) _cam.transform.SetLocalPositionAndRotation(hp, hr);
                Vector2 ls = Stick(XRNode.LeftHand), rs = Stick(XRNode.RightHand);
                // The "go to" box (left stick pressed): while it is open the sticks choose in its list, you do not fly.
                bool typing = GoToHeadset(rs);
                ShowGoto();
                bool stick = false;
                InputDevice rh = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
                if (rh.isValid) rh.TryGetFeatureValue(CommonUsages.primary2DAxisClick, out stick);
                if (typing)
                {
                    Fly(0f, 0f, 0f, dt);
                    reset = false;
                    light = false;
                }
                else
                {
                    // Left stick: the dominant axis only, so that turning does not change your height and the other way round.
                    bool lsTurn = Mathf.Abs(ls.x) > Mathf.Abs(ls.y);
                    if (lsTurn && _snapArmed && Mathf.Abs(ls.x) > 0.7f)
                    {
                        _rig.Rotate(0f, Mathf.Sign(ls.x) * 30f, 0f, UnityEngine.Space.World);
                        _snapArmed = false;
                    }
                    else if (Mathf.Abs(ls.x) < 0.3f) _snapArmed = true;
                    Fly(Dead(rs.y, 0.2f), Dead(rs.x, 0.25f), lsTurn ? 0f : Dead(ls.y, 0.25f), dt);
                    reset = Button(XRNode.RightHand, true);         // A
                    light = Button(XRNode.RightHand, false);        // B
                    names = Button(XRNode.LeftHand, true);          // X
                    far = Button(XRNode.LeftHand, false);           // Y
                    // Pressing the right stick flies you to the name you are looking at.
                    if (stick && !_stickPrev) GoToPointedName();
                }
                _stickPrev = stick;
            }
            else
            {
                Mouse mouse = Mouse.current;
                Keyboard kb = Keyboard.current;
                if (mouse != null && mouse.rightButton.isPressed)
                {
                    Vector2 d = mouse.delta.ReadValue();
                    _yaw += d.x * 0.15f;
                    _pitch = Mathf.Clamp(_pitch - d.y * 0.15f, -89f, 89f);
                }
                if (mouse != null && mouse.leftButton.isPressed && !mouse.rightButton.isPressed)
                {
                    Vector2 d = mouse.delta.ReadValue();
                    if (d.sqrMagnitude > 0f) Pan(d.x, d.y);
                }
                if (mouse != null)
                {
                    // One notch is reported as 120 on Windows and as 1 on some other systems.
                    float notch = mouse.scroll.ReadValue().y;
                    if (Mathf.Abs(notch) > 10f) notch /= 120f;
                    _wheel = Mathf.Clamp(_wheel + notch * 0.4f, -3f, 3f);
                }
                float fwdIn = 0f, side = 0f, climb = 0f;
                reset = false;
                light = false;
                // While the "go to" box is open the keys go to it, not to the flight.
                // F12: a picture of the view as it is, into the Screenshots folder next to the program.
                if (kb != null && kb.f12Key.wasPressedThisFrame) TakeScreenshot();
                bool typing = GoToKeys(kb);
                ShowGoto();
                if (!typing && kb != null)
                {
                    if (kb.fKey.wasPressedThisFrame) GoToPointedName();
                    if (kb.wKey.isPressed) fwdIn += 1f;
                    if (kb.sKey.isPressed) fwdIn -= 1f;
                    if (kb.dKey.isPressed) side += 1f;
                    if (kb.aKey.isPressed) side -= 1f;
                    if (kb.eKey.isPressed) climb += 1f;
                    if (kb.qKey.isPressed) climb -= 1f;
                    reset = kb.rKey.isPressed || kb.spaceKey.isPressed;
                    light = kb.nKey.isPressed;
                    names = kb.lKey.isPressed;
                    far = kb.gKey.isPressed;
                }
                // The wheel flies you along your line of sight for a moment: each notch covers roughly a fifth of the
                // way to what you look at. Like W / S it also sets the direction you keep drifting in afterwards:
                // wheel forward = towards where you look, wheel back = away from it.
                if (Mathf.Abs(_wheel) > 0.01f)
                {
                    fwdIn = Mathf.Clamp(fwdIn + _wheel * 3f, -1f, 1f);
                    _wheel *= Mathf.Exp(-5f * dt);
                }
                else _wheel = 0f;
                Fly(fwdIn, side, climb, dt);
                _cam.transform.localPosition = Vector3.zero;
                _cam.transform.localRotation = Quaternion.Euler(_pitch, _yaw, 0f);
            }
            if (reset && !_buttonPrev) ResetToIss();
            _buttonPrev = reset;
            if (light && !_lightPrev) _scene.AlwaysDay = !_scene.AlwaysDay;
            _lightPrev = light;
            if (names && !_namesPrev)
            {
                _names = !_names;
                _places.Visible = _names;
                _sky.Visible = _names;
            }
            _namesPrev = names;
            if (far && !_farPrev) ToggleFarView();
            _farPrev = far;

            StartOverTurkiye();
            DateTime now = HoldOrbit();
            PlaceHud();
            _scene.Update(now, _cam.transform.position, dt);
            Arrive(dt);
            // Close to the ground the near clipping plane comes in (50 m would cut away the rock you fly along).
            // With Google's 3D tiles, which use the ordinary depth buffer, the far plane comes in as well: the depth
            // buffer is spread over less, and nothing drawn then is further away than the sky.
            float nearClip = Mathf.Clamp((float)(_scene.HeightKm - _scene.GroundHeightKm) * 0.1f, 0.004f, 0.05f);
            if (Mathf.Abs(_cam.nearClipPlane - nearClip) > nearClip * 0.05f) _cam.nearClipPlane = nearClip;
            float farClip = _scene.GoogleGround ? 20000f : 300000f;
            if (_cam.farClipPlane != farClip) _cam.farClipPlane = farClip;
            _places.Update(_scene, _cam, dt);
            _sky.Update(_scene, _cam);
            _hudT += dt;
            if (_hudT >= 0.1f)
            {
                _hudT = 0f;
                UpdateHud();
            }
        }
    }

    /// <summary>
    /// Where the two telemetry panels are in the view, for the place and sky names: a name that would lie under a
    /// panel is hidden, so the names pass behind the panels instead of being written across the telemetry.
    /// The panels sit at (-x, y) and (+x, y) in the camera's own axes, at a fixed distance in front of it.
    /// </summary>
    public static class HudMask
    {
        static Transform _cam;
        static float _x, _y, _dist, _halfW, _halfH;

        public static void Set(Transform cam, float x, float y, float dist, float halfW, float halfH)
        {
            _cam = cam; _x = x; _y = y; _dist = dist; _halfW = halfW; _halfH = halfH;
        }

        /// <summary>True if a text box (world centre, half width and half height in world units) touches a panel.</summary>
        public static bool Covers(Vector3 centre, float halfWidth, float halfHeight)
        {
            if (_cam == null) return false;
            Vector3 p = _cam.InverseTransformPoint(centre);
            if (p.z <= 0.01f) return false;
            float k = _dist / p.z;                  // onto the panels' plane
            return Mathf.Abs(Mathf.Abs(p.x * k) - _x) < _halfW + halfWidth * k
                   && Mathf.Abs(p.y * k - _y) < _halfH + halfHeight * k;
        }
    }
}

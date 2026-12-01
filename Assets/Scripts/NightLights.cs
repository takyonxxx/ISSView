using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace IssView
{
    /// <summary>
    /// City lights for the night side: NASA's "Earth at Night" picture of 2012 (Black Marble, VIIRS), served as map
    /// tiles by NASA GIBS in the same Web Mercator scheme as the imagery, down to zoom 8 (about 600 m per pixel).
    /// Tiles are downloaded when first asked for (only in the real day / night lighting) and cached on disk
    /// (persistentDataPath/night/z/y/x.jpg). A tile is kept as long as an Earth tile uses it.
    /// </summary>
    public class NightLights
    {
        const string Url = "https://gibs.earthdata.nasa.gov/wmts/epsg3857/best/VIIRS_CityLights_2012/default//GoogleMapsCompatible_Level8/";
        public const int MaxZoom = 8;

        class Entry
        {
            public int z, x, y;
            public int state;               // 0 waiting, 1 downloading, 2 ready, 3 failed (retried later), 4 given up
            public Texture2D tex;
            public UnityWebRequest req;
            public int refs, fails;
            public float asked, retryAt;
        }

        readonly Dictionary<long, Entry> _map = new Dictionary<long, Entry>();
        readonly List<Entry> _loading = new List<Entry>();
        readonly List<long> _drop = new List<long>();
        int _budget;
        float _sweepAt;

        public static long Key(int z, int x, int y) { return ((long)z << 40) | ((long)x << 20) | (long)y; }

        static string CacheDir { get { return Path.Combine(Application.persistentDataPath, "night"); } }

        static string FilePath(Entry e)
        {
            return Path.Combine(Path.Combine(Path.Combine(CacheDir, e.z.ToString()), e.y.ToString()), e.x + ".jpg");
        }

        /// <summary>The picture of one tile, or null while it is not there (asking starts the download).</summary>
        public Texture2D Get(int z, int x, int y)
        {
            long key = Key(z, x, y);
            Entry e;
            if (!_map.TryGetValue(key, out e))
            {
                e = new Entry { z = z, x = x, y = y };
                _map[key] = e;
            }
            e.asked = Time.realtimeSinceStartup;
            if (e.state == 2) return e.tex;
            if (e.state == 1 || e.state == 4) return null;
            if (e.state == 3)
            {
                if (Time.realtimeSinceStartup < e.retryAt) return null;
                e.state = 0;
            }
            if (_budget <= 0) return null;                          // at most a few starts per frame
            _budget--;
            string path = FilePath(e);
            if (File.Exists(path))
            {
                byte[] data = null;
                try { data = File.ReadAllBytes(path); } catch (Exception) { }
                if (Decode(e, data)) return e.tex;
                try { File.Delete(path); } catch (Exception) { }
            }
            // Outside play mode web requests do not advance.
            if (!Application.isPlaying || _loading.Count >= 4) return null;
            e.req = UnityWebRequest.Get(Url + z + "/" + y + "/" + x + ".jpg");
            e.req.timeout = 25;
            e.req.SendWebRequest();
            e.state = 1;
            _loading.Add(e);
            return null;
        }

        public void AddRef(long key)
        {
            Entry e;
            if (_map.TryGetValue(key, out e)) e.refs++;
        }

        public void Release(long key)
        {
            Entry e;
            if (_map.TryGetValue(key, out e) && e.refs > 0) e.refs--;
        }

        /// <summary>Finishes downloads and frees pictures nobody uses any more. Call once per frame.</summary>
        public void Pump()
        {
            _budget = 4;
            for (int i = _loading.Count - 1; i >= 0; i--)
            {
                Entry e = _loading[i];
                if (e.req == null) { _loading.RemoveAt(i); continue; }
                if (!e.req.isDone) continue;
                bool ok = e.req.result == UnityWebRequest.Result.Success;
                byte[] data = ok ? e.req.downloadHandler.data : null;
                e.req.Dispose();
                e.req = null;
                _loading.RemoveAt(i);
                if (ok && Decode(e, data))
                {
                    try
                    {
                        string path = FilePath(e);
                        Directory.CreateDirectory(Path.GetDirectoryName(path));
                        File.WriteAllBytes(path, data);
                    }
                    catch (Exception) { }
                }
                else
                {
                    e.fails++;
                    e.state = e.fails >= 3 ? 4 : 3;
                    e.retryAt = Time.realtimeSinceStartup + 60f;
                }
            }
            float now = Time.realtimeSinceStartup;
            if (now < _sweepAt) return;
            _sweepAt = now + 5f;
            _drop.Clear();
            foreach (KeyValuePair<long, Entry> kv in _map)
            {
                Entry e = kv.Value;
                if (e.refs == 0 && e.state != 1 && now - e.asked > 20f) _drop.Add(kv.Key);
            }
            for (int i = 0; i < _drop.Count; i++)
            {
                Entry e = _map[_drop[i]];
                if (e.tex != null)
                {
                    if (Application.isPlaying) UnityEngine.Object.Destroy(e.tex); else UnityEngine.Object.DestroyImmediate(e.tex);
                }
                _map.Remove(_drop[i]);
            }
        }

        static bool Decode(Entry e, byte[] jpg)
        {
            if (jpg == null || jpg.Length < 200) return false;
            Texture2D t = new Texture2D(2, 2, TextureFormat.RGB24, true);
            if (!t.LoadImage(jpg, true) || t.width < 64)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(t); else UnityEngine.Object.DestroyImmediate(t);
                return false;
            }
            t.wrapMode = TextureWrapMode.Clamp;
            t.filterMode = FilterMode.Trilinear;
            e.tex = t;
            e.state = 2;
            return true;
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace IssView
{
    /// <summary>
    /// Real ground heights: the open "Terrain Tiles" data set on AWS (Mapzen terrarium PNG tiles, built from SRTM and
    /// other public elevation models; about 30 m detail at best). The tiles use the same Web Mercator scheme as the
    /// imagery, 256 x 256 heights each; a height in metres is red x 256 + green + blue / 256 - 32768.
    /// Tiles are downloaded when first asked for and cached on disk (persistentDataPath/dem/z/x/y.png). Sea floor depths
    /// in the data are clamped to 0: the sea is drawn at sea level.
    /// </summary>
    public class Elevation
    {
        public const string Url = "https://s3.amazonaws.com/elevation-tiles-prod/terrarium/";
        public const int Size = 256;
        const int MaxLoaded = 96;

        class Entry
        {
            public float[] km;              // Size x Size heights in km, row 0 = north
            public int state;               // 0 not there yet, 1 downloading, 2 ready, 3 failed
            public UnityWebRequest req;
            public float retryAt;
            public int used;
            public int z, x, y;
        }

        readonly Dictionary<long, Entry> _map = new Dictionary<long, Entry>();
        readonly List<Entry> _loading = new List<Entry>();
        int _clock;

        static long Key(int z, int x, int y) { return ((long)z << 40) | ((long)x << 20) | (long)y; }

        public static string CacheDir { get { return Path.Combine(Application.persistentDataPath, "dem"); } }

        public static string FilePath(int z, int x, int y)
        {
            return Path.Combine(Path.Combine(Path.Combine(CacheDir, z.ToString()), x.ToString()), y + ".png");
        }

        public static string Address(int z, int x, int y) { return Url + z + "/" + x + "/" + y + ".png"; }

        /// <summary>
        /// Asks for a height tile. Returns 2 and the heights when it is ready, 3 when it could not be had (draw flat),
        /// 0 while it is still on its way (it is requested by this call).
        /// </summary>
        public int Request(int z, int x, int y, out float[] km)
        {
            km = null;
            long key = Key(z, x, y);
            Entry e;
            if (!_map.TryGetValue(key, out e))
            {
                if (_map.Count >= MaxLoaded) Evict();
                e = new Entry { z = z, x = x, y = y };
                _map[key] = e;
            }
            e.used = ++_clock;
            if (e.state == 2)
            {
                km = e.km;
                return 2;
            }
            if (e.state == 3)
            {
                if (Time.realtimeSinceStartup < e.retryAt) return 3;
                e.state = 0;
            }
            if (e.state == 1) return 0;
            string path = FilePath(z, x, y);
            if (File.Exists(path))
            {
                byte[] data = null;
                try { data = File.ReadAllBytes(path); } catch (Exception) { }
                if (Decode(e, data))
                {
                    km = e.km;
                    return 2;
                }
                try { File.Delete(path); } catch (Exception) { }
            }
            // Outside play mode web requests do not advance; the editor capture downloads the file itself.
            if (!Application.isPlaying) return 0;
            e.req = UnityWebRequest.Get(Address(z, x, y));
            e.req.timeout = 25;
            e.req.SendWebRequest();
            e.state = 1;
            _loading.Add(e);
            return 0;
        }

        /// <summary>Finishes downloads. Call once per frame.</summary>
        public void Pump()
        {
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
                        string path = FilePath(e.z, e.x, e.y);
                        Directory.CreateDirectory(Path.GetDirectoryName(path));
                        File.WriteAllBytes(path, data);
                    }
                    catch (Exception) { }
                }
                else
                {
                    e.state = 3;
                    e.retryAt = Time.realtimeSinceStartup + 30f;
                }
            }
        }

        static bool Decode(Entry e, byte[] png)
        {
            if (png == null || png.Length < 100) return false;
            Texture2D t = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            try
            {
                if (!t.LoadImage(png, false) || t.width != Size || t.height != Size) return false;
                Color32[] px = t.GetPixels32();
                float[] km = new float[Size * Size];
                for (int row = 0; row < Size; row++)
                {
                    int src = (Size - 1 - row) * Size;          // texture rows run bottom to top
                    int dst = row * Size;
                    for (int col = 0; col < Size; col++)
                    {
                        Color32 c = px[src + col];
                        float m = c.r * 256f + c.g + c.b / 256f - 32768f;
                        km[dst + col] = m > 0f ? m * 0.001f : 0f;
                    }
                }
                e.km = km;
                e.state = 2;
                return true;
            }
            catch (Exception) { return false; }
            finally
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(t); else UnityEngine.Object.DestroyImmediate(t);
            }
        }

        void Evict()
        {
            // Drop the quarter that was used longest ago (never one that is still downloading).
            List<KeyValuePair<long, Entry>> all = new List<KeyValuePair<long, Entry>>(_map);
            all.Sort((a, b) => a.Value.used.CompareTo(b.Value.used));
            int drop = all.Count / 4;
            for (int i = 0; i < all.Count && drop > 0; i++)
            {
                if (all[i].Value.state == 1) continue;
                _map.Remove(all[i].Key);
                drop--;
            }
        }

        /// <summary>
        /// Ground height (km above sea level) at a point of the globe, from the finest height tile that is loaded;
        /// 0 if none is. Does not request anything.
        /// </summary>
        public double HeightKm(V3d dir)
        {
            double lat = Math.Asin(Math.Max(-1.0, Math.Min(1.0, dir.z))) / Astro.Deg, lon = Math.Atan2(dir.y, dir.x) / Astro.Deg;
            double la = Math.Max(-85.0, Math.Min(85.0, lat)) * Astro.Deg;
            double xf = (lon + 180.0) / 360.0, yf = (1.0 - Math.Log(Math.Tan(la) + 1.0 / Math.Cos(la)) / Math.PI) * 0.5;
            for (int z = 11; z >= 1; z--)
            {
                int n = 1 << z;
                double px = xf * n, py = yf * n;
                int tx = Math.Max(0, Math.Min(n - 1, (int)Math.Floor(px))), ty = Math.Max(0, Math.Min(n - 1, (int)Math.Floor(py)));
                Entry e;
                if (!_map.TryGetValue(Key(z, tx, ty), out e) || e.state != 2) continue;
                int cx = Math.Max(0, Math.Min(Size - 1, (int)((px - tx) * Size))), cy = Math.Max(0, Math.Min(Size - 1, (int)((py - ty) * Size)));
                return e.km[cy * Size + cx];
            }
            return 0.0;
        }
    }
}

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
        const int MaxLoaded = 320;
        /// <summary>
        /// The finest zoom that is downloaded. The data has no more detail than this almost anywhere (30 m), and finer
        /// tiles are not there for every place. Heights asked for at a finer zoom are interpolated from this one, and
        /// in the same way from the next coarser level whenever a tile could not be had: never a hole at sea level.
        /// </summary>
        public const int MaxZoom = 13;

        class Entry
        {
            public float[] km;              // Size x Size heights in km, row 0 = north
            public int state;               // 0 not there yet, 1 downloading, 2 ready, 3 failed, 4 not on the server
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
            if (e.state == 4) return 3;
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

        /// <summary>
        /// Asks for all height tiles that hold the pixels gx0..gx1, gy0..gy1 of zoom z (global pixel numbers:
        /// 256 per tile, x wraps around the globe). Returns 0 while one of them is still on its way, otherwise 2.
        /// </summary>
        public int RequestArea(int z, int gx0, int gy0, int gx1, int gy1)
        {
            if (z < 0) return 2;
            if (z > MaxZoom)
            {
                // Finer than what is downloaded: the same ground at the finest zoom there is (plus one pixel, for
                // the interpolation).
                int s = z - MaxZoom;
                return RequestArea(MaxZoom, gx0 >> s, gy0 >> s, (gx1 >> s) + 1, (gy1 >> s) + 1);
            }
            int n = 1 << z, total = n * Size;
            gy0 = Math.Max(0, Math.Min(total - 1, gy0));
            gy1 = Math.Max(0, Math.Min(total - 1, gy1));
            bool waiting = false, missing = false;
            float[] km;
            for (int ty = gy0 / Size; ty <= gy1 / Size; ty++)
                for (int tx = FloorDiv(gx0, Size); tx <= FloorDiv(gx1, Size); tx++)
                {
                    int r = Request(z, ((tx % n) + n) % n, ty, out km);
                    if (r == 0) waiting = true;
                    else if (r == 3) missing = true;
                }
            // A tile that cannot be had is filled in from the next coarser level: make sure that one is there.
            if (missing && RequestArea(z - 1, gx0 >> 1, gy0 >> 1, (gx1 >> 1) + 1, (gy1 >> 1) + 1) == 0) waiting = true;
            return waiting ? 0 : 2;
        }

        /// <summary>The files RequestArea would need: (address, path) of each tile, for the editor capture.</summary>
        public static void AreaFiles(int z, int gx0, int gy0, int gx1, int gy1, List<KeyValuePair<string, string>> into, HashSet<string> seen)
        {
            if (z < 0) return;
            if (z > MaxZoom)
            {
                int s = z - MaxZoom;
                z = MaxZoom; gx0 >>= s; gy0 >>= s; gx1 = (gx1 >> s) + 1; gy1 = (gy1 >> s) + 1;
            }
            int n = 1 << z, total = n * Size;
            gy0 = Math.Max(0, Math.Min(total - 1, gy0));
            gy1 = Math.Max(0, Math.Min(total - 1, gy1));
            for (int ty = gy0 / Size; ty <= gy1 / Size; ty++)
                for (int tx = FloorDiv(gx0, Size); tx <= FloorDiv(gx1, Size); tx++)
                {
                    int x = ((tx % n) + n) % n;
                    string path = FilePath(z, x, ty);
                    if (seen.Add(path) && !File.Exists(path)) into.Add(new KeyValuePair<string, string>(Address(z, x, ty), path));
                }
        }

        static int FloorDiv(int a, int b) { return a >= 0 ? a / b : -((-a + b - 1) / b); }

        Entry _last;
        long _lastKey = -1;

        /// <summary>
        /// Height (km) of one pixel of zoom z by its global pixel number. Neighbouring imagery tiles read their shared
        /// edge from the same pixels this way, so their edges fit exactly. If that zoom is finer than what is
        /// downloaded, or its tile is not loaded (it failed, or is not on the server), the height is interpolated from
        /// the finest coarser level that is loaded there; 0 only if nothing at all is loaded.
        /// </summary>
        public float Pixel(int z, int gx, int gy)
        {
            float v;
            if (z <= MaxZoom && TryPixel(z, gx, gy, out v)) return v;
            for (int zz = Math.Min(z - 1, MaxZoom); zz >= 0; zz--)
            {
                // The same spot in the coarser level's pixel numbers (a pixel number is the position of its corner).
                double k = 1.0 / (1 << (z - zz));
                double fx = gx * k, fy = gy * k;
                int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy);
                float tx = (float)(fx - x0), ty = (float)(fy - y0);
                float a, b, c, d;
                if (!TryPixel(zz, x0, y0, out a)) continue;
                if (tx <= 0f && ty <= 0f) return a;
                if (!TryPixel(zz, x0 + 1, y0, out b) || !TryPixel(zz, x0, y0 + 1, out c) || !TryPixel(zz, x0 + 1, y0 + 1, out d)) continue;
                return (a + (b - a) * tx) * (1f - ty) + (c + (d - c) * tx) * ty;
            }
            return 0f;
        }

        /// <summary>The height of one pixel if its tile is loaded.</summary>
        bool TryPixel(int z, int gx, int gy, out float km)
        {
            km = 0f;
            int n = 1 << z, total = n * Size;
            gx = ((gx % total) + total) % total;
            gy = gy < 0 ? 0 : gy >= total ? total - 1 : gy;
            long key = Key(z, gx / Size, gy / Size);
            if (key != _lastKey)
            {
                _lastKey = key;
                if (!_map.TryGetValue(key, out _last)) _last = null;
            }
            Entry e = _last;
            if (e == null || e.state != 2) return false;
            km = e.km[(gy % Size) * Size + (gx % Size)];
            return true;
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
                // The server answers 403 or 404 for a tile it does not have: do not ask again.
                bool none = !ok && (e.req.responseCode == 403 || e.req.responseCode == 404);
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
                else if (none) e.state = 4;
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
                _lastKey = -1;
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
            for (int z = MaxZoom; z >= 1; z--)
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

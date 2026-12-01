using System;
using System.Collections.Generic;
using UnityEngine;

namespace IssView
{
    /// <summary>
    /// Names of the brightest stars and of the best known galaxies, clusters and nebulae, written next to them on the sky.
    /// Each label sits just below its object, faces you and has a fixed apparent size. Labels are hidden where the Earth
    /// covers the sky and while the daytime sky hides the stars (low in the atmosphere).
    /// Positions are J2000 right ascension (hours) and declination (degrees), rounded; this is a hand-written list.
    /// </summary>
    public class SkyLabels
    {
        struct Item
        {
            public string name;
            public double raDeg, decDeg;
            public bool deep;           // galaxy, cluster or nebula (shown in a different colour)
        }

        class Label
        {
            public Transform root;
            public Item item;
        }

        /// <summary>False hides all names on the sky.</summary>
        public bool Visible = true;

        const float Dist = 4000f;               // km; anywhere inside the sky sphere will do, nothing here uses depth
        const float StarSizeDeg = 0.80f;        // apparent height of the letters
        const float DeepSizeDeg = 0.90f;
        const float GapDeg = 0.90f;             // the text starts this far below the object

        readonly List<Item> _items = new List<Item>(64);
        readonly List<Label> _labels = new List<Label>(64);
        Transform _root;
        Font _font;

        void Star(string name, double raHours, double decDeg)
        {
            _items.Add(new Item { name = name, raDeg = raHours * 15.0, decDeg = decDeg, deep = false });
        }

        void Deep(string name, double raHours, double decDeg)
        {
            _items.Add(new Item { name = name, raDeg = raHours * 15.0, decDeg = decDeg, deep = true });
        }

        void Fill()
        {
            // ---- The brightest stars, and a few fainter ones that everybody knows
            Star("Sirius", 6.752, -16.72); Star("Canopus", 6.399, -52.70); Star("Alpha Centauri", 14.660, -60.83);
            Star("Arcturus", 14.261, 19.18); Star("Vega", 18.616, 38.78); Star("Capella", 5.278, 46.00);
            Star("Rigel", 5.242, -8.20); Star("Procyon", 7.655, 5.22); Star("Achernar", 1.629, -57.24);
            Star("Betelgeuse", 5.919, 7.41); Star("Hadar", 14.064, -60.37); Star("Altair", 19.846, 8.87);
            Star("Acrux", 12.443, -63.10); Star("Aldebaran", 4.599, 16.51); Star("Antares", 16.490, -26.43);
            Star("Spica", 13.420, -11.16); Star("Pollux", 7.755, 28.03); Star("Fomalhaut", 22.961, -29.62);
            Star("Deneb", 20.690, 45.28); Star("Mimosa", 12.795, -59.69); Star("Regulus", 10.140, 11.97);
            Star("Castor", 7.577, 31.89); Star("Bellatrix", 5.419, 6.35); Star("Elnath", 5.438, 28.61);
            Star("Alhena", 6.629, 16.40); Star("Adhara", 6.977, -28.97); Star("Polaris", 2.530, 89.26);
            Star("Dubhe", 11.062, 61.75); Star("Mizar", 13.399, 54.93); Star("Alkaid", 13.792, 49.31);
            Star("Alpheratz", 0.140, 29.09); Star("Mirach", 1.163, 35.62); Star("Mirfak", 3.405, 49.86);
            Star("Algol", 3.136, 40.96); Star("Hamal", 2.120, 23.46); Star("Schedar", 0.675, 56.54);
            Star("Denebola", 11.818, 14.57); Star("Alphard", 9.460, -8.66); Star("Rasalhague", 17.582, 12.56);
            Star("Shaula", 17.560, -37.10); Star("Kaus Australis", 18.403, -34.38); Star("Nunki", 18.921, -26.30);
            Star("Diphda", 0.727, -17.99); Star("Alnair", 22.137, -46.96); Star("Peacock", 20.427, -56.74);

            // ---- Galaxies, clusters and nebulae that show on the sky map
            Deep("ANDROMEDA GALAXY", 0.712, 41.27); Deep("TRIANGULUM GALAXY", 1.564, 30.66);
            Deep("LARGE MAGELLANIC CLOUD", 5.392, -69.76); Deep("SMALL MAGELLANIC CLOUD", 0.877, -72.80);
            Deep("CENTRE OF THE MILKY WAY", 17.761, -29.01); Deep("PLEIADES", 3.790, 24.12);
            Deep("ORION NEBULA", 5.588, -5.39); Deep("OMEGA CENTAURI", 13.447, -47.48);
            Deep("CARINA NEBULA", 10.752, -59.87); Deep("BEEHIVE CLUSTER", 8.667, 19.67);
            Deep("DOUBLE CLUSTER", 2.33, 57.1);
        }

        public void Build(Transform parent)
        {
            Fill();
            _root = new GameObject("SkyLabels").transform;
            _root.SetParent(parent, false);
            try { _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); }
            catch (Exception) { _font = null; }
            if (_font == null) _font = Font.CreateDynamicFontFromOSFont("Arial", 64);
            for (int i = 0; i < _items.Count; i++)
            {
                Label l = new Label();
                l.item = _items[i];
                GameObject go = new GameObject(l.item.name);
                l.root = go.transform;
                l.root.SetParent(_root, false);
                TextMesh tm = go.AddComponent<TextMesh>();
                tm.font = _font;
                tm.fontSize = 64;
                tm.characterSize = 1f / 5.2f;           // letters about 1 unit high; the label is scaled as a whole
                tm.anchor = TextAnchor.UpperCenter;
                tm.alignment = TextAlignment.Center;
                tm.text = l.item.name;
                tm.color = l.item.deep ? new Color(1f, 0.84f, 0.55f, 0.95f) : new Color(0.72f, 0.86f, 1f, 0.85f);
                Renderer r = go.GetComponent<Renderer>();
                if (_font != null) r.sharedMaterial = _font.material;
                r.sortingOrder = 20;                    // below the place names (29, 30)
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                go.SetActive(false);
                _labels.Add(l);
            }
        }

        /// <summary>Places the labels (every frame: the sky turns with your orbit and with the view tilt).</summary>
        public void Update(OrbitScene scene, Camera cam)
        {
            if (_root == null || scene == null || cam == null || scene.EarthTransform == null) return;
            Vector3 camPos = cam.transform.position;
            Vector3 camUp = cam.transform.up;
            Vector3 toEarth = scene.EarthTransform.position - camPos;
            // The Earth plus the bright part of its atmosphere hides what is behind it.
            const float block = OrbitScene.R + 60f;
            bool skyVisible = Visible && scene.StarVisibility > 0.35f;
            for (int i = 0; i < _labels.Count; i++)
            {
                Label l = _labels[i];
                Vector3 dir = scene.SkyDirection(l.item.raDeg, l.item.decDeg);
                bool visible = skyVisible;
                if (visible)
                {
                    float along = Vector3.Dot(toEarth, dir);
                    if (along > 0f && (toEarth - dir * along).sqrMagnitude < block * block) visible = false;
                }
                // Upright with respect to the world's up, so that the names do not swim when you turn your head; only
                // straight above and below you (where that is undefined) your own up direction is used.
                Vector3 up = Vector3.up - dir * dir.y;
                if (up.sqrMagnitude < 0.04f) up = camUp - dir * Vector3.Dot(camUp, dir);
                up = up.sqrMagnitude > 1e-6f ? up.normalized : Vector3.up;
                Vector3 pos = camPos + (dir - up * Mathf.Tan(GapDeg * Mathf.Deg2Rad)) * Dist;
                float size = Dist * Mathf.Tan((l.item.deep ? DeepSizeDeg : StarSizeDeg) * Mathf.Deg2Rad);
                // Not across the telemetry panels (the text hangs below its point: about 0.6 letter heights wide per letter).
                if (visible && HudMask.Covers(pos - up * (0.6f * size), 0.3f * l.item.name.Length * size, 0.7f * size))
                    visible = false;
                if (l.root.gameObject.activeSelf != visible) l.root.gameObject.SetActive(visible);
                if (!visible) continue;
                l.root.SetPositionAndRotation(pos, Quaternion.LookRotation(dir, up));
                l.root.localScale = new Vector3(size, size, size);
            }
        }
    }
}

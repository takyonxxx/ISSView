using System;
using System.Collections.Generic;
using UnityEngine;

namespace IssView
{
    /// <summary>
    /// Names of important places, shown on the Earth while you pass over them. Each label sits at the real position of
    /// the place on the globe, always faces you and keeps the same apparent size whatever the distance.
    /// Three tiers: 1 = capitals of the world's largest metropolitan areas, seas and other landmarks seen from far away,
    /// 2 = major cities, 3 = regional detail (mostly Türkiye). The lower you fly, the more tiers are shown.
    /// Coordinates are approximate (about 0.1 degree); this is a hand-written list, not a gazetteer.
    /// </summary>
    public class PlaceLabels
    {
        struct Place
        {
            public string name;
            public float lat, lon;
            public int tier;
            public V3d dir;
            public bool pin;        // always shown while in range, even when there are more names than labels
            public bool hist;       // ancient ruins / archaeological site: written in claret red
            // Where "go to" puts you, for a place with a view of its own: looking along the compass bearing viewBrg
            // (degrees; NaN = no view of its own), viewUp km above the ground, viewBack km short of the place.
            public float viewBrg, viewUp, viewBack;
            // Other words the place is found by in the "go to" search (not shown on the label), or null.
            public string alias;
        }

        class Label
        {
            public Transform root;
            public TextMesh text, shadow;
            public int place = -1;
        }

        /// <summary>False hides all place names.</summary>
        public bool Visible = true;

        const int MaxLabels = 96;
        const float R = OrbitScene.R;
        static readonly float[] TierRangeKm = { 0f, 2600f, 1500f, 800f };      // at the station's height
        static readonly float[] TierSizeDeg = { 0f, 1.25f, 1.0f, 0.85f };       // apparent height of the letters

        readonly List<Place> _places = new List<Place>(256);
        readonly List<Label> _labels = new List<Label>(MaxLabels);
        readonly List<int> _pick = new List<int>(64);
        Transform _root;
        Font _font;
        float _selectT = 99f;

        void Add(int tier, string name, float lat, float lon, bool pin = false)
        {
            Place p;
            p.pin = pin;
            p.hist = false;
            p.viewBrg = float.NaN;
            p.viewUp = 0f;
            p.viewBack = 0f;
            p.alias = null;
            p.name = name;
            p.lat = lat;
            p.lon = lon;
            p.tier = tier;
            p.dir = Astro.DirFromLatLon(lat, lon);
            _places.Add(p);
        }

        /// <summary>An ancient site: always shown while in range (like the cities of tier 2), in claret red.</summary>
        void Hist(string name, float lat, float lon)
        {
            Add(2, name, lat, lon, true);
            Place p = _places[_places.Count - 1];
            p.hist = true;
            _places[_places.Count - 1] = p;
        }

        /// <summary>Gives the place added last more words to be found by in the search (see Place.alias).</summary>
        void Alias(string words)
        {
            Place p = _places[_places.Count - 1];
            p.alias = words;
            _places[_places.Count - 1] = p;
        }

        /// <summary>Gives the place added last a "go to" view of its own (see Place.viewBrg).</summary>
        void View(float bearingDeg, float upKm, float backKm)
        {
            Place p = _places[_places.Count - 1];
            p.viewBrg = bearingDeg;
            p.viewUp = upKm;
            p.viewBack = backKm;
            _places[_places.Count - 1] = p;
        }

        /// <summary>The "go to" view of a place, if it has one of its own.</summary>
        public bool ViewOf(int place, out float bearingDeg, out float upKm, out float backKm)
        {
            Place p = _places[place];
            bearingDeg = p.viewBrg; upKm = p.viewUp; backKm = p.viewBack;
            return !float.IsNaN(p.viewBrg);
        }

        void FillPlaces()
        {
            // ---- Ancient ruins and archaeological sites: Turkiye
            Hist("Efes", 37.94f, 27.34f); Hist("Troya", 39.957f, 26.239f); Hist("Bergama (Pergamon)", 39.13f, 27.18f);
            Hist("G\u00F6bekli Tepe", 37.223f, 38.922f); Hist("Hattu\u015Fa", 40.02f, 34.615f); Hist("\u00C7atalh\u00F6y\u00FCk", 37.667f, 32.828f);
            Hist("Nemrut Da\u011F\u0131", 37.981f, 38.741f); Hist("Afrodisias", 37.709f, 28.724f); Hist("Hierapolis", 37.925f, 29.126f);
            Hist("Aspendos", 36.939f, 31.172f); Hist("Perge", 36.961f, 30.854f); Hist("Side", 36.767f, 31.389f);
            Hist("Sagalassos", 37.678f, 30.519f); Hist("Termessos", 36.983f, 30.464f); Hist("Xanthos", 36.357f, 29.318f);
            Hist("Patara", 36.26f, 29.32f); Hist("Myra", 36.26f, 29.985f); Hist("Olympos", 36.397f, 30.473f);
            Hist("Phaselis", 36.524f, 30.552f); Hist("Knidos", 36.687f, 27.374f); Hist("Didyma", 37.385f, 27.256f);
            Hist("Milet", 37.531f, 27.278f); Hist("Priene", 37.659f, 27.297f); Hist("Sardes", 38.488f, 28.04f);
            Hist("Assos", 39.488f, 26.337f); Hist("Gordion", 39.652f, 31.979f); Hist("Ani", 40.507f, 43.573f);
            Hist("Zeugma", 37.058f, 37.866f); Hist("Dara", 37.18f, 40.95f); Hist("Harran", 36.863f, 39.031f);
            Hist("Karatepe", 37.296f, 36.254f); Hist("Alacah\u00F6y\u00FCk", 40.234f, 34.695f); Hist("Aizanoi", 39.2f, 29.61f);
            Hist("Laodikeia", 37.836f, 29.108f); Hist("Kaunos", 36.826f, 28.621f); Hist("Arykanda", 36.513f, 30.06f);
            Hist("S\u00FCmela", 40.69f, 39.658f); Hist("Derinkuyu", 38.374f, 34.735f); Hist("K\u00FCltepe", 38.85f, 35.635f);
            Hist("Arslantepe", 38.382f, 38.361f); Hist("Letoon", 36.332f, 29.29f); Hist("Anavarza", 37.25f, 35.9f);
            Hist("Hasankeyf", 37.714f, 41.413f); Hist("Stratonikeia", 37.315f, 28.066f); Hist("Teos", 38.177f, 26.785f);
            Hist("Anemurium", 36.024f, 32.803f); Hist("Uzuncabur\u00E7", 36.58f, 33.925f); Hist("Midas Yaz\u0131l\u0131kaya", 39.2f, 30.71f);
            // ---- Ancient ruins and archaeological sites: the rest of the world
            Hist("Giza Pyramids", 29.979f, 31.134f); Hist("Karnak", 25.719f, 32.657f); Hist("Abu Simbel", 22.337f, 31.626f);
            Hist("Petra", 30.329f, 35.444f); Hist("Palmyra", 34.551f, 38.269f); Hist("Baalbek", 34.007f, 36.204f);
            Hist("Jerash", 32.281f, 35.891f); Hist("Persepolis", 29.935f, 52.891f); Hist("Babylon", 32.542f, 44.421f);
            Hist("Ur", 30.963f, 46.103f); Hist("Acropolis", 37.971f, 23.726f); Hist("Delphi", 38.482f, 22.501f);
            Hist("Olympia", 37.638f, 21.63f); Hist("Mycenae", 37.731f, 22.756f); Hist("Knossos", 35.298f, 25.163f);
            Hist("Delos", 37.4f, 25.27f); Hist("Colosseum", 41.89f, 12.492f); Hist("Pompeii", 40.751f, 14.487f);
            Hist("Paestum", 40.42f, 15.005f); Hist("Stonehenge", 51.179f, -1.826f); Hist("Carthage", 36.853f, 10.323f);
            Hist("Leptis Magna", 32.638f, 14.29f); Hist("Machu Picchu", -13.163f, -72.545f); Hist("Chichen Itza", 20.683f, -88.569f);
            Hist("Teotihuacan", 19.692f, -98.844f); Hist("Tikal", 17.222f, -89.624f); Hist("Nazca Lines", -14.74f, -75.13f);
            Hist("Angkor Wat", 13.412f, 103.867f); Hist("Terracotta Army", 34.384f, 109.278f); Hist("Mohenjo-daro", 27.329f, 68.139f);
            Hist("Borobudur", -7.608f, 110.204f); Hist("Bagan", 21.172f, 94.86f); Hist("Easter Island Moai", -27.12f, -109.35f);
            Hist("Great Zimbabwe", -20.27f, 30.93f);

            // ---- Tier 1: seen from far away
            // Ayas (a district of Ankara, 45 km west of the city): always shown while it is in range.
            Add(2, "Aya\u015F", 40.02f, 32.33f, true);
            // Monument Valley: the middle of its three famous buttes (West Mitten 36.9908 N 110.0962 W, East Mitten
            // 36.9883 N 110.0699 W, Merrick Butte 36.9806 N 110.0860 W); always shown while it is in range.
            // "Go to" gives the classic view: from the west (where the visitor centre is), 500 m up, 4 km away,
            // looking east-north-east with the Mittens left and in the middle and Merrick Butte on the right.
            Add(2, "Monument Valley", 36.9866f, -110.0840f, true);
            View(78f, 0.5f, 4f);
            // Horseshoe Bend: the loop of the Colorado River near Page, Arizona (in Glen Canyon, a few km upstream of
            // where the Grand Canyon begins; widely known as "the Grand Canyon horseshoe", hence the search words).
            // The label is on the rock inside the loop. "Go to" gives the view from the overlook on the east rim:
            // looking west, the loop in front of you. Coordinates are approximate.
            Add(2, "Horseshoe Bend", 36.8795f, -111.5150f, true);
            Alias("grand canyon horseshoe glen canyon colorado river page arizona at nali");
            View(270f, 0.35f, 1.0f);
            Add(2, "Grand Canyon", 36.10f, -112.10f, true);
            Alias("colorado river arizona buyuk kanyon");
            Add(1, "Istanbul", 41.01f, 28.98f); Add(1, "Ankara", 39.93f, 32.86f); Add(1, "London", 51.51f, -0.13f);
            Add(1, "Paris", 48.86f, 2.35f); Add(1, "Berlin", 52.52f, 13.40f); Add(1, "Madrid", 40.42f, -3.70f);
            Add(1, "Rome", 41.90f, 12.50f); Add(1, "Moscow", 55.75f, 37.62f); Add(1, "Cairo", 30.04f, 31.24f);
            Add(1, "Tehran", 35.69f, 51.39f); Add(1, "Baghdad", 33.31f, 44.37f); Add(1, "Riyadh", 24.71f, 46.68f);
            Add(1, "Dubai", 25.20f, 55.27f); Add(1, "Karachi", 24.86f, 67.01f); Add(1, "Delhi", 28.61f, 77.21f);
            Add(1, "Mumbai", 19.08f, 72.88f); Add(1, "Dhaka", 23.81f, 90.41f); Add(1, "Bangkok", 13.76f, 100.50f);
            Add(1, "Singapore", 1.35f, 103.82f); Add(1, "Jakarta", -6.21f, 106.85f); Add(1, "Beijing", 39.90f, 116.41f);
            Add(1, "Shanghai", 31.23f, 121.47f); Add(1, "Hong Kong", 22.32f, 114.17f); Add(1, "Seoul", 37.57f, 126.98f);
            Add(1, "Tokyo", 35.68f, 139.69f); Add(1, "Manila", 14.60f, 120.98f); Add(1, "Sydney", -33.87f, 151.21f);
            Add(1, "Lagos", 6.52f, 3.38f); Add(1, "Kinshasa", -4.44f, 15.27f); Add(1, "Nairobi", -1.29f, 36.82f);
            Add(1, "Johannesburg", -26.20f, 28.05f); Add(1, "Cape Town", -33.92f, 18.42f); Add(1, "New York", 40.71f, -74.01f);
            Add(1, "Los Angeles", 34.05f, -118.24f); Add(1, "Chicago", 41.88f, -87.63f); Add(1, "Houston", 29.76f, -95.37f);
            Add(1, "Mexico City", 19.43f, -99.13f); Add(1, "Bogota", 4.71f, -74.07f); Add(1, "Lima", -12.05f, -77.04f);
            Add(1, "Sao Paulo", -23.55f, -46.63f); Add(1, "Rio de Janeiro", -22.91f, -43.17f); Add(1, "Buenos Aires", -34.60f, -58.38f);
            Add(1, "Santiago", -33.45f, -70.67f); Add(1, "Toronto", 43.65f, -79.38f);
            Add(1, "BLACK SEA", 43.3f, 34.5f); Add(1, "MEDITERRANEAN SEA", 34.5f, 20.0f); Add(1, "CASPIAN SEA", 41.5f, 50.8f);
            Add(1, "RED SEA", 20.5f, 38.5f); Add(1, "PERSIAN GULF", 26.8f, 51.5f); Add(1, "SAHARA", 23.0f, 12.0f);
            Add(1, "ARABIAN DESERT", 22.0f, 48.0f); Add(1, "HIMALAYA", 28.3f, 85.0f); Add(1, "ALPS", 46.5f, 9.8f);
            Add(1, "ANDES", -17.0f, -68.5f); Add(1, "AMAZON", -3.5f, -62.0f); Add(1, "GREAT LAKES", 45.0f, -84.5f);
            Add(1, "CARIBBEAN SEA", 15.5f, -75.0f); Add(1, "GULF OF MEXICO", 25.0f, -90.0f); Add(1, "LAKE VICTORIA", -1.0f, 33.0f);
            Add(1, "MADAGASCAR", -19.0f, 46.7f); Add(1, "BAY OF BENGAL", 15.0f, 88.0f); Add(1, "SEA OF JAPAN", 40.0f, 135.0f);
            Add(1, "TIBET", 32.5f, 88.0f); Add(1, "GOBI", 43.5f, 105.0f); Add(1, "SIBERIA", 51.6f, 100.0f);
            Add(1, "ATLANTIC OCEAN", 30.0f, -42.0f); Add(1, "SOUTH ATLANTIC", -22.0f, -15.0f); Add(1, "PACIFIC OCEAN", 15.0f, -150.0f);
            Add(1, "SOUTH PACIFIC", -25.0f, -130.0f); Add(1, "INDIAN OCEAN", -20.0f, 80.0f); Add(1, "AUSTRALIA", -25.0f, 134.0f);
            Add(1, "NEW ZEALAND", -41.5f, 173.0f); Add(1, "PATAGONIA", -46.0f, -70.0f); Add(1, "HAWAII", 20.5f, -157.0f);

            // ---- Tier 2: major cities and features
            Add(2, "Izmir", 38.42f, 27.14f); Add(2, "Antalya", 36.90f, 30.70f); Add(2, "Adana", 37.00f, 35.32f);
            Add(2, "Bursa", 40.19f, 29.06f); Add(2, "Konya", 37.87f, 32.48f); Add(2, "Trabzon", 41.00f, 39.72f);
            Add(2, "Gaziantep", 37.07f, 37.38f); Add(2, "Diyarbakir", 37.91f, 40.24f); Add(2, "Erzurum", 39.90f, 41.27f);
            Add(2, "Van", 38.49f, 43.38f); Add(2, "Athens", 37.98f, 23.73f); Add(2, "Sofia", 42.70f, 23.32f);
            Add(2, "Bucharest", 44.43f, 26.10f); Add(2, "Belgrade", 44.79f, 20.45f); Add(2, "Budapest", 47.50f, 19.04f);
            Add(2, "Vienna", 48.21f, 16.37f); Add(2, "Prague", 50.08f, 14.44f); Add(2, "Warsaw", 52.23f, 21.01f);
            Add(2, "Kyiv", 50.45f, 30.52f); Add(2, "Minsk", 53.90f, 27.57f); Add(2, "Stockholm", 59.33f, 18.07f);
            Add(2, "Copenhagen", 55.68f, 12.57f); Add(2, "Amsterdam", 52.37f, 4.90f); Add(2, "Brussels", 50.85f, 4.35f);
            Add(2, "Munich", 48.14f, 11.58f); Add(2, "Milan", 45.46f, 9.19f); Add(2, "Barcelona", 41.39f, 2.17f);
            Add(2, "Lisbon", 38.72f, -9.14f); Add(2, "Dublin", 53.35f, -6.26f); Add(2, "Casablanca", 33.57f, -7.59f);
            Add(2, "Algiers", 36.75f, 3.06f); Add(2, "Tunis", 36.81f, 10.18f); Add(2, "Tripoli", 32.89f, 13.19f);
            Add(2, "Alexandria", 31.20f, 29.92f); Add(2, "Jerusalem", 31.78f, 35.22f); Add(2, "Beirut", 33.89f, 35.50f);
            Add(2, "Damascus", 33.51f, 36.29f); Add(2, "Aleppo", 36.20f, 37.16f); Add(2, "Nicosia", 35.17f, 33.36f);
            Add(2, "Tbilisi", 41.72f, 44.79f); Add(2, "Yerevan", 40.18f, 44.51f); Add(2, "Baku", 40.41f, 49.87f);
            Add(2, "Tabriz", 38.08f, 46.29f); Add(2, "Kuwait City", 29.38f, 47.99f); Add(2, "Doha", 25.29f, 51.53f);
            Add(2, "Jeddah", 21.49f, 39.19f); Add(2, "Mecca", 21.39f, 39.86f); Add(2, "Muscat", 23.59f, 58.41f);
            Add(2, "Kabul", 34.56f, 69.21f); Add(2, "Tashkent", 41.30f, 69.24f); Add(2, "Almaty", 43.24f, 76.89f);
            Add(2, "Lahore", 31.55f, 74.34f); Add(2, "Kolkata", 22.57f, 88.36f); Add(2, "Chennai", 13.08f, 80.27f);
            Add(2, "Bengaluru", 12.97f, 77.59f); Add(2, "Colombo", 6.93f, 79.86f); Add(2, "Kathmandu", 27.72f, 85.32f);
            Add(2, "Yangon", 16.87f, 96.20f); Add(2, "Hanoi", 21.03f, 105.85f); Add(2, "Ho Chi Minh City", 10.82f, 106.63f);
            Add(2, "Kuala Lumpur", 3.14f, 101.69f); Add(2, "Chengdu", 30.57f, 104.07f); Add(2, "Guangzhou", 23.13f, 113.26f);
            Add(2, "Wuhan", 30.59f, 114.31f); Add(2, "Taipei", 25.03f, 121.57f); Add(2, "Osaka", 34.69f, 135.50f);
            Add(2, "Ulaanbaatar", 47.89f, 106.91f); Add(2, "Perth", -31.95f, 115.86f); Add(2, "Melbourne", -37.81f, 144.96f);
            Add(2, "Brisbane", -27.47f, 153.03f); Add(2, "Auckland", -36.85f, 174.76f); Add(2, "Khartoum", 15.50f, 32.56f);
            Add(2, "Addis Ababa", 9.03f, 38.74f); Add(2, "Dar es Salaam", -6.79f, 39.21f); Add(2, "Luanda", -8.84f, 13.23f);
            Add(2, "Accra", 5.60f, -0.19f); Add(2, "Dakar", 14.72f, -17.47f); Add(2, "Abuja", 9.06f, 7.49f);
            Add(2, "Washington", 38.91f, -77.04f); Add(2, "Miami", 25.76f, -80.19f); Add(2, "Atlanta", 33.75f, -84.39f);
            Add(2, "Dallas", 32.78f, -96.80f); Add(2, "Denver", 39.74f, -104.99f); Add(2, "San Francisco", 37.77f, -122.42f);
            Add(2, "Seattle", 47.61f, -122.33f); Add(2, "Vancouver", 49.28f, -123.12f); Add(2, "Montreal", 45.50f, -73.57f);
            Add(2, "Havana", 23.11f, -82.37f); Add(2, "Panama City", 8.98f, -79.52f); Add(2, "Caracas", 10.48f, -66.90f);
            Add(2, "Quito", -0.18f, -78.47f); Add(2, "La Paz", -16.49f, -68.12f); Add(2, "Brasilia", -15.79f, -47.88f);
            Add(2, "Montevideo", -34.90f, -56.16f);
            Add(2, "AEGEAN SEA", 38.5f, 25.2f); Add(2, "SEA OF MARMARA", 40.67f, 28.3f); Add(2, "CYPRUS", 35.0f, 33.2f);
            Add(2, "CRETE", 35.2f, 24.9f); Add(2, "CRIMEA", 45.2f, 34.3f); Add(2, "CAUCASUS", 42.7f, 44.0f);
            Add(2, "ANATOLIA", 38.9f, 34.0f); Add(2, "NILE DELTA", 31.0f, 31.0f); Add(2, "SINAI", 29.5f, 34.0f);
            Add(2, "MESOPOTAMIA", 32.5f, 45.0f); Add(2, "ADRIATIC SEA", 43.0f, 15.5f); Add(2, "SICILY", 37.6f, 14.1f);
            Add(2, "PYRENEES", 42.7f, 0.7f); Add(2, "BALTIC SEA", 57.0f, 19.5f); Add(2, "ARAL SEA", 45.0f, 60.0f);
            Add(2, "LAKE BAIKAL", 53.5f, 108.0f); Add(2, "FLORIDA", 28.0f, -81.6f); Add(2, "BAJA CALIFORNIA", 27.5f, -113.5f);
            Add(2, "ROCKY MOUNTAINS", 44.0f, -110.0f); Add(2, "YUCATAN", 19.5f, -89.0f);

            // ---- Tier 3: regional detail
            Add(3, "Edirne", 41.68f, 26.56f); Add(3, "Canakkale", 40.15f, 26.41f); Add(3, "Balikesir", 39.65f, 27.89f);
            Add(3, "Mugla", 37.22f, 28.36f); Add(3, "Fethiye", 36.62f, 29.12f); Add(3, "Denizli", 37.78f, 29.09f);
            Add(3, "Eskisehir", 39.78f, 30.52f); Add(3, "Kocaeli", 40.77f, 29.92f); Add(3, "Zonguldak", 41.45f, 31.79f);
            Add(3, "Kastamonu", 41.38f, 33.78f); Add(3, "Sinop", 42.03f, 35.15f); Add(3, "Samsun", 41.29f, 36.33f);
            Add(3, "Kayseri", 38.73f, 35.48f); Add(3, "Sivas", 39.75f, 37.02f); Add(3, "Malatya", 38.35f, 38.31f);
            Add(3, "Mersin", 36.81f, 34.64f); Add(3, "Hatay", 36.20f, 36.16f); Add(3, "Sanliurfa", 37.16f, 38.79f);
            Add(3, "Mardin", 37.31f, 40.74f); Add(3, "Batman", 37.88f, 41.13f); Add(3, "Rize", 41.02f, 40.52f);
            Add(3, "Kars", 40.60f, 43.10f); Add(3, "Hakkari", 37.58f, 43.74f); Add(3, "Alanya", 36.54f, 32.00f);
            Add(3, "Bodrum", 37.03f, 27.43f); Add(3, "Cappadocia", 38.64f, 34.83f);
            Add(3, "Lake Tuz", 38.75f, 33.40f); Add(3, "Lake Van", 38.65f, 42.90f); Add(3, "Mt Ararat", 39.70f, 44.30f);
            Add(3, "Mt Erciyes", 38.53f, 35.45f); Add(3, "Bosphorus", 41.12f, 29.08f); Add(3, "Dardanelles", 40.20f, 26.40f);
            Add(3, "Gulf of Iskenderun", 36.7f, 35.9f); Add(3, "Gulf of Antalya", 36.5f, 31.0f); Add(3, "Taurus Mountains", 37.0f, 33.0f);
            Add(3, "Ataturk Dam", 37.48f, 38.32f); Add(3, "Rhodes", 36.2f, 28.0f); Add(3, "Thessaloniki", 40.64f, 22.94f);
            Add(3, "Varna", 43.21f, 27.91f); Add(3, "Odesa", 46.48f, 30.73f); Add(3, "Batumi", 41.65f, 41.64f);
            Add(3, "Mosul", 36.34f, 43.13f); Add(3, "Erbil", 36.19f, 44.01f); Add(3, "Latakia", 35.52f, 35.79f);
            Add(3, "Suez Canal", 30.6f, 32.35f); Add(3, "Dead Sea", 31.5f, 35.5f);
        }

        public void Build(Transform parent)
        {
            FillPlaces();
            _root = new GameObject("PlaceLabels").transform;
            _root.SetParent(parent, false);
            try { _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); }
            catch (Exception) { _font = null; }
            if (_font == null) _font = Font.CreateDynamicFontFromOSFont("Arial", 64);
            for (int i = 0; i < MaxLabels; i++)
            {
                Label l = new Label();
                l.root = new GameObject("Label").transform;
                l.root.SetParent(_root, false);
                // A dark copy slightly behind and below the text keeps it readable over bright ground.
                l.shadow = MakeText(l.root, new Vector3(0.05f, -0.05f, 0.02f), new Color(0f, 0f, 0f, 0.85f), 29);
                l.text = MakeText(l.root, Vector3.zero, Color.white, 30);
                l.root.gameObject.SetActive(false);
                _labels.Add(l);
            }
        }

        TextMesh MakeText(Transform parent, Vector3 pos, Color c, int order)
        {
            GameObject go = new GameObject("Text");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            TextMesh tm = go.AddComponent<TextMesh>();
            tm.font = _font;
            tm.fontSize = 64;
            tm.characterSize = 1f / 5.2f;           // letters about 1 unit high; the label is scaled as a whole
            tm.anchor = TextAnchor.LowerCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = c;
            Renderer r = go.GetComponent<Renderer>();
            if (_font != null) r.sharedMaterial = _font.material;
            r.sortingOrder = order;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return tm;
        }

        // Per label, for the frame being laid out: shown?, position, size, distance, and its box in the view (centre
        // and half size on a plane one unit in front of the camera).
        readonly bool[] _on = new bool[MaxLabels];
        readonly Vector3[] _pos = new Vector3[MaxLabels];
        readonly float[] _size = new float[MaxLabels], _dist = new float[MaxLabels];
        readonly float[] _bx = new float[MaxLabels], _by = new float[MaxLabels], _bw = new float[MaxLabels], _bh = new float[MaxLabels];
        readonly List<int> _order = new List<int>(MaxLabels);
        readonly List<int> _kept = new List<int>(MaxLabels);
        Comparison<int> _nearFirst;

        /// <summary>
        /// Chooses which places to show (twice a second) and places their labels (every frame, the Earth moves).
        /// A label stands on the real ground of its place (a little above it, more from far away) and is positioned
        /// in double precision, so it does not tremble when you are close. Where two names would be written over each
        /// other, only the nearer one is shown.
        /// </summary>
        public void Update(OrbitScene scene, Camera cam, float dt)
        {
            if (_root == null || scene == null || scene.EarthTransform == null || cam == null) return;
            V3d up = scene.GroundDirection;
            double heightKm = scene.HeightKm;
            _selectT += dt;
            if (_selectT >= 0.5f)
            {
                _selectT = 0f;
                Select(up, heightKm);
            }
            Transform ct = cam.transform;
            Vector3 camPos = ct.position;
            Quaternion face = Quaternion.LookRotation(ct.forward, ct.up);
            Quaternion earthRot = scene.EarthTransform.rotation;
            _order.Clear();
            for (int i = 0; i < _labels.Count; i++)
            {
                Label l = _labels[i];
                _on[i] = false;
                if (l.place < 0) continue;
                Place p = _places[l.place];
                Vector3 n = earthRot * p.dir.ToUnity();
                double ground = R + scene.GroundHeightAt(p.dir);
                float dist = (scene.ToWorld(p.dir * ground) - camPos).magnitude;
                // 30 m above the ground when you are close, up to 2 km from orbit (clear of the relief around it).
                Vector3 pos = scene.ToWorld(p.dir * (ground + Mathf.Clamp(dist * 0.004f, 0.03f, 2f)));
                Vector3 to = pos - camPos;
                dist = Mathf.Max(1e-4f, to.magnitude);
                // Hide labels at or beyond the horizon (seen too flat to be useful).
                // From far away the globe is too small for names: they would only pile up on it.
                bool visible = Visible && heightKm < 5000.0 && Vector3.Dot(-to / dist, n) > 0.10f;
                float size = dist * Mathf.Tan(TierSizeDeg[p.tier] * Mathf.Deg2Rad);
                // Not across the telemetry panels (the text stands on its point: about 0.6 letter heights wide per letter).
                if (visible && HudMask.Covers(pos + face * new Vector3(0f, 0.6f * size, 0f), 0.3f * p.name.Length * size, 0.7f * size))
                    visible = false;
                Vector3 c = visible ? ct.InverseTransformPoint(pos) : Vector3.zero;
                if (visible && c.z <= 0.01f) visible = false;                   // behind you
                if (!visible) continue;
                _on[i] = true;
                _pos[i] = pos;
                _size[i] = size;
                _dist[i] = dist;
                _bx[i] = c.x / c.z;
                _by[i] = (c.y + 0.6f * size) / c.z;
                _bw[i] = 0.3f * p.name.Length * size / c.z;
                _bh[i] = 0.6f * size / c.z;
                _order.Add(i);
            }
            // Nearest first; a name whose box touches one that is already kept is left out.
            if (_nearFirst == null) _nearFirst = (a, b) => _dist[a].CompareTo(_dist[b]);
            _order.Sort(_nearFirst);
            _kept.Clear();
            for (int o = 0; o < _order.Count; o++)
            {
                int i = _order[o];
                for (int k = 0; k < _kept.Count; k++)
                {
                    int j = _kept[k];
                    if (Mathf.Abs(_bx[i] - _bx[j]) < _bw[i] + _bw[j] && Mathf.Abs(_by[i] - _by[j]) < _bh[i] + _bh[j])
                    {
                        _on[i] = false;
                        break;
                    }
                }
                if (_on[i]) _kept.Add(i);
            }
            for (int i = 0; i < _labels.Count; i++)
            {
                Label l = _labels[i];
                if (l.place < 0) continue;
                if (l.root.gameObject.activeSelf != _on[i]) l.root.gameObject.SetActive(_on[i]);
                if (!_on[i]) continue;
                l.root.SetPositionAndRotation(_pos[i], face);
                l.root.localScale = new Vector3(_size[i], _size[i], _size[i]);
            }
        }

        /// <summary>
        /// The shown name closest to a line of sight (a direction from the camera), if one is within maxDeg of it:
        /// "the name you are pointing at". Returns the place's number, or -1.
        /// </summary>
        public int Nearest(Vector3 camPos, Vector3 worldDir, float maxDeg)
        {
            int found = -1;
            float best = maxDeg;
            for (int i = 0; i < _labels.Count; i++)
            {
                Label l = _labels[i];
                if (l.place < 0 || !l.root.gameObject.activeSelf) continue;
                // The middle of the text, not the point it stands on.
                Vector3 mid = l.root.position + l.root.up * (0.5f * l.root.localScale.y);
                float ang = Vector3.Angle(worldDir, mid - camPos);
                if (ang >= best) continue;
                best = ang;
                found = l.place;
            }
            return found;
        }

        /// <summary>Lower case without Turkish and other accents, so that "gobekli" finds "Göbekli Tepe".</summary>
        static string Fold(string text)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                switch (c)
                {
                    case '\u00C7': case '\u00E7': c = 'c'; break;
                    case '\u011E': case '\u011F': c = 'g'; break;
                    case '\u0130': case '\u0131': case 'I': c = 'i'; break;
                    case '\u00D6': case '\u00F6': c = 'o'; break;
                    case '\u015E': case '\u015F': c = 's'; break;
                    case '\u00DC': case '\u00FC': c = 'u'; break;
                    default: c = char.ToLowerInvariant(c); break;
                }
                sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Places with a word in their name that starts with the text (names that start with it first), at most max. Fills "into" with their
        /// numbers; NameOf and DirOf give the name and the position of a number.
        /// </summary>
        public void Find(string text, List<int> into, int max)
        {
            into.Clear();
            string[] words = Fold(text ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return;
            // First the places whose own name starts with the first word, then the rest. Every word typed must begin
            // a word of the name or of the place's other search words ("grand canyon horseshoe" finds Horseshoe Bend).
            for (int pass = 0; pass < 2 && into.Count < max; pass++)
                for (int i = 0; i < _places.Count && into.Count < max; i++)
                {
                    string name = Fold(_places[i].name);
                    string all = _places[i].alias == null ? name : name + " " + Fold(_places[i].alias);
                    bool match = true;
                    for (int w = 0; w < words.Length && match; w++) match = WordStart(all, words[w]) >= 0;
                    if (!match) continue;
                    bool first = WordStart(name, words[0]) == 0;
                    if (pass == 0 ? first : !first) into.Add(i);
                }
        }

        /// <summary>
        /// Where q begins a word of text, or -1. Only where a word begins: "monu" finds Monument Valley, not Kastamonu.
        /// </summary>
        static int WordStart(string text, string q)
        {
            int at = text.IndexOf(q, StringComparison.Ordinal);
            while (at > 0 && char.IsLetterOrDigit(text[at - 1])) at = text.IndexOf(q, at + 1, StringComparison.Ordinal);
            return at;
        }

        public string NameOf(int place) { return _places[place].name; }
        public V3d DirOf(int place) { return _places[place].dir; }

        void Select(V3d up, double heightKm)
        {
            // Higher up the view is wider but the tiers thin out: tier 3 only near the station's height.
            float k = (float)Math.Max(1.0, heightKm / 420.0);
            _pick.Clear();
            for (int i = 0; i < _places.Count; i++)
            {
                Place p = _places[i];
                if (p.tier == 3 && k > 1.6f) continue;
                if (p.tier == 2 && k > 4f) continue;
                float range = TierRangeKm[p.tier] * Mathf.Min(k, 3f);
                if (Astro.GroundDistanceKm(up, p.dir) <= range) _pick.Add(i);
            }
            // Too many: keep the ones that are nearest relative to how far their tier is shown, so that the detail
            // right below you is not crowded out by big cities near the horizon.
            if (_pick.Count > MaxLabels)
            {
                _pick.Sort((a, b) =>
                    ((_places[a].pin ? -10.0 : 0.0) + Astro.GroundDistanceKm(up, _places[a].dir) / TierRangeKm[_places[a].tier])
                    .CompareTo((_places[b].pin ? -10.0 : 0.0) + Astro.GroundDistanceKm(up, _places[b].dir) / TierRangeKm[_places[b].tier]));
                _pick.RemoveRange(MaxLabels, _pick.Count - MaxLabels);
            }
            for (int i = 0; i < _labels.Count; i++)
            {
                Label l = _labels[i];
                int place = i < _pick.Count ? _pick[i] : -1;
                if (place == l.place) continue;
                l.place = place;
                if (place < 0)
                {
                    l.root.gameObject.SetActive(false);
                    continue;
                }
                string name = _places[place].name;
                l.text.text = name;
                l.shadow.text = name;
                // Ancient sites: claret red on a white shadow (dark red on a black shadow cannot be read over the ground).
                bool hist = _places[place].hist;
                l.text.color = hist ? new Color(0.62f, 0.04f, 0.16f) : _places[place].tier == 1 ? new Color(1f, 0.95f, 0.70f) : Color.white;
                l.shadow.color = hist ? new Color(1f, 1f, 1f, 0.95f) : new Color(0f, 0f, 0f, 0.85f);
            }
        }
    }
}

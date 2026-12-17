using UnityEngine;

namespace SmileFarm
{
    /// <summary>Height / slope lookups over all terrain tiles (the Smile map is 4x4 tiles).</summary>
    public static class SFTerrain
    {
        static Terrain[] tiles;
        static float age = -999f;

        static void Refresh()
        {
            float now = Time.realtimeSinceStartup;
            if (tiles == null || now - age > 5f || now < age) { tiles = Terrain.activeTerrains; age = now; }
        }

        static Terrain last;   // robots and drones ask about nearby points: the tile that answered last usually answers again

        public static bool Sample(float x, float z, out float y)
        {
            Refresh();
            if (last && Inside(last, x, z)) { y = last.SampleHeight(new Vector3(x, 0f, z)) + last.GetPosition().y; return true; }
            for (int i = 0; i < tiles.Length; i++)
            {
                var t = tiles[i];
                if (!t || !Inside(t, x, z)) continue;
                last = t;
                y = t.SampleHeight(new Vector3(x, 0f, z)) + t.GetPosition().y;
                return true;
            }
            y = 0f;
            return false;
        }

        static bool Inside(Terrain t, float x, float z)
        {
            var d = t.terrainData; if (!d) return false;
            var p = t.GetPosition();
            var s = d.size;
            return x >= p.x && x <= p.x + s.x && z >= p.z && z <= p.z + s.z;
        }

        public static float Height(float x, float z, float fallback)
        {
            return Sample(x, z, out float y) ? y : fallback;
        }

        public static float SlopeDeg(float x, float z)
        {
            if (!Sample(x, z, out float h)) return 0f;
            float hx = Height(x + 1f, z, h) - Height(x - 1f, z, h);
            float hz = Height(x, z + 1f, h) - Height(x, z - 1f, h);
            return Mathf.Atan(Mathf.Sqrt(hx * hx + hz * hz) * 0.5f) * Mathf.Rad2Deg;
        }

        public static Vector3 Normal(float x, float z)
        {
            float h = Height(x, z, 0f);
            float hx = Height(x + 1f, z, h) - Height(x - 1f, z, h);
            float hz = Height(x, z + 1f, h) - Height(x, z - 1f, h);
            return new Vector3(-hx, 2f, -hz).normalized;
        }
    }
}

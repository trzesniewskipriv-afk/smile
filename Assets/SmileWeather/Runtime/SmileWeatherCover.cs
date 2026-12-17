using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace SmileWeather
{
    /// <summary>
    /// Knows where rain can fall. Keeps a small top-down map around the camera (64 x 64 cells of 1.5 m) that
    /// stores the height of the highest roof, rock or ground in each cell. Rain below that height is hidden and
    /// ground below it stays dry, so cabins, the lab and caves stay dry inside.
    ///
    /// Cost: 64 raycasts per frame on worker threads, and only while it rains or the ground is still wet.
    /// Trees do not count as cover (rain falls through a forest).
    /// </summary>
    internal sealed class SmileWeatherCover : IDisposable
    {
        public const int Cells = 64;
        public const float CellSize = 1.5f;
        private const int Mask = Cells - 1;
        private const int RaysPerFrame = 64;
        private const float NoCover = -10000f;

        private static readonly int CoverId = Shader.PropertyToID("_SmileWeatherCover");
        private static readonly int CoverParamsId = Shader.PropertyToID("_SmileWeatherCoverParams");

        private readonly SmileWeatherSettings _settings;
        private readonly Texture2D _texture;
        private readonly Dictionary<Collider, Terrain> _terrains = new Dictionary<Collider, Terrain>();
        private readonly bool[] _valid = new bool[Cells * Cells];
        private readonly int[] _cellX = new int[Cells * Cells];
        private readonly int[] _cellZ = new int[Cells * Cells];
        private readonly int[] _order = new int[Cells * Cells];             // offsets from the centre, nearest first (dx | dz << 16)
        private readonly int[] _pendingTexel = new int[RaysPerFrame];
        private readonly int[] _pendingX = new int[RaysPerFrame];
        private readonly int[] _pendingZ = new int[RaysPerFrame];

        private NativeArray<float> _heights;
        private NativeArray<RaycastCommand> _commands;
        private NativeArray<RaycastHit> _hits;
        private JobHandle _job;
        private int _pendingCount;
        private int _invalidCount;
        private int _refreshCursor;
        private int _centreX = int.MinValue;
        private int _centreZ = int.MinValue;
        private float _worldTop;
        private bool _active;
        private bool _dirty;

        public SmileWeatherCover(SmileWeatherSettings settings)
        {
            _settings = settings;
            _heights = new NativeArray<float>(Cells * Cells, Allocator.Persistent);
            _commands = new NativeArray<RaycastCommand>(RaysPerFrame, Allocator.Persistent);
            _hits = new NativeArray<RaycastHit>(RaysPerFrame, Allocator.Persistent);

            _texture = new Texture2D(Cells, Cells, TextureFormat.RFloat, false, true)
            {
                name = "SmileWeatherCover",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Point,
                hideFlags = HideFlags.HideAndDontSave,
            };

            // Nearest cells first, so the place where the player stands is known first.
            int n = 0;
            for (int z = -Cells / 2; z < Cells / 2; z++)
                for (int x = -Cells / 2; x < Cells / 2; x++)
                    _order[n++] = (x & 0xFFFF) | ((z & 0xFFFF) << 16);
            Array.Sort(_order, (a, b) => DistanceKey(a).CompareTo(DistanceKey(b)));

            Terrain[] terrains = Terrain.activeTerrains;
            for (int i = 0; i < terrains.Length; i++)
            {
                if (terrains[i].terrainData == null) continue;
                _worldTop = Mathf.Max(_worldTop, terrains[i].transform.position.y + terrains[i].terrainData.size.y);
            }

            Forget();
            Upload();
            Shader.SetGlobalTexture(CoverId, _texture);
            Shader.SetGlobalVector(CoverParamsId, new Vector4(1f / (Cells * CellSize), Cells * CellSize * 0.5f, 0f, 0f));
        }

        private static int DistanceKey(int packed)
        {
            int x = (short)(packed & 0xFFFF);
            int z = (short)(packed >> 16);
            return x * x + z * z;
        }

        /// <summary>Call once per frame. active = it rains or the ground is wet.</summary>
        public void Tick(bool active, Vector3 cameraPosition)
        {
            if (!active)
            {
                if (!_active) return;
                _active = false;
                _job.Complete();
                _pendingCount = 0;
                Forget();
                Upload();
                Shader.SetGlobalVector(CoverParamsId, new Vector4(1f / (Cells * CellSize), Cells * CellSize * 0.5f, 0f, 0f));
                return;
            }
            if (!_active)
            {
                _active = true;
                Shader.SetGlobalVector(CoverParamsId, new Vector4(1f / (Cells * CellSize), Cells * CellSize * 0.5f, 1f, 0f));
            }

            // 1. Take in the rays sent last frame.
            _job.Complete();
            for (int i = 0; i < _pendingCount; i++)
            {
                int texel = _pendingTexel[i];
                if (_cellX[texel] != _pendingX[i] || _cellZ[texel] != _pendingZ[i]) continue;   // the map moved on
                float height = HeightOf(_hits[i]);
                if (!_valid[texel])
                {
                    _valid[texel] = true;
                    _invalidCount--;
                }
                if (_heights[texel] != height)
                {
                    _heights[texel] = height;
                    _dirty = true;
                }
            }
            _pendingCount = 0;

            // 2. Follow the camera. Cells that scrolled in are unknown until their ray comes back.
            int centreX = Mathf.FloorToInt(cameraPosition.x / CellSize);
            int centreZ = Mathf.FloorToInt(cameraPosition.z / CellSize);
            if (centreX != _centreX || centreZ != _centreZ)
            {
                _centreX = centreX;
                _centreZ = centreZ;
                int minX = centreX - Cells / 2;
                int minZ = centreZ - Cells / 2;
                for (int tz = 0; tz < Cells; tz++)
                {
                    int wz = minZ + ((tz - minZ) & Mask);
                    for (int tx = 0; tx < Cells; tx++)
                    {
                        int wx = minX + ((tx - minX) & Mask);
                        int texel = tz * Cells + tx;
                        if (_cellX[texel] == wx && _cellZ[texel] == wz) continue;
                        _cellX[texel] = wx;
                        _cellZ[texel] = wz;
                        if (_valid[texel])
                        {
                            _valid[texel] = false;
                            _invalidCount++;
                        }
                        if (_heights[texel] != NoCover)
                        {
                            _heights[texel] = NoCover;
                            _dirty = true;
                        }
                    }
                }
            }

            if (_dirty) Upload();

            // 3. Send the next rays: unknown cells first (nearest first), otherwise a slow refresh of everything.
            float top = Mathf.Max(cameraPosition.y + 300f, _worldTop + 10f);
            float length = top - cameraPosition.y + 300f;
            var query = new QueryParameters(_settings.CoverLayers, false, QueryTriggerInteraction.Ignore, false);
            int count = 0;
            if (_invalidCount > 0)
            {
                for (int i = 0; i < _order.Length && count < RaysPerFrame; i++)
                {
                    int texel = TexelAt(_order[i], out int wx, out int wz);
                    if (_valid[texel]) continue;
                    Queue(count++, texel, wx, wz, top, length, query);
                }
            }
            while (count < RaysPerFrame)
            {
                int texel = TexelAt(_order[_refreshCursor], out int wx, out int wz);
                _refreshCursor = (_refreshCursor + 1) % _order.Length;
                Queue(count++, texel, wx, wz, top, length, query);
            }
            _pendingCount = count;
            _job = RaycastCommand.ScheduleBatch(_commands, _hits, 16, 1);
        }

        /// <summary>0..1: how much of the spot around this position has something overhead.</summary>
        public float ShelterAt(Vector3 position)
        {
            if (!_active) return 0f;
            int cx = Mathf.FloorToInt(position.x / CellSize);
            int cz = Mathf.FloorToInt(position.z / CellSize);
            int covered = 0;
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int texel = (((cz + dz) & Mask) * Cells) + ((cx + dx) & Mask);
                    if (_valid[texel] && _heights[texel] > position.y + 0.3f) covered++;
                }
            return covered / 9f;
        }

        public void Dispose()
        {
            _job.Complete();
            if (_heights.IsCreated) _heights.Dispose();
            if (_commands.IsCreated) _commands.Dispose();
            if (_hits.IsCreated) _hits.Dispose();
            Shader.SetGlobalVector(CoverParamsId, Vector4.zero);
            if (_texture != null) UnityEngine.Object.Destroy(_texture);
        }

        private int TexelAt(int packedOffset, out int worldX, out int worldZ)
        {
            worldX = _centreX + (short)(packedOffset & 0xFFFF);
            worldZ = _centreZ + (short)(packedOffset >> 16);
            return ((worldZ & Mask) * Cells) + (worldX & Mask);
        }

        private void Queue(int slot, int texel, int worldX, int worldZ, float top, float length, QueryParameters query)
        {
            _pendingTexel[slot] = texel;
            _pendingX[slot] = worldX;
            _pendingZ[slot] = worldZ;
            var origin = new Vector3((worldX + 0.5f) * CellSize, top, (worldZ + 0.5f) * CellSize);
            _commands[slot] = new RaycastCommand(origin, Vector3.down, query, length);
        }

        // Height of what the ray met first, coming from above.
        private float HeightOf(in RaycastHit hit)
        {
            Collider collider = hit.collider;
            if (collider == null) return NoCover;
            // People, robots and vehicles are not roofs.
            if (collider is CharacterController || collider.attachedRigidbody != null) return NoCover;
            // A terrain collider also answers for its trees: use the ground height, so trees let the rain through.
            if (collider is TerrainCollider)
            {
                if (!_terrains.TryGetValue(collider, out Terrain terrain))
                {
                    terrain = collider.GetComponent<Terrain>();
                    _terrains[collider] = terrain;
                }
                if (terrain != null) return terrain.SampleHeight(hit.point) + terrain.transform.position.y;
            }
            return hit.point.y;
        }

        private void Forget()
        {
            for (int i = 0; i < _valid.Length; i++)
            {
                _valid[i] = false;
                _heights[i] = NoCover;
                _cellX[i] = int.MinValue;
                _cellZ[i] = int.MinValue;
            }
            _invalidCount = _valid.Length;
            _centreX = int.MinValue;
            _centreZ = int.MinValue;
        }

        private void Upload()
        {
            _texture.SetPixelData(_heights, 0);
            _texture.Apply(false, false);
            _dirty = false;
        }
    }
}

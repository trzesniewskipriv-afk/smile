using UnityEngine;

namespace SmileMap
{
    /// <summary>
    /// Remembers the mesh an object had before an editor tool (e.g. the river cave builder) swapped in a carved copy,
    /// so the tool can rebuild from the untouched original instead of carving holes into holes.
    /// </summary>
    public class SmileMeshOriginal : MonoBehaviour
    {
        [SerializeField] private Mesh _original;
        public Mesh Original { get => _original; set => _original = value; }
    }
}

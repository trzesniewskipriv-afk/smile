using UnityEngine;

namespace SmileMap
{
    /// <summary>Scrolls the river material along the ribbon UV (v = downstream) so the water flows.</summary>
    [ExecuteAlways]
    public class RiverFlow : MonoBehaviour
    {
        public float speed = 0.35f;
        static readonly int BaseMapST = Shader.PropertyToID("_BaseColorMap_ST");
        MaterialPropertyBlock _mpb;
        Renderer _r;

        void OnEnable() { _r = GetComponent<Renderer>(); _mpb = new MaterialPropertyBlock(); }

        void Update()
        {
            if (_r == null || _r.sharedMaterial == null) return;
            var st = _r.sharedMaterial.GetVector(BaseMapST);
            float t = Application.isPlaying ? Time.time : (float)(System.DateTime.Now.TimeOfDay.TotalSeconds % 1000.0);
            st.w = -(t * speed) % 1f;
            _r.GetPropertyBlock(_mpb);
            _mpb.SetVector(BaseMapST, st);
            _r.SetPropertyBlock(_mpb);
        }
    }
}

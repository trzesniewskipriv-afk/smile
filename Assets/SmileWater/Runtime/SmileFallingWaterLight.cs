using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SmileWater
{
    /// <summary>
    /// Tells the falling-water shader (Smile/Water/FallingWater) where the sun is and how bright it is,
    /// so glints, backlit glow and the lit side of the white water follow the day cycle.
    /// Sits on SmileMap/Waterfalls; works in the editor too. The sun is RenderSettings.sun, or else the
    /// brightest directional light (the moon takes over when the sun is switched off at night).
    /// </summary>
    [ExecuteAlways, DisallowMultipleComponent]
    public sealed class SmileFallingWaterLight : MonoBehaviour
    {
        static readonly int SunDirectionId = Shader.PropertyToID("_SmileSunDirection");
        static readonly int SunColorId = Shader.PropertyToID("_SmileSunColor");

        Light _sun;
        float _nextSearch;

        void OnEnable() => RenderPipelineManager.beginContextRendering += OnBeginRendering;

        void OnDisable()
        {
            RenderPipelineManager.beginContextRendering -= OnBeginRendering;
            Shader.SetGlobalVector(SunDirectionId, Vector4.zero);
        }

        void OnBeginRendering(ScriptableRenderContext context, List<Camera> cameras) => Push();

        void Push()
        {
            float now = Time.realtimeSinceStartup;
            if (_sun == null || !_sun.isActiveAndEnabled || now > _nextSearch)
            {
                _sun = FindSun();
                _nextSearch = now + 5f;
            }
            if (_sun == null)
            {
                Shader.SetGlobalVector(SunDirectionId, Vector4.zero);
                return;
            }
            Vector3 toSun = -_sun.transform.forward;
            Color c = _sun.color.linear * _sun.intensity;
            if (_sun.useColorTemperature) c *= Mathf.CorrelatedColorTemperatureToRGB(_sun.colorTemperature);
            Shader.SetGlobalVector(SunDirectionId, new Vector4(toSun.x, toSun.y, toSun.z, 1f));
            Shader.SetGlobalVector(SunColorId, new Vector4(c.r, c.g, c.b, 0f));
        }

        static Light FindSun()
        {
            if (RenderSettings.sun != null && RenderSettings.sun.isActiveAndEnabled) return RenderSettings.sun;
            Light best = null;
            float brightest = 0f;
            foreach (var light in FindObjectsByType<Light>(FindObjectsInactive.Exclude))
            {
                if (light.type != LightType.Directional || light.intensity <= brightest) continue;
                best = light;
                brightest = light.intensity;
            }
            return best;
        }
    }
}

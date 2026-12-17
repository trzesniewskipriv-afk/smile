using UnityEngine;

namespace SmileWind
{
    /// <summary>
    /// Keeps the wind clock and the gust position, and hands the wind to the shaders as five global vectors
    /// (see Assets/SmileWind/Shaders/SmileWind.hlsl). No per-tree work happens on the CPU.
    /// </summary>
    public sealed class SmileWindSimulation
    {
        public const string SettingsResource = "SmileWindSettings";

        // Every sway frequency in SmileWind.hlsl is a multiple of 0.05 rad/s, so wrapping the clock here
        // (2*pi / 0.05 seconds) is invisible and keeps the shader maths precise however long the game runs.
        private const float ClockWrap = 125.663706f;
        // The gust pattern repeats every 10 wavelengths along the wind, so the travelled distance can wrap there.
        private const float GustWrapWavelengths = 10f;

        private static readonly int DirectionId = Shader.PropertyToID("_SmileWindDirection");
        private static readonly int GustId = Shader.PropertyToID("_SmileWindGust");
        private static readonly int ClockId = Shader.PropertyToID("_SmileWindClock");
        private static readonly int AmplitudeId = Shader.PropertyToID("_SmileWindAmplitude");
        private static readonly int FadeCentreId = Shader.PropertyToID("_SmileWindFadeCentre");

        private float _clock;
        private float _travelled;

        /// <summary>Moves the wind forward by deltaTime seconds and updates the shader values.</summary>
        public void Advance(SmileWindSettings settings, float deltaTime)
        {
            if (settings == null) return;
            deltaTime = Mathf.Clamp(deltaTime, 0f, 0.1f);

            float strength = Mathf.Max(0f, settings.Strength);
            // Stronger wind also sways a bit faster.
            float clockRate = settings.Tempo * (0.6f + 0.8f * Mathf.Min(strength, 1.5f));
            _clock = Mathf.Repeat(_clock + deltaTime * clockRate, ClockWrap);

            float wavelength = Mathf.Max(10f, settings.GustWavelength);
            _travelled = Mathf.Repeat(_travelled + deltaTime * settings.GustSpeed, wavelength * GustWrapWavelengths);

            float heading = settings.HeadingDegrees * Mathf.Deg2Rad;
            Shader.SetGlobalVector(DirectionId, new Vector4(Mathf.Sin(heading), 0f, Mathf.Cos(heading), strength));
            Shader.SetGlobalVector(GustId, new Vector4(_travelled, settings.GustSpeed, 2f * Mathf.PI / wavelength, settings.GustAmount));
            Shader.SetGlobalVector(ClockId, new Vector4(_clock, clockRate, settings.FadeStart, 1f / Mathf.Max(1f, settings.FadeLength)));
            Shader.SetGlobalVector(AmplitudeId, new Vector4(settings.TrunkSway, settings.BranchSway, settings.LeafFlutter, settings.WindOn ? 1f : 0f));
        }

        /// <summary>The wind fades out with distance from this point; call it with the position of the camera being drawn.</summary>
        public static void SetFadeCentre(Vector3 worldPosition)
        {
            Shader.SetGlobalVector(FadeCentreId, worldPosition);
        }

        /// <summary>True for the cameras the player actually looks through (not reflection probes or previews).</summary>
        public static bool IsViewCamera(Camera camera)
        {
            return camera != null && (camera.cameraType == CameraType.Game || camera.cameraType == CameraType.SceneView);
        }
    }
}

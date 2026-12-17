using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace SmileWeather
{
    /// <summary>
    /// Draws the weather that sits on top of the finished picture, just before post processing (so bloom and
    /// TAA still see it): the lightning flash, the bolt and the rain. At most three draw calls, and none at all
    /// in dry weather. Only the player's camera gets it.
    /// </summary>
    internal sealed class SmileWeatherOverlayPass : CustomPass
    {
        private readonly SmileWeatherRunner _runner;
        private Material _material;
        private int _rainPass;
        private int _flashPass;
        private int _boltPass;
        private bool _registered;

        public SmileWeatherOverlayPass(SmileWeatherRunner runner)
        {
            _runner = runner;
            name = "Smile Weather Overlay";
        }

        public void Register()
        {
            if (_registered) return;
            CustomPassVolume.RegisterGlobalCustomPass(CustomPassInjectionPoint.BeforePostProcess, this);
            _registered = true;
        }

        public void Unregister()
        {
            if (!_registered) return;
            CustomPassVolume.UnregisterGlobalCustomPass(this);
            _registered = false;
        }

        protected override void Execute(CustomPassContext ctx)
        {
            SmileWeatherRunner runner = _runner;
            if (runner == null || ctx.hdCamera.camera != runner.Camera || runner.CameraUnderwater) return;

            SmileWeatherRain rain = runner.Rain;
            SmileWeatherLightning lightning = runner.Lightning;
            if (rain == null || lightning == null) return;
            Material material = rain.Material;
            if (material == null) return;

            bool drawRain = rain.Visible;
            bool drawFlash = lightning.Flash > 0.002f;
            bool drawBolt = lightning.BoltVisible;
            if (!drawRain && !drawFlash && !drawBolt) return;

            if (material != _material)
            {
                _material = material;
                _rainPass = material.FindPass("Rain");
                _flashPass = material.FindPass("Flash");
                _boltPass = material.FindPass("Bolt");
            }

            CoreUtils.SetRenderTarget(ctx.cmd, ctx.cameraColorBuffer, ctx.cameraDepthBuffer, ClearFlag.None);
            if (drawFlash && _flashPass >= 0) CoreUtils.DrawFullScreen(ctx.cmd, material, ctx.propertyBlock, _flashPass);
            if (drawBolt && _boltPass >= 0) ctx.cmd.DrawMesh(lightning.BoltMesh, Matrix4x4.identity, material, 0, _boltPass);
            if (drawRain && _rainPass >= 0) ctx.cmd.DrawMesh(rain.Mesh, Matrix4x4.identity, material, 0, _rainPass);
        }
    }

    /// <summary>
    /// The wet look. One fullscreen draw right after the solid world is lit and before sky and fog: it darkens
    /// what the rain reached, adds the shine of the sky, puddles on flat ground and rain rings in them. Skipped
    /// completely while everything is dry.
    /// </summary>
    internal sealed class SmileWeatherWetPass : CustomPass
    {
        private static readonly int WetParamsId = Shader.PropertyToID("_SmileWetParams");

        private readonly SmileWeatherRunner _runner;
        private bool _registered;

        public SmileWeatherWetPass(SmileWeatherRunner runner)
        {
            _runner = runner;
            name = "Smile Weather Wet";
        }

        public void Register()
        {
            if (_registered) return;
            CustomPassVolume.RegisterGlobalCustomPass(CustomPassInjectionPoint.AfterOpaqueColor, this);
            _registered = true;
        }

        public void Unregister()
        {
            if (!_registered) return;
            CustomPassVolume.UnregisterGlobalCustomPass(this);
            _registered = false;
        }

        protected override void Execute(CustomPassContext ctx)
        {
            SmileWeatherRunner runner = _runner;
            if (runner == null || ctx.hdCamera.camera != runner.Camera || runner.CameraUnderwater) return;
            SmileWeatherSettings settings = runner.Settings;
            Material material = settings.WetMaterial;
            if (material == null || runner.State.Wetness < 0.01f) return;

            ctx.propertyBlock.SetVector(WetParamsId, new Vector4(settings.WetDarkening, settings.WetShine, settings.Puddles, Time.time));
            CoreUtils.SetRenderTarget(ctx.cmd, ctx.cameraColorBuffer, ctx.cameraDepthBuffer, ClearFlag.None);
            CoreUtils.DrawFullScreen(ctx.cmd, material, ctx.propertyBlock, 0);
        }
    }
}

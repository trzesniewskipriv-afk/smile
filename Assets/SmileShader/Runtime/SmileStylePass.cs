using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace SmileShader
{
    // Full-screen style pass (see Shaders/SmileStyleScreen.shader). Added to a global CustomPassVolume by SmileStyleRunner.
    [System.Serializable]
    public class SmileStylePass : CustomPass
    {
        private static readonly int SourceId = Shader.PropertyToID("_SmileStyleSource");

        private Material _material;

        public void SetShader(Shader shader)
        {
            if (_material != null)
                CoreUtils.Destroy(_material);
            _material = shader != null ? CoreUtils.CreateEngineMaterial(shader) : null;
        }

        protected override void Execute(CustomPassContext ctx)
        {
            if (_material == null)
                return;

            // A pass cannot read the buffer it writes to, so the picture is copied first.
            CustomPassUtils.Copy(ctx, ctx.cameraColorBuffer, ctx.customColorBuffer.Value);
            ctx.cmd.SetGlobalTexture(SourceId, ctx.customColorBuffer.Value);
            CoreUtils.DrawFullScreen(ctx.cmd, _material, ctx.cameraColorBuffer);
        }

        protected override void Cleanup()
        {
            SetShader(null);
        }
    }
}

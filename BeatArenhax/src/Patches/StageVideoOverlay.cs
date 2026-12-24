using System;
using UnityEngine;

namespace BeatArenhax
{
    // Center-panel video overlay and its optional dimming pass.
    internal static partial class StageVideoPatches
    {
        private static RenderTexture _dimmedVideo;
        private static Material _dimOverlay;
        private static GameObject _centerObject;
        private static Mesh _centerMesh;
        private static Material _centerMaterial;

        private static void EnsureCenterOverlay(Bvr.StageHelper helper)
        {
            if (_centerObject != null) return;
            Transform backdrop = helper.transform.Find("pCylinder65");
            if (backdrop == null) throw new InvalidOperationException("Center video backdrop pCylinder65 was not found.");
            // The authored pCylinder65 mesh is not CPU-readable. Its center and side
            // panels share Outside's material; Inside is a different stage display.
            // Match the four center-panel corners/UVs from the original stage asset.
            _centerMesh = new Mesh
            {
                name = "BeatArenhax center video",
                vertices = new Vector3[]
                {
                    new(-6.8609943f, -11.752952f, 23.271477f),
                    new(-6.8609943f, 2.0071523f, 23.271477f),
                    new(6.863912f, 2.0071523f, 23.271477f),
                    new(6.863912f, -11.752952f, 23.271477f),
                },
                uv = new Vector2[] { new(0, 0), new(0, 1), new(1, 1), new(1, 0) },
                triangles = new int[] { 0, 1, 2, 0, 2, 3 },
            };
            _centerMesh.RecalculateBounds();
            _centerMaterial = new Material(_videoShader);
            ConfigureVideoMaterial(_centerMaterial, VideoBackgroundQueue + 1);
            _centerObject = new GameObject("BeatArenhax_CenterVideo")
            {
                layer = backdrop.gameObject.layer
            };
            _centerObject.transform.SetParent(backdrop, false);
            _centerObject.AddComponent<MeshFilter>().sharedMesh = _centerMesh;
            MeshRenderer renderer = _centerObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = _centerMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        private static Texture DimCenterVideo(Texture source)
        {
            if (_dimOverlay == null)
            {
                Shader shader = Shader.Find("UI/Default");
                if (shader == null) throw new InvalidOperationException("Center video dimming requires UI/Default.");
                _dimOverlay = new Material(shader);
                _dimOverlay.SetColor("_Color", new Color(0, 0, 0, Plugin.Settings.CenterVideoDim));
            }
            if (_dimmedVideo == null || _dimmedVideo.width != source.width || _dimmedVideo.height != source.height)
            {
                ReleaseDimmedVideo();
                _dimmedVideo = new RenderTexture(source.width, source.height, 0, RenderTextureFormat.ARGB32);
                if (!_dimmedVideo.Create()) throw new InvalidOperationException("Could not allocate the center video render texture.");
                Plugin.L.LogInfo($"DTX center video dim: {Plugin.Settings.CenterVideoDim:0.###}, {source.width}x{source.height}; outside monitors unchanged");
            }
            RenderTexture previous = RenderTexture.active;
            try
            {
                Graphics.Blit(source, _dimmedVideo);
                RenderTexture.active = _dimmedVideo;
                if (!_dimOverlay.SetPass(0)) throw new InvalidOperationException("Could not activate the center video dimming shader.");
                GL.PushMatrix();
                try
                {
                    GL.LoadOrtho();
                    GL.Begin(GL.QUADS);
                    GL.Color(Color.white);
                    GL.TexCoord2(0, 0); GL.Vertex3(0, 0, 0);
                    GL.TexCoord2(0, 1); GL.Vertex3(0, 1, 0);
                    GL.TexCoord2(1, 1); GL.Vertex3(1, 1, 0);
                    GL.TexCoord2(1, 0); GL.Vertex3(1, 0, 0);
                    GL.End();
                }
                finally { GL.PopMatrix(); }
            }
            finally { RenderTexture.active = previous; }
            return _dimmedVideo;
        }

        private static void ReleaseDimmedVideo()
        {
            if (_dimmedVideo == null) return;
            _dimmedVideo.Release();
            UnityEngine.Object.Destroy(_dimmedVideo);
            _dimmedVideo = null;
        }

        private static void DestroyCenterOverlay()
        {
            if (_centerObject != null)
            {
                _centerObject.SetActive(false);
                UnityEngine.Object.Destroy(_centerObject);
            }
            if (_centerMaterial != null) UnityEngine.Object.Destroy(_centerMaterial);
            if (_centerMesh != null) UnityEngine.Object.Destroy(_centerMesh);
            _centerObject = null;
            _centerMaterial = null;
            _centerMesh = null;
        }
    }
}

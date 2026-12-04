using System;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace PoseSnake.Boot
{
    /// <summary>The Android SDK stamps its reusable RenderTexture on Unity Update, not on native
    /// delivery. Verify that actual pixels have arrived and are advancing, not just its stamp.</summary>
    internal sealed class ReadyCameraPixels : IDisposable
    {
        private const int Side = 16;
        private const double ProbeInterval = 0.075;
        private const double FallbackInterval = 0.12;
        private const double AliveWindow = 0.30;
        private readonly Color32[] _previous = new Color32[Side * Side];
        private bool _hasPrevious;
        private bool _pending;
        private bool _preferSync;
        private int _generation;
        private Texture _texture;
        private Texture2D _cpuProbe;
        private double _nextAt;
        private double _motionAt = double.NegativeInfinity;
        internal long Revision { get; private set; }

        public void Reset()
        {
            _generation++;
            _texture = null;
            _hasPrevious = false;
            _motionAt = double.NegativeInfinity;
            _nextAt = 0;
        }

        public bool Poll(Texture texture, double now, bool newStamp)
        {
            if (_texture != texture)
            {
                Reset();
                _texture = texture;
            }

            // Decoded Texture2D providers publish a stamp only on successful image decode.
            // Read a small grid without copying the full image, and still reject an empty image.
            Texture2D cpu = texture as Texture2D;
            if (cpu != null && cpu.isReadable)
            {
                if (newStamp)
                {
                    bool lit = false;
                    for (int y = 1; y <= 4 && !lit; y++)
                        for (int x = 1; x <= 4 && !lit; x++)
                        {
                            Color c = cpu.GetPixel(texture.width * x / 5, texture.height * y / 5);
                            lit = c.r > 0.025f || c.g > 0.025f || c.b > 0.025f;
                        }
                    _motionAt = lit ? now : double.NegativeInfinity;
                    if (lit) Revision++;
                }
                return now - _motionAt <= AliveWindow;
            }

            bool async = !_preferSync && SystemInfo.supportsAsyncGPUReadback;
            if (newStamp && !_pending && now >= _nextAt)
            {
                _nextAt = now + (async ? ProbeInterval : FallbackInterval);
                int generation = _generation;
                bool requireChange = texture is RenderTexture;
                RenderTexture small = null;
                RenderTexture previous = RenderTexture.active;
                bool retained = false;
                try
                {
                    small = RenderTexture.GetTemporary(Side, Side, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                    Graphics.Blit(texture, small);
                    if (async)
                    {
                        _pending = true;
                        AsyncGPUReadback.Request(small, 0, TextureFormat.RGBA32, request =>
                        {
                            try
                            {
                                if (generation != _generation) return;
                                if (request.hasError) { NoteProbeError(async); return; }
                                Observe(request.GetData<Color32>(), now, requireChange);
                            }
                            finally
                            {
                                RenderTexture.ReleaseTemporary(small);
                                _pending = false;
                            }
                        });
                        retained = true;
                    }
                    else
                    {
                        // Older GL implementations may not expose asynchronous readback. Only pull
                        // 16x16 at <9 Hz and reuse the tiny CPU texture; this is never a full image read.
                        if (_cpuProbe == null)
                            _cpuProbe = new Texture2D(Side, Side, TextureFormat.RGBA32, false, true);
                        RenderTexture.active = small;
                        _cpuProbe.ReadPixels(new Rect(0, 0, Side, Side), 0, 0, false);
                        Observe(_cpuProbe.GetRawTextureData<Color32>(), now, requireChange);
                    }
                }
                catch (Exception) { NoteProbeError(async); _pending = false; }
                finally
                {
                    RenderTexture.active = previous;
                    if (!retained && small != null) RenderTexture.ReleaseTemporary(small);
                }
            }
            return now - _motionAt <= AliveWindow;
        }

        private void NoteProbeError(bool async)
        {
            _motionAt = double.NegativeInfinity;
            _preferSync |= async;
        }

        private void Observe(NativeArray<Color32> pixels, double now, bool requireChange)
        {
            if (pixels.Length < _previous.Length) { _motionAt = double.NegativeInfinity; return; }
            int lit = 0, changed = 0;
            for (int i = 0; i < _previous.Length; i++)
            {
                Color32 c = pixels[i], p = _previous[i];
                if (c.r > 6 || c.g > 6 || c.b > 6) lit++;
                if (c.r != p.r || c.g != p.g || c.b != p.b) changed++;
                _previous[i] = c;
            }
            if (lit < 4) _motionAt = double.NegativeInfinity;
            else if (!requireChange || (_hasPrevious && changed >= 2))
            {
                _motionAt = now;
                Revision++;
            }
            _hasPrevious = lit >= 4;
        }

        public void Dispose()
        {
            Reset(); // Pending requests release their own temporary texture.
            if (_cpuProbe != null) UnityEngine.Object.Destroy(_cpuProbe);
        }
    }
}

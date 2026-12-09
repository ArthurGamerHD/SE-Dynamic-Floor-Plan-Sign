using System;
using Acrux.Rendering;
using Acrux.ScreenSpace;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.Utils;
using VRageMath;

namespace DynamicFloorPlanSign.Client.Editor.Preview
{
    /// <summary>
    /// The texture the preview paints into on Acrux's workers (Minimap's AsyncMapTexture): the last good frame stays
    /// up while the next one paints, up to two in flight.
    /// </summary>
    internal sealed class PreviewTexture : IDisposable
    {
        const int MAXIMUM_PENDING = 2;
        readonly IMyGeneratedTexture _texture;
        byte[] _spare;
        int _pending;
        bool _disposed;
        Action<byte[]> _capture;
        static bool _failureLogged;

        public PreviewTexture(string name, Vector2I requestedSize)
        {
            Vector2I size = DynamicMapTexture.FitToRenderer(requestedSize);
            IMyGeneratedTextures textures = MyAPIGateway.GeneratedTextures;
            if (size.X > 0 && size.Y > 0 && textures != null && textures.IsSupported)
                _texture = textures.Create(name, size, MyGeneratedTextureFormat.Srgb);
        }

        public bool IsAvailable
        {
            get { return !_disposed && _texture != null && _texture.IsValid; }
        }

        public IMyGeneratedTexture Texture
        {
            get { return IsAvailable ? _texture : null; }
        }

        public Vector2I Size
        {
            get { return IsAvailable ? _texture.Size : Vector2I.Zero; }
        }

        /// <summary>No frame is being painted: the next one finished is the next one requested.</summary>
        public bool IsIdle
        {
            get { return _pending == 0; }
        }

        /// <summary>Raised on the game thread when a new frame is on the texture.</summary>
        public Action Published { get; set; }

        /// <summary>
        /// Starts painting a frame with <paramref name="start"/> (a renderer's RequestRender with the borrowed canvas).
        /// False when nothing started: the caller asks again on a later tick.
        /// </summary>
        public bool Request(Func<PixelCanvas, Action<Exception>, bool> start)
        {
            if (start == null || !IsAvailable || _pending >= MAXIMUM_PENDING)
                return false;
            byte[] pixels = _spare ?? _texture.BeginUpdate();
            _spare = null;
            if (pixels == null)
                return false;
            Vector2I size = _texture.Size;
            _pending++;
            try
            {
                bool accepted = start(new PixelCanvas(pixels, size.X, size.Y), error => Complete(pixels, error));
                if (!accepted)
                {
                    _pending--;
                    _spare = pixels;
                }
                return accepted;
            }
            catch
            {
                _pending--;
                _spare = pixels;
                throw;
            }
        }

        /// <summary>
        /// Like <see cref="Request"/>, and hands the finished frame's pixels (RGBA, premultiplied) to
        /// <paramref name="captured"/> on the game thread: a frame to keep and paint over. It is never shown, so the
        /// texture keeps the last frame until the one painted over it is ready.
        /// </summary>
        public bool RequestCapture(Func<PixelCanvas, Action<Exception>, bool> start, Action<byte[]> captured)
        {
            _capture = captured;
            if (Request(start))
                return true;
            _capture = null;
            return false;
        }

        /// <summary>
        /// Paints a frame with <paramref name="paint"/> on a background thread (the buffer is RGBA, premultiplied, the
        /// texture's size) and shows it when done. False when no buffer is free: the caller asks again later.
        /// </summary>
        public bool Paint(Action<byte[], int, int> paint)
        {
            if (paint == null || !IsAvailable || _pending >= MAXIMUM_PENDING)
                return false;
            byte[] pixels = _spare ?? _texture.BeginUpdate();
            _spare = null;
            if (pixels == null)
                return false;
            Vector2I size = _texture.Size;
            _pending++;
            Exception failure = null;
            MyAPIGateway.Parallel.StartBackground(() =>
            {
                try
                {
                    paint(pixels, size.X, size.Y);
                }
                catch (Exception e)
                {
                    failure = e;
                }
            }, () => Complete(pixels, failure));
            return true;
        }

        void Complete(byte[] pixels, Exception error)
        {
            Action<byte[]> capture = _capture;
            _capture = null;
            if (capture != null && error == null && !_disposed)
            {
                var copy = new byte[pixels.Length];
                Buffer.BlockCopy(pixels, 0, copy, 0, pixels.Length);
                _pending--;
                // Not uploaded: the bare frame would show for a moment before the design is painted over it.
                _spare = pixels;
                capture(copy);
                return;
            }

            _pending--;
            if (_disposed)
            {
                if (_pending == 0)
                    Release();
                return;
            }
            if (error == null && IsAvailable)
            {
                _texture.EndUpdate(pixels); // Ownership returns to the game renderer.
                if (Published != null)
                    Published();
                return;
            }
            // A failed frame's partial pixels are never uploaded over the last good one.
            _spare = pixels;
            if (error != null && !_failureLogged)
            {
                _failureLogged = true;
                MyLog.Default.WriteLineAndConsole("DynamicFloorPlanSign: preview frame failed: " + error);
            }
        }

        public void Dispose()
        {
            _disposed = true;
            // A worker may still write a borrowed buffer: its completion releases the texture once it is done.
            if (_pending == 0)
                Release();
        }

        void Release()
        {
            _spare = null;
            if (_texture != null && _texture.IsValid)
                _texture.Dispose();
        }
    }
}

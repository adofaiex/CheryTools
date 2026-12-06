using System;
using System.IO;
using UnityEngine;

namespace CheryTools.Sonnet.Shared
{
    // Plays a decoded GIF (see SonnetGifDecoder) on cached Texture2D frames. Every kept frame becomes
    // its own texture, so playback costs one RawImage.texture swap per frame instead of a GPU upload.
    // GIFs larger than the memory budget are decimated (every Nth frame, delays summed) instead of
    // failing or eating all of the game's memory.
    internal sealed class SonnetGifPlayer
    {
        private const long MemoryBudget = 96L * 1024L * 1024L;

        // When false the animation stops on its last frame instead of wrapping around. Used for the
        // pressed asset of a KV image node, which should play exactly once per press.
        internal bool Loop = true;

        private Texture2D[] _textures;
        private float[] _delays;
        private int _index;
        private float _elapsed;
        private bool _finished;

        internal Texture2D Current => _textures == null || _textures.Length == 0 ? null : _textures[_index];
        internal bool IsAnimated => _textures != null && _textures.Length > 1;
        internal int Width => Current != null ? Current.width : 0;
        internal int Height => Current != null ? Current.height : 0;

        internal static bool IsGifPath(string path)
        {
            return !string.IsNullOrEmpty(path) && path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);
        }

        // Editing a KV layout rebuilds the runtime on every change; without a cache each rebuild would
        // re-read and re-decode every GIF on the main thread (tens of MB for a 100-frame animation).
        // Cached players are shared between rebuilds and kept for the session: a handful of files.
        private static readonly System.Collections.Generic.Dictionary<string, SonnetGifPlayer> Cache =
            new System.Collections.Generic.Dictionary<string, SonnetGifPlayer>(StringComparer.OrdinalIgnoreCase);

        internal static SonnetGifPlayer LoadCached(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                var info = new FileInfo(path);
                string key = path + "|" + info.Length.ToString() + "|" + info.LastWriteTimeUtc.Ticks.ToString();
                SonnetGifPlayer cached;
                if (Cache.TryGetValue(key, out cached) && cached != null) return cached;
                var player = Load(path);
                if (player != null) Cache[key] = player;
                return player;
            }
            catch { return null; }
        }

        internal static SonnetGifPlayer Load(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                byte[] data = File.ReadAllBytes(path);
                if (!SonnetGifDecoder.IsGif(data)) return null;
                SonnetGifImage image = SonnetGifDecoder.Decode(data);
                if (image == null || image.Frames.Count == 0) return null;
                long frameBytes = (long)image.Width * image.Height * 4L;
                int stride = 1;
                if (frameBytes > 0L && frameBytes * image.Frames.Count > MemoryBudget)
                    stride = (int)Math.Ceiling((double)(frameBytes * image.Frames.Count) / MemoryBudget);
                if (stride < 1) stride = 1;
                int count = (image.Frames.Count + stride - 1) / stride;
                var player = new SonnetGifPlayer
                {
                    _textures = new Texture2D[count],
                    _delays = new float[count]
                };
                for (int i = 0; i < count; i++)
                {
                    int source = Math.Min(i * stride, image.Frames.Count - 1);
                    var texture = new Texture2D(image.Width, image.Height, TextureFormat.RGBA32, false)
                    {
                        filterMode = FilterMode.Bilinear,
                        wrapMode = TextureWrapMode.Clamp,
                        hideFlags = HideFlags.HideAndDontSave
                    };
                    texture.LoadRawTextureData(image.Frames[source]);
                    texture.Apply(false, false);
                    player._textures[i] = texture;
                    float delay = 0f;
                    for (int k = 0; k < stride && source + k < image.Delays.Count; k++) delay += image.Delays[source + k];
                    player._delays[i] = delay <= 0f ? 0.1f : delay;
                }
                return player;
            }
            catch
            {
                return null;
            }
        }

        internal void Restart()
        {
            _index = 0;
            _elapsed = 0f;
            _finished = false;
        }

        internal void Tick(float delta)
        {
            if (_textures == null || _textures.Length < 2 || delta <= 0f || _finished) return;
            _elapsed += delta;
            float delay = _delays[_index] <= 0f ? 0.1f : _delays[_index];
            int guard = 0;
            while (_elapsed >= delay && guard++ < 64)
            {
                _elapsed -= delay;
                if (_index >= _textures.Length - 1)
                {
                    if (!Loop)
                    {
                        // One-shot playback: stay on the last frame until the next Restart.
                        _finished = true;
                        break;
                    }
                    _index = 0;
                }
                else
                {
                    _index++;
                }
                delay = _delays[_index] <= 0f ? 0.1f : _delays[_index];
            }
        }

        internal void Dispose()
        {
            if (_textures == null) return;
            for (int i = 0; i < _textures.Length; i++)
                if (_textures[i] != null) UnityEngine.Object.Destroy(_textures[i]);
            _textures = null;
            _delays = null;
        }
    }
}

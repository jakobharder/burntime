using Burntime.Remaster.Logic;
using Burntime.Platform;
using Burntime.Platform.Resource;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Burntime.MonoGame.Graphics;

public class SpriteFrame : Platform.Graphics.GenericSpriteFrame<Texture2D>
{
    int _usedMemory;
    Vector2 _textureSize;
    bool _keepSystemCopy = false;
    bool _videoMemoryAccounted;

    public SpriteFrame()
    {
    }

    public SpriteFrame(Texture2D texture, Vector2 size, byte[] systemCopy) : base(texture, size, systemCopy)
    {
    }

    /// <summary>
    /// Decodes into a private buffer and publishes the finished frame under
    /// <paramref name="publishSync"/>, so the render thread, which creates
    /// textures under the same lock, never waits for a decode and never sees a
    /// partially rendered buffer.
    /// </summary>
    public int LoadFromProcessor(ISpriteProcessor loader, bool keepSystemCopy = false, uint? recolorRgb = null,
        object? publishSync = null)
    {
        const int PIXEL_BYTES = 4;

        Vector2 size = loader.Size;
        Vector2 textureSize = new(MakePowerOfTwo(size.x), MakePowerOfTwo(size.y));
        int usedMemory = textureSize.Count * PIXEL_BYTES;

        byte[] systemCopy = new byte[usedMemory];
        using (MemoryStream stream = new(systemCopy))
            loader.Render(stream, textureSize.x * PIXEL_BYTES);

#warning TODO how to avoid ARGB -> ABGR?
        if (BitConverter.IsLittleEndian)
        {
            Span<uint> pixels = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(systemCopy.AsSpan());
            for (int i = 0; i < pixels.Length; i++)
            {
                uint pixel = pixels[i];
                pixels[i] = (pixel & 0xFF00FF00u) | ((pixel & 0xFFu) << 16) | ((pixel >> 16) & 0xFFu);
            }
        }
        else
        {
            for (int i = 0; i < systemCopy.Length; i += PIXEL_BYTES)
                (systemCopy[i + 2], systemCopy[i]) = (systemCopy[i], systemCopy[i + 2]);
        }

        if (recolorRgb.HasValue)
            Platform.Graphics.GreenClothingRecolor.Apply(systemCopy, recolorRgb.Value);

        lock (publishSync ?? systemCopy)
        {
            _keepSystemCopy = keepSystemCopy;
            _textureSize = textureSize;
            _usedMemory = usedMemory;
            _systemCopy = systemCopy;
            Size = size;
            TimeStamp = Stopwatch.GetTimestamp();
            IsLoading = false;
            IsLoaded = true;
            _videoMemoryAccounted = true;
        }
        return usedMemory;
    }

    public int CreateTexture(RenderDevice renderDevice)
    {
        if (_texture is not null && !_texture.IsDisposed)
            return 0;
        if (_systemCopy is null)
            return 0;

        var tex = renderDevice.CreateTexture(_textureSize.x, _textureSize.y);
        tex.SetData(_systemCopy);

        if (!_keepSystemCopy)
            _systemCopy = null;

        _texture = tex;

        if (_videoMemoryAccounted)
            return 0;

        _videoMemoryAccounted = true;
        return _usedMemory;
    }

    protected static int MakePowerOfTwo(int nValue)
    {
        nValue--;
        int i;
        for (i = 0; nValue != 0; i++)
            nValue >>= 1;
        return 1 << i;
    }

    protected override bool IsDisposed => _texture?.IsDisposed ?? true;

    public override int Unload()
    {
        bool wasAccounted = _videoMemoryAccounted;


        if (_keepSystemCopy)
        {
            // system copied sprites don't unload actually
        }
        else
        {
            IsLoaded = false;
            IsLoading = false;
            _systemCopy = null;
        }

        if (_texture is not null && !_texture.IsDisposed)
            _texture.Dispose();
        _texture = null;
        _videoMemoryAccounted = false;

        return wasAccounted ? _usedMemory : 0;
    }
}

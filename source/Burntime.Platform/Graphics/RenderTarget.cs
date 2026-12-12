namespace Burntime.Platform.Graphics;

public class RenderTarget
{
#if DEBUG
    public record TextRun(int x, int y, string text);
    public List<TextRun>? PlaytestText { get; set; }
    internal void RecordText(Vector2f position, string text)
    {
        if (PlaytestText == null || string.IsNullOrWhiteSpace(text)) return;
        var point = position + ScreenOffset + Offset;
        PlaytestText.Add(new((int)point.x, (int)point.y, text));
    }
#endif
    public Vector2 Offset { get; set; }
    public float Layer
    {
        get => _engine.Layer;
        set => _engine.Layer = value;
    }

    public int Width => _rc.Width;
    public int Height => _rc.Height;
    public Vector2 ScreenOffset => _rc.Position;
    public Vector2 ScreenSize => _engine.MainTarget.Size;
    public Vector2 Size => _rc.Size;

#warning move set to engine/renderdevice
    public float Elapsed { get; set; }
    public float TotalElapsed { get; set; }

    public RenderTarget(IEngine engine, Rect rc)
    {
        _engine = engine;
        _rc = rc;
    }

    #region DrawSprite methods
    public void DrawSprite(ISprite sprite)
    {
        if (sprite == null)
            return;

        DrawSprite(Vector2.Zero, sprite);
    }

    public void DrawSprite(Vector2 pos, ISprite sprite)
    {
        if (sprite == null)
            return;

        _engine.RenderSprite(sprite, pos + _rc.Position + Offset);
    }

    public void DrawSprite(Vector2 pos, ISprite sprite, float alpha,
        bool postFilter = false, bool directToFramebuffer = false)
    {
        if (sprite == null)
            return;

        _engine.RenderSprite(sprite, pos + _rc.Position + Offset, alpha, postFilter,
            directToFramebuffer);
    }

    public void DrawSpriteF(Vector2f pos, ISprite sprite, float alpha,
        bool postFilter = false, bool directToFramebuffer = false)
    {
        if (sprite == null)
            return;

        _engine.RenderSpriteF(sprite, pos + _rc.Position + Offset, alpha, postFilter,
            directToFramebuffer);
    }

    public void DrawSprite(Vector2 pos, ISprite sprite, Rect srcRect)
    {
        if (sprite == null)
            return;

        _engine.RenderSprite(sprite, pos + _rc.Position + Offset);
    }

    ISprite? _selectedSprite;
    public void SelectSprite(ISprite sprite)
    {
        _selectedSprite = sprite;
    }

    public void DrawSelectedSprite(Vector2 pos, Rect srcRect, PixelColor color)
    {
        if (_selectedSprite is null) return;

        _engine.RenderSprite(_selectedSprite, pos + _rc.Position + Offset, srcRect.Position, srcRect.Width, srcRect.Height, color);
    }

    public void DrawSelectedSpriteF(Vector2f pos, Rect srcRect, PixelColor color,
        bool postFilter = false, bool directToFramebuffer = false)
    {
        if (_selectedSprite is null) return;

        _engine.RenderSpriteF(_selectedSprite, pos + _rc.Position + Offset,
            srcRect.Position, srcRect.Width, srcRect.Height, color, postFilter,
            directToFramebuffer);
    }
    #endregion

    public void RenderRect(Vector2 pos, Vector2 size, PixelColor color, bool postFilter = false)
    {
        _engine.RenderRect(pos + _rc.Position + Offset, size, color, postFilter);
    }

    public void RenderLine(Vector2 start, Vector2 end, PixelColor color)
    {
        _engine.RenderLine(start + _rc.Position + Offset, end + _rc.Position + Offset, color);
    }

    public RenderTarget GetSubBuffer(Rect rc)
    {
        RenderTarget target = new(_engine, new Rect(_rc.Position + rc.Position, rc.Size))
        {
#if DEBUG
            PlaytestText = PlaytestText,
#endif
            Elapsed = Elapsed,
            TotalElapsed = TotalElapsed,
            Offset = Offset
        };
        return target;
    }

    public Vector2f SnapToPhysicalPixels(Vector2f pos)
    {
        Vector2f scale = _engine.Resolution.Scale;
        Vector2f absolute = pos + _rc.Position + Offset;

        if (scale.x != 0)
            absolute.x = (float)System.Math.Round(absolute.x * scale.x) / scale.x;
        if (scale.y != 0)
            absolute.y = (float)System.Math.Round(absolute.y * scale.y) / scale.y;

        return absolute - _rc.Position - Offset;
    }

    readonly IEngine _engine;
    readonly Rect _rc;
}

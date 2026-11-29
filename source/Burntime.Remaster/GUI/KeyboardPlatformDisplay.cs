using System;

namespace Burntime.Remaster;

internal static class KeyboardPlatformDisplay
{
    internal static bool UsesMacKeys => OperatingSystem.IsMacOS();

    internal static string FullscreenShortcut(bool mac) => mac ? "Option+Return" : "F11";

    // Keep the existing localized control indices stable.
    internal static int TextIndex(int index, bool mac) => mac ? index switch
    {
        1 => 28,  // Enter -> Return
        10 => 26, // Alt -> Option
        _ => index
    } : index;

    internal static string GlyphResource(int atlasIndex, bool mac) =>
        mac && atlasIndex is 8 or 28
            ? $"pngsheet@gfx/ui/input_glyphs_mac.png?{(atlasIndex == 8 ? 0 : 1)}?22x22"
            : $"pngsheet@gfx/ui/input_glyphs_keyboard.png?{atlasIndex}?22x22";
}

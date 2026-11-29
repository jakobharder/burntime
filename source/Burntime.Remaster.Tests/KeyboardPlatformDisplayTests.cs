using System.Collections.Generic;
using Burntime.Framework;
using Burntime.Platform;

namespace Burntime.Remaster.Tests;

using static Program;

static class KeyboardPlatformDisplayTests
{
    internal static IEnumerable<Case<int>> Cases()
    {
        yield return Int("Mac modifier presentation preserves gameplay bindings", 0, () =>
        {
            var bindings = new KeyboardBindings();
            bindings.Load(new Burntime.Platform.IO.ConfigFile());
            Equal(InputAction.ShowEntrances, bindings.GetAction(new Key(SystemKey.Alt)),
                "Option retains the Alt gameplay binding");
            Equal(InputAction.SetupNotes, bindings.GetAction(new Key(SystemKey.Ctrl)),
                "Control remains Control rather than Command");
            Equal("Option", ControlText(10, mac: true), "Mac Alt text");
            Equal("Return", ControlText(1, mac: true), "Mac Enter text");
            Equal("Alt", ControlText(10, mac: false), "Windows/Linux Alt text");
            Equal("Enter", ControlText(1, mac: false), "Windows/Linux Enter text");
            Equal("Option+Return", KeyboardPlatformDisplay.FullscreenShortcut(mac: true),
                "Mac fullscreen hint");
            Equal("F11", KeyboardPlatformDisplay.FullscreenShortcut(mac: false),
                "Windows/Linux fullscreen hint");
            return 0;
        });
        yield return Int("Mac keycaps have native and xBR2 resource mappings", 0, () =>
        {
            foreach (int index in new[] { 8, 28 })
            {
                ResourceId(index, mac: true, "gfx/ui/input_glyphs_mac.png");
                ResourceId(index, mac: false, "gfx/ui/input_glyphs_keyboard.png");
            }
            Equal(true, System.IO.File.Exists(ResourceFile("gfx/ui/input_glyphs_mac.png")), "1x keycaps exist");
            Equal(true, System.IO.File.Exists(ResourceFile("gfx/ui/input_glyphs_mac2x.png")), "2x keycaps exist");
            Equal(true, System.IO.File.ReadAllText(ResourceFile("../classic_newgfx/xbr2.txt"))
                .Contains("pngsheet@gfx/ui/input_glyphs_mac.png=pngsheet@gfx/ui/input_glyphs_mac2x.png?{0}?44x44"),
                "xBR2 uses the matching 2x atlas");
            return 0;
        });
    }

    static string ControlText(int index, bool mac) =>
        System.IO.File.ReadAllLines(ResourceFile("lang/en/controls.txt"))[
            KeyboardPlatformDisplay.TextIndex(index, mac)];

    static void ResourceId(int index, bool mac, string expectedFile)
    {
        var id = new Burntime.Platform.Resource.ResourceID(
            KeyboardPlatformDisplay.GlyphResource(index, mac));
        Equal(expectedFile, id.File, "platform keycap atlas");
        Equal("22x22", id.Custom, "native keycap cell size");
    }
}

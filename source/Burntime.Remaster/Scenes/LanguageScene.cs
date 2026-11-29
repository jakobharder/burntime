using Burntime.Framework;
using Burntime.Framework.GUI;
using Burntime.Platform;
using Burntime.Platform.Graphics;
using Burntime.Remaster;
using System;

namespace Burntime.Classic.Scenes;

internal class LanguageScene : Scene
{
    readonly Button _german;
    readonly Button _english;
    readonly GuiFont _hintFont;
    readonly GuiFont _font;
    readonly GuiFont _selectedFont;
    int _selectedLanguage;

    public LanguageScene(Module app) : base(app)
    {
        Size = app.Engine.Resolution.Game;
        var center = app.Engine.Resolution.Game / 2;
        _font = new GuiFont(BurntimeClassic.FontName, ClassicColors.MenuText)
        {
            Borders = TextBorders.None
        };
        _selectedFont = new GuiFont(BurntimeClassic.FontName, ClassicColors.DialogText)
        {
            Borders = TextBorders.None
        };

        _hintFont = new GuiFont("font-highres.txt", new PixelColor(128, 128, 128)) { Borders = Platform.Graphics.TextBorders.None };

        Windows += _german = new Button(app, () => SelectLanguage("de"))
        {
            Font = _font,
            HoverFont = _selectedFont,
            Position = center + new Vector2(-5, -10),
            Text = "Deutsch",
            HorizontalAlignment = PositionAlignment.Right,
            IsTextOnly = true,
            Prompts =
            {
                new InputPrompt(InputAction.Primary, "Auswählen")
                {
                    MouseControl = MouseButton.None
                }
            }
        };

        Windows += _english = new Button(app, () => SelectLanguage("en"))
        {
            Font = _font,
            HoverFont = _selectedFont,
            Position = center + new Vector2(5, -10),
            Text = "English",
            HorizontalAlignment = PositionAlignment.Left,
            IsTextOnly = true,
            Prompts =
            {
                new InputPrompt(InputAction.Primary, "Select")
                {
                    MouseControl = MouseButton.None
                }
            }
        };

        _selectedLanguage = app.Language == "de" ? 0 : 1;
        Windows += new InputPromptOverlay(app, Prompts,
            InputPromptColorScheme.Default);
        Prompts.AddDynamic(
            () => new InputPrompt(InputPattern.HorizontalNavigation,
                _selectedLanguage == 0 ? "Sprache" : "Language"),
            new(InputPattern.HorizontalNavigation, "Sprache"),
            new(InputPattern.HorizontalNavigation, "Language"));
        UpdateSelection();
    }

    public override void OnResizeScreen(bool reload = false)
    {
        base.OnResizeScreen(reload);
        Size = app.Engine.Resolution.Game;
        Vector2 center = app.Engine.Resolution.SafeArea.Center;
        _german.Position = center + new Vector2(-5, -10);
        _english.Position = center + new Vector2(5, -10);
    }

    void UpdateSelection()
    {
        _german.IsKeyboardSelected = _selectedLanguage == 0;
        _english.IsKeyboardSelected = _selectedLanguage == 1;
    }

    public override void OnUpdate(float elapsed)
    {
        base.OnUpdate(elapsed);
        UpdateSelection();
    }

    public override bool OnInputAction(InputAction action)
    {
        if (action.IsLeft() || action.IsRight())
        {
            _selectedLanguage = 1 - _selectedLanguage;
            UpdateSelection();
            return true;
        }

        if (action == InputAction.Primary)
        {
            SelectLanguage(_selectedLanguage == 0 ? "de" : "en");
            return true;
        }

        return false;
    }
    public override bool OnMouseMove(Vector2 position)
    {
        int hoveredLanguage = _german.IsHover ? 0 : _english.IsHover ? 1 : -1;
        if (hoveredLanguage >= 0 && hoveredLanguage != _selectedLanguage)
        {
            _selectedLanguage = hoveredLanguage;
            UpdateSelection();
        }

        return base.OnMouseMove(position);
    }

    void SelectLanguage(string language)
    {
        BurntimeClassic.Instance.SelectLanguage(language);
        app.SceneManager.SetScene("IntroScene");
    }

    public override void OnRender(RenderTarget target)
    {
        base.OnRender(target);

        if (!app.Engine.SupportsFullscreenToggle)
            return;

        var center = app.Engine.Resolution.Game / 2;

        string shortcut = KeyboardPlatformDisplay.FullscreenShortcut(KeyboardPlatformDisplay.UsesMacKeys);
        _hintFont.DrawText(target, center + new Vector2(0, 20), _selectedLanguage == 0
            ? $"Tipp: drücke {shortcut} für Vollbild"
            : $"Hint: use {shortcut} for fullscreen",
            TextAlignment.Center);
    }
}

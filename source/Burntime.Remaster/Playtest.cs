#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Burntime.Framework;
using Burntime.Framework.GUI;
using Burntime.Framework.Network;
using Burntime.Platform;
using Burntime.Remaster.GUI;
using Burntime.Remaster.Logic;
using Burntime.Remaster.Logic.Generation;

namespace Burntime.Remaster;

public sealed class Playtest(BurntimeClassic app)
{
    Scene Scene => app.SceneManager.PlaytestScene;
    Window? Modal => app.SceneManager.PlaytestModal;
    Player? Player => app.ActiveClient == GameClient.NoClient ? null : app.Game.World.ActivePlayerObj;
    Character? Selected => Player?.SelectedCharacter ?? Player?.Character;
    const string Save = "playtest.sav";
    bool saved;

    record Target(string id, int x, int y, string? text = null, bool focused = false, bool enabled = true, int? state = null);

    // Prefer the owning window's field name. Unnamed siblings get a local ordinal.
    IEnumerable<Target> Targets(Window root, string prefix = "")
    {
        if (root is MenuWindow menu)
        {
            int row = 0;
            foreach (var (text, center, focused) in menu.PlaytestRows())
            {
                var p = menu.PositionOnScreen + center;
                yield return new($"row{row++}", p.x, p.y, text, focused);
            }
        }
        if (root is not Container parent) yield break;
        var fields = parent.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Dictionary<string, int> counts = new();
        foreach (Window child in parent.Windows)
        {
            if (!child.IsVisible) continue;
            string type = child.GetType().Name;
            counts[type] = counts.GetValueOrDefault(type) + 1;
            var field = fields.FirstOrDefault(f => typeof(Window).IsAssignableFrom(f.FieldType) &&
                ReferenceEquals(f.GetValue(parent), child));
            string id = prefix + (field?.Name.TrimStart('_') ?? type + counts[type]);
            var bounds = child.Boundings + (child.PositionOnScreen - child.Position);
            var center = bounds.Center;
            if (child is MapView view && Scene is IMapEntranceHandler map)
            {
                var origin = view.PositionOnScreen + view.ScrollPosition;
                for (int i = 0; i < view.Map.Entrances.Length; i++)
                {
                    var p = origin + view.Map.Entrances[i].Area.Center;
                    if (bounds.PointInside(p))
                        yield return new($"entrance{i}", p.x, p.y, map.GetEntranceTitle(i), view.ActiveEntrance == i);
                }
                if (Scene is LocationScene && Player?.Location is Location location)
                {
                    int i = 0;
                    foreach (var actor in location.Characters.Concat(Player.Party).Distinct())
                    {
                        if (actor.IsDead) continue;
                        var p = origin + actor.Position - new Vector2(0, actor.RenderBody.Object.Height / 2);
                        if (bounds.PointInside(p))
                            yield return new($"actor{i}", p.x, p.y, $"{actor.Name} ({actor.Class})", view.HoveredObject == actor);
                        i++;
                    }
                    for (int j = 0; j < location.Items.Count; j++)
                    {
                        var p = origin + location.Items.MapObjects[j].Position;
                        if (bounds.PointInside(p))
                            yield return new($"drop{j}", p.x, p.y, location.Items[j].ID);
                    }
                }
            }
            if (child is Button button)
                yield return new(id, center.x, center.y, string.IsNullOrEmpty(button.Text) ? button.ToolTipText : button.Text,
                    button.IsKeyboardSelected || button.IsHover, button.IsEnabled, (button as Toggle)?.State);
            else if (child is ItemWindow item && item.ItemID.Length > 0)
                yield return new(id, center.x, center.y, item.ItemID, parent is ItemGridWindow grid && grid.IsFocused(item));
            else if (child is not ItemWindow && (child.IsTouchTarget || child is MapView || child.CaptureAllMouseClicks))
                yield return new(id, center.x, center.y, type, child.HasFocus);
            if (child is Container)
                foreach (var nested in Targets(child, id + ".")) yield return nested;
        }
    }

    public bool WaitingForTurn => Scene is Scenes.WaitScene;

    public object Observe(long frame, string? error, string? screenshot)
    {
        var player = Player;
        var actor = Selected;
        var layout = new InputPromptController(app, Scene.Prompts).Resolve();
        var prompts = layout.ScenePrompts.Concat(layout.ContextGroups.Select(g => g.ActivePrompt).OfType<InputPrompt>())
            .Concat(layout.InlinePrompts.Select(i => i.Prompt)).Select(p => new
            {
                action = p.Action == InputAction.None ? p.Pattern.ToString() : p.Action.ToString(),
                label = (string)p.Label
            }).Distinct();
        var size = app.Engine.Resolution.Game;
        return new
        {
            frame, error, screenshot, text = app.Engine.MainTarget.PlaytestText,
            scene = Scene.GetType().Name, modal = Modal?.GetType().Name,
            mode = app.LastInputMode.ToString(), size = new[] { size.x, size.y },
            player = actor == null ? null : new
            {
                app.Game.World.Day, location = player!.Location?.Title, entrance = player.Location?.Id,
                actor.Name, actor.Health, actor.Food, actor.Water, actor.Position.x, actor.Position.y,
                items = actor.Items.OfType<Item>().Select(item => item.ID)
            },
            prompts, dialogue = (Modal as DialogWindow)?.PlaytestDialogue,
            controls = Targets(Modal ?? Scene).ToArray()
        };
    }

    Vector2? Resolve(string target)
    {
        if (target.Split(',') is [var a, var b] && int.TryParse(a, out int x) && int.TryParse(b, out int y))
            return new Rect(Vector2.Zero, app.Engine.Resolution.Game).PointInside(new(x, y)) ? new(x, y) : null;
        var all = Targets(Modal ?? Scene).ToArray();
        var matches = all.Where(t => t.id.Equals(target, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length == 0)
            matches = all.Where(t => string.Equals(t.text, target, StringComparison.OrdinalIgnoreCase)).ToArray();
        return matches is [{ enabled: true } t] ? new(t.x, t.y) : null;
    }

    public string? Execute(string[] args, long frame)
    {
        var input = app.DeviceManager;
        switch (args)
        {
            case ["press", var name] when Enum.TryParse<InputAction>(name, true, out var action) && Enum.IsDefined(action):
                app.LastInputMode = InputMode.Keyboard;
                app.InputManager.Press(action);
                break;
            case ["key", var key] when Enum.TryParse<SystemKey>(key, true, out var code) && Enum.IsDefined(code):
                app.LastInputMode = InputMode.Keyboard;
                input.VKeyPress(code);
                break;
            case ["text", .. var words] when words.Length > 0:
                app.LastInputMode = InputMode.Keyboard;
                foreach (char c in string.Join(' ', words)) input.KeyPress(c);
                break;
            case ["pad", var name] when Enum.TryParse<GamepadControl>(name, true, out var control) && Enum.IsDefined(control):
                app.LastInputMode = InputMode.Gamepad;
                input.GamepadControlPress(control);
                break;
            case ["click" or "right" or "hover" or "tap" or "long" or "drag" or "wheel", var target, .. var rest]:
                if (rest.Length != (args[0] is "drag" or "wheel" ? 1 : 0)) return "Wrong number of arguments";
                if (Resolve(target) is not Vector2 p) return "Missing, disabled or ambiguous target: " + target;
                if (args[0] is "tap" or "long" or "drag")
                {
                    var end = p;
                    if (args[0] == "drag")
                    {
                        if (Resolve(rest[0]) is not Vector2 dest) return "Expected drag destination";
                        end = dest;
                    }
                    void Touch(TouchGestureKind kind, Vector2 position) => app.SceneManager.QueueTouchGesture(
                        new(kind, p, position, position - p, frame / 60d), app.SceneManager.TouchInputContext);
                    Touch(TouchGestureKind.Press, p);
                    switch (args[0])
                    {
                        case "tap": Touch(TouchGestureKind.Tap, p); break;
                        case "long":
                            Touch(TouchGestureKind.LongPress, p);
                            Touch(TouchGestureKind.HoldEnd, p);
                            break;
                        case "drag":
                            Touch(TouchGestureKind.Drag, end);
                            Touch(TouchGestureKind.DragEnd, end);
                            break;
                    }
                    break;
                }
                int delta = 0;
                if (args[0] == "wheel" && !int.TryParse(rest[0], out delta)) return "Expected wheel delta";
                app.LastInputMode = InputMode.Mouse;
                input.MouseMove(p);
                if (delta != 0) input.MouseWheel(p, delta);
                if (args[0] is "click" or "right")
                {
                    var button = args[0] == "click" ? MouseButton.Left : MouseButton.Right;
                    input.MouseDown(p, button);
                    input.MouseClick(p, button);
                }
                break;
            case ["supplies", var food, var water] when Selected is Character member &&
                int.TryParse(food, out int f) && f >= 0 && f <= member.MaxFood &&
                int.TryParse(water, out int w) && w >= 0 && w <= member.MaxWater:
                member.Food = f;
                member.Water = w;
                break;
            case ["health", var value] when Selected is Character actor &&
                int.TryParse(value, out int health) && health is > 0 and <= 100:
                actor.Health = health;
                break;
            case ["give", var id] when Selected is Character owner:
                var type = app.Game.ItemTypes.Types.FirstOrDefault(t => t.ID == id);
                if (type == null) return "Unknown item";
                if (owner.Items.MaxCount != ItemList.Infinite && owner.Items.IsFull) return "Full inventory";
                if (!owner.Items.Add(app.Game.Container.Create<Item>(type))) return "Item rejected";
                break;
            case ["save"] when Player != null && Modal == null && Scene is MapScene or LocationScene:
                if (!new GameCreation(app).SaveGame(Save)) return "Save failed";
                saved = true;
                break;
            case ["restore"] when saved && Modal == null:
                app.SceneManager.SetScene("WaitScene");
                if (!new GameCreation(app).LoadGame(Save)) return "Restore failed";
                break;
            default: return "Unknown command, invalid arguments or unavailable in this state";
        }
        return null;
    }
}
#endif

using System.Collections.Generic;
using Burntime.Framework;
using Burntime.Framework.GUI;
using Burntime.Platform;
using Burntime.MonoGame;
using System.Linq;
using Burntime.Platform.Utils;

namespace Burntime.Remaster.Tests;

using static Program;

static class DesktopInputTests
{
    sealed class TestWindow(Module module) : Window(module)
    {
        public override bool PreserveMouseModeForDirectionalInput => true;

        public override void OnUpdate(float elapsed)
        {
            // Simulate platform input arriving after the scene has dispatched events.
            app.DeviceManager.KeyPress('a');
            app.DeviceManager.MouseWheel(Vector2.Zero, 120);
        }
    }

    static Module CreateModule()
    {
        var app = new Module { Scenes = new(), DeviceManager = new(new Resolution()) };
        app.SceneManager = new SceneManager(app);
        app.Process(0);
        return app;
    }

    internal static IEnumerable<Case<int>> Cases()
    {
        yield return Int("mouse presses cannot cross focus or window boundaries", 0, () =>
        {
            var devices = new DeviceManager(new Resolution());
            var button = new DesktopMouseButton(MouseButton.Right);
            void Poll(bool down, bool inside = true) => button.Update(devices, Vector2.Zero, down, inside);
            Poll(true, false);
            Poll(true);
            Poll(false);
            Equal(0, devices.Mouse.ConsumeClicks().Count(), "press originating outside");
            Poll(true);
            Poll(true, false);
            Poll(false);
            Equal(false, button.IsDown, "drag cancelled");
            Equal(true, devices.Mouse.ConsumeClicks().Single().Down, "no click after exit");
            Poll(true);
            button.Cancel();
            Poll(false);
            Equal(true, devices.Mouse.ConsumeClicks().Single().Down, "no click on resume");
            Poll(true);
            Poll(true);
            Poll(false);
            var events = devices.Mouse.ConsumeClicks().ToArray();
            Equal(2, events.Length, "normal click after cancellation");
            Equal(false, events[1].Down, "release delivered");
            return 0;
        });

        yield return Int("events arriving during scene update survive exactly once", 0, () =>
        {
            var app = CreateModule();
            var window = new TestWindow(app) { IsModal = true };
            window.Show();
            app.DeviceManager.KeyPress('b');
            app.DeviceManager.MouseWheel(Vector2.Zero, -120);
            app.Process(0);
            var keyboard = app.DeviceManager.Keyboard;
            var mouse = app.DeviceManager.Mouse;
            var keys = keyboard.ConsumeKeys();
            var wheels = mouse.ConsumeWheelEvents();
            Equal(1, keys.Length, "pending keys");
            Equal('a', keys[0].Character, "late key");
            Equal(1, wheels.Length, "pending wheel events");
            Equal(120, wheels[0].Delta, "late wheel event");
            Equal(0, keyboard.ConsumeKeys().Length, "no repeated keys");
            Equal(0, mouse.ConsumeWheelEvents().Length, "no repeated scroll");
            return 0;
        });

        yield return Int("arrow key mode follows nested modals", 0, () =>
        {
            var app = CreateModule();
            var menu = new TestWindow(app) { IsModal = true };
            var dialog = new Window(app) { IsModal = true };
            menu.Show();
            Equal(true, app.SceneManager.PreserveMouseModeForDirectionalInput, "mouse menu");
            dialog.Show();
            Equal(false, app.SceneManager.PreserveMouseModeForDirectionalInput, "nested dialog");
            dialog.Hide();
            Equal(true, app.SceneManager.PreserveMouseModeForDirectionalInput, "restored menu");
            menu.Hide();
            Equal(false, app.SceneManager.PreserveMouseModeForDirectionalInput, "no dialog");
            return 0;
        });
    }
}

using Burntime.Platform;

namespace Burntime.MonoGame;

// A release is a click only if the entire press belonged to this window.
internal sealed class DesktopMouseButton(MouseButton button)
{
    bool pressed;
    bool cancelled;

    public bool IsDown => pressed && !cancelled;

    public void Cancel() => cancelled = true;

    public bool Update(DeviceManager devices, Vector2 position, bool down, bool inside)
    {
        if (!inside || cancelled)
        {
            pressed = false;
            cancelled = down;
            return false;
        }

        if (pressed == down)
            return false;

        pressed = down;
        if (down)
            devices.MouseDown(position, button);
        else
            devices.MouseClick(position, button);
        return true;
    }
}

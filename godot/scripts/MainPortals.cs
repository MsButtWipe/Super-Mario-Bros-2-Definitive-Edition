using Godot;
using System;
using System.Linq;

namespace Smb2Godot;

/// <summary>
/// The controls of the portal gun, as in Super Mario Bros. Definitive Edition.
/// The mouse aims while anything else moves the player, and so does the right
/// stick of a controller or the second one on the screen.
/// </summary>
public partial class Main
{
    private const float StickLeast = 0.5f;

    private static readonly string[] PortalActions = { "portal_blue", "portal_orange", "portal_reset" };
    private readonly bool[] _portalHeld = new bool[3];
    private Vector2? _lastMouse;
    private Vector2 _mousePlace;

    /// <summary>Whether a click in the level opens portals now.</summary>
    private bool HasPortals => _screen == GameScreen.Level && !_menu.IsOpen && _extras.Portals.On;

    // In a mirrored or upside-down level, right is still right on the screen.
    private Vector2 InLevel(Vector2 way)
    {
        var modifiers = _extras.Modifiers;
        return new Vector2(modifiers.Mirrored ? -way.X : way.X, modifiers.UpsideDown ? -way.Y : way.Y);
    }

    /// <summary>The way from the player to a place in the picture.</summary>
    private Vector2 WayTo(Vector2 place) => InLevel(place - _origin - SeenAt(new Vector2(NesLeft, 0) + _extras.Portals.Start));

    /// <summary>Called every frame while the controls are read.</summary>
    private void AimPortals()
    {
        if (!HasPortals)
        {
            _lastMouse = null;
            return;
        }

        var gun = _extras.Portals;
        var mouse = _mousePlace;

        if (mouse != _lastMouse)
        {
            if (_lastMouse != null && !Touch.Wanted)
            {
                gun.AimsWith = PortalGun.Aiming.Mouse;
            }

            _lastMouse = mouse;
        }

        var stick = Input.GetConnectedJoypads().Append(0).Distinct()
            .Select(pad => new Vector2(Input.GetJoyAxis(pad, JoyAxis.RightX), Input.GetJoyAxis(pad, JoyAxis.RightY)))
            .Append(_touch.AimStick).MaxBy(way => way.Length());

        if (Math.Max(Math.Abs(stick.X), Math.Abs(stick.Y)) > StickLeast)
        {
            gun.Aim(InLevel(stick), PortalGun.Aiming.Stick);
        }
        else if (gun.AimsWith == PortalGun.Aiming.Mouse)
        {
            gun.Aim(WayTo(mouse), PortalGun.Aiming.Mouse);
        }

        for (var i = 0; i < PortalActions.Length; i++)
        {
            var held = Held(PortalActions[i]);

            if (held && !_portalHeld[i])
            {
                if (i < 2)
                {
                    gun.Shoot(i);
                }
                else
                {
                    gun.Reset();
                }
            }

            _portalHeld[i] = held;
        }
    }

    /// <summary>
    /// With a portal gun, clicking shoots until the wheel is pressed. Then the
    /// mouse walks, and turning the wheel shoots. Returns whether it was a shot.
    /// </summary>
    private bool ShootWithMouse(InputEventMouseButton mouse)
    {
        if (!mouse.Pressed || !HasPortals || (_mouseActive && mouse.ButtonIndex != MouseButton.WheelDown))
        {
            return false;
        }

        var gun = _extras.Portals;
        var way = WayTo(_mousePlace);
        gun.AimsWith = PortalGun.Aiming.Mouse;

        switch (mouse.ButtonIndex)
        {
            case MouseButton.Left: gun.Shoot(0, way); return true;
            case MouseButton.Right: gun.Shoot(1, way); return true;
            case MouseButton.WheelDown: gun.ShootNext(way); return true;
            default: return false;
        }
    }

    /// <summary>A tap in the level opens a portal there, and the buttons on the screen one where the player aims.</summary>
    private void ShootByTouch(int index, Vector2? place)
    {
        if (!HasPortals)
        {
            return;
        }

        if (place is { } at)
        {
            _extras.Portals.ShootNext(WayTo(at));

            if (!_mouseActive)
            {
                _extras.Portals.AimsWith = PortalGun.Aiming.Stick;
            }
        }
        else
        {
            _extras.Portals.Shoot(index);
        }
    }
}

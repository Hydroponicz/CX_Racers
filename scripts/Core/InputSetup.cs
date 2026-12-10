using Godot;

namespace CXRacers.Core;

/// <summary>Registers input actions in code so project.godot stays readable. Rebind in Project Settings if you prefer.</summary>
public static class InputSetup
{
    public const string Accelerate = "accelerate";
    public const string Brake = "brake";
    public const string SteerLeft = "steer_left";
    public const string SteerRight = "steer_right";
    public const string Drift = "drift";
    public const string Respawn = "respawn";
    public const string Pause = "pause";
    public const string LookBack = "look_back";
    public const string UseItem = "use_item";

    public static void RegisterActions()
    {
        Add(Accelerate, keys: [Key.W, Key.Up], buttons: [JoyButton.A], axis: (JoyAxis.TriggerRight, 1f));
        Add(Brake, keys: [Key.S, Key.Down], buttons: [JoyButton.X], axis: (JoyAxis.TriggerLeft, 1f));
        Add(SteerLeft, keys: [Key.A, Key.Left], buttons: [JoyButton.DpadLeft], axis: (JoyAxis.LeftX, -1f));
        Add(SteerRight, keys: [Key.D, Key.Right], buttons: [JoyButton.DpadRight], axis: (JoyAxis.LeftX, 1f));
        Add(Drift, keys: [Key.Shift, Key.Space], buttons: [JoyButton.RightShoulder]);
        Add(UseItem, keys: [Key.E, Key.Ctrl, Key.Enter], buttons: [JoyButton.LeftShoulder]);
        Add(Respawn, keys: [Key.R], buttons: [JoyButton.Y]);
        Add(Pause, keys: [Key.Escape, Key.P], buttons: [JoyButton.Start]);
        Add(LookBack, keys: [Key.C], buttons: [JoyButton.B]);
    }

    private static void Add(string action, Key[] keys, JoyButton[] buttons, (JoyAxis Axis, float Dir)? axis = null)
    {
        if (InputMap.HasAction(action)) return; // respect bindings set in Project Settings
        InputMap.AddAction(action, 0.2f);
        foreach (var key in keys)
            InputMap.ActionAddEvent(action, new InputEventKey { PhysicalKeycode = key });
        foreach (var button in buttons)
            InputMap.ActionAddEvent(action, new InputEventJoypadButton { ButtonIndex = button });
        if (axis is { } a)
            InputMap.ActionAddEvent(action, new InputEventJoypadMotion { Axis = a.Axis, AxisValue = a.Dir });
    }
}

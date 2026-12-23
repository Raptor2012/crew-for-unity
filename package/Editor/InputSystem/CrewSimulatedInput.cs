using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;

namespace Crew
{
    /// Reads the devices a test added to the Input System itself, which is how an agent plays the
    /// game through its real controls. The person's own devices are left out.
    [InitializeOnLoad]
    static class SimulatedInput
    {
        const double Lit = 0.45;   // A press can last one frame, which nobody would see.
        static readonly Dictionary<string, double> pressed = new Dictionary<string, double>();
        static readonly List<InputDevice> simulated = new List<InputDevice>();
        static readonly List<string> sticks = new List<string>();

        static SimulatedInput()
        {
            if (Application.isBatchMode) return;
            InputSystem.onAfterUpdate += Read;
            Playtest.Pressing = Describe;
        }

        static void Read()
        {
            if (!EditorApplication.isPlaying || !Playtest.Running) { pressed.Clear(); simulated.Clear(); return; }
            if (InputState.currentUpdateType == InputUpdateType.Editor) return;
            simulated.Clear();
            foreach (var d in InputSystem.devices) if (!d.native && !d.remote && d.enabled && (d is Gamepad || d is Keyboard || d is Pointer || d is Joystick)) simulated.Add(d);
            var now = EditorApplication.timeSinceStartup;
            // Read here and not when drawing: outside the game's own update the Editor has its own, empty, state.
            sticks.Clear();
            foreach (var d in simulated)
            {
                foreach (var c in d.allControls)
                    if (c is ButtonControl b && !b.synthetic && !(b.parent is StickControl) && b.isPressed) pressed[(b.displayName ?? b.name).Replace("Button ", "")] = now;
                if (!(d is Gamepad pad)) continue;
                if (Way(pad.leftStick.ReadValue()) is string left) sticks.Add("left stick " + left);
                if (Way(pad.rightStick.ReadValue()) is string right) sticks.Add("right stick " + right);
            }
        }

        /// Null when nothing is simulated, and "nothing" when a simulated device is at rest.
        static string Describe()
        {
            if (simulated.Count == 0) return null;
            var now = EditorApplication.timeSinceStartup;
            var parts = new List<string>(sticks);
            parts.AddRange(pressed.Where(p => now - p.Value < Lit).OrderBy(p => p.Key).Select(p => p.Key));
            return parts.Count == 0 ? "nothing" : string.Join(", ", parts.Take(6));
        }

        static string Way(Vector2 v)
        {
            if (v.magnitude < 0.2f) return null;
            var up = v.y > 0.38f * v.magnitude ? "up" : v.y < -0.38f * v.magnitude ? "down" : "";
            var side = v.x > 0.38f * v.magnitude ? "right" : v.x < -0.38f * v.magnitude ? "left" : "";
            return up != "" && side != "" ? up + " " + side : up + side;
        }
    }
}

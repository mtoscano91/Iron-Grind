using IronGrind.Client.Movement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace IronGrind.DevHarness.Movement
{
    /// <summary>
    /// Editor stand-in for a finger: the left mouse button as touch id 0 (Movement Story 013: TouchSimulation did not
    /// feed EnhancedTouch on a machine with a hardware touchscreen). Input System mouse positions are bottom-left screen
    /// pixels. Shared by <see cref="MovementManualTestHarness"/> and the ClientBootstrap harness (TD-135). Use it in the
    /// Game view; in the Device Simulator turn it off so the Simulator's touches go through EnhancedTouch.
    /// </summary>
    internal sealed class MouseTouchSource : ITouchFrameSource
    {
        private const int MOUSE_TOUCH_ID = 0;
        private readonly TouchInput[] _buffer = new TouchInput[2];

        /// <inheritdoc />
        public void Enable()
        {
        }

        /// <inheritdoc />
        public void Disable()
        {
        }

        /// <inheritdoc />
        public System.ReadOnlySpan<TouchInput> ReadFrame()
        {
            Mouse mouse = Mouse.current;
            if (mouse == null)
            {
                return System.ReadOnlySpan<TouchInput>.Empty;
            }

            ButtonControl button = mouse.leftButton;
            Vector2 position = mouse.position.ReadValue();
            int count = 0;
            if (button.wasPressedThisFrame)
            {
                _buffer[count++] = new TouchInput(MOUSE_TOUCH_ID, TouchInputPhase.Began, position);
            }
            else if (button.isPressed)
            {
                _buffer[count++] = new TouchInput(MOUSE_TOUCH_ID, TouchInputPhase.Moved, position);
            }

            // A click pressed and released within one frame sends Began then Ended, so no owner is left behind.
            if (button.wasReleasedThisFrame)
            {
                _buffer[count++] = new TouchInput(MOUSE_TOUCH_ID, TouchInputPhase.Ended, position);
            }

            return new System.ReadOnlySpan<TouchInput>(_buffer, 0, count);
        }
    }
}

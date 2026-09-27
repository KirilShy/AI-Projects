using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace NSWorld.Presentation
{
    /// <summary>One frame of camera intent, independent of which input backend produced it.</summary>
    public struct CameraInputState
    {
        public Vector2 Move;      // WASD, planar
        public float Ascend;      // Q/E
        public Vector2 Look;      // mouse delta while dragging
        public float Zoom;        // scroll wheel
        public bool Boost;
        public bool OrbitDrag;    // right mouse
        public bool PanDrag;      // middle mouse
        public bool CycleMode;    // Tab
        public bool Focus;        // F
        public bool Select;       // left click
        public bool TogglePause;  // Space
        public bool ToggleWalk;   // V
        public bool Menu;         // Esc: open/close the pause menu, in every camera mode
        public bool ToggleFullscreen; // F11
        public float TimeScaleStep;  // [ and ]
        public Vector2 PointerPosition;
    }

    /// <summary>
    /// Reads camera input from whichever backend the project is configured for.
    ///
    /// Both paths are compiled conditionally rather than one being chosen: a simulation tool gets
    /// opened on machines with different project settings, and "the camera does not move" is a
    /// pointlessly bad first impression. The new Input System wins when both are enabled.
    /// </summary>
    public static class CameraInput
    {
        public static CameraInputState Read()
        {
            var state = new CameraInputState();

#if ENABLE_INPUT_SYSTEM
            Keyboard keyboard = Keyboard.current;
            Mouse mouse = Mouse.current;

            if (keyboard != null)
            {
                float x = (keyboard.dKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed ? 1f : 0f);
                float y = (keyboard.wKey.isPressed ? 1f : 0f) - (keyboard.sKey.isPressed ? 1f : 0f);
                state.Move = new Vector2(x, y);
                state.Ascend = (keyboard.eKey.isPressed ? 1f : 0f) - (keyboard.qKey.isPressed ? 1f : 0f);
                state.Boost = keyboard.leftShiftKey.isPressed;
                state.CycleMode = keyboard.tabKey.wasPressedThisFrame;
                state.Focus = keyboard.fKey.wasPressedThisFrame;
                state.TogglePause = keyboard.spaceKey.wasPressedThisFrame;
                state.ToggleWalk = keyboard.vKey.wasPressedThisFrame;
                state.Menu = keyboard.escapeKey.wasPressedThisFrame;
                state.ToggleFullscreen = keyboard.f11Key.wasPressedThisFrame;
                state.TimeScaleStep =
                    (keyboard.rightBracketKey.wasPressedThisFrame ? 1f : 0f) -
                    (keyboard.leftBracketKey.wasPressedThisFrame ? 1f : 0f);
            }

            if (mouse != null)
            {
                state.Look = mouse.delta.ReadValue();
                state.Zoom = mouse.scroll.ReadValue().y * 0.01f;
                state.OrbitDrag = mouse.rightButton.isPressed;
                state.PanDrag = mouse.middleButton.isPressed;
                state.Select = mouse.leftButton.wasPressedThisFrame;
                state.PointerPosition = mouse.position.ReadValue();
            }
#elif ENABLE_LEGACY_INPUT_MANAGER
            state.Move = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
            state.Ascend = (Input.GetKey(KeyCode.E) ? 1f : 0f) - (Input.GetKey(KeyCode.Q) ? 1f : 0f);
            state.Boost = Input.GetKey(KeyCode.LeftShift);
            state.CycleMode = Input.GetKeyDown(KeyCode.Tab);
            state.Focus = Input.GetKeyDown(KeyCode.F);
            state.TogglePause = Input.GetKeyDown(KeyCode.Space);
            state.ToggleWalk = Input.GetKeyDown(KeyCode.V);
            state.Menu = Input.GetKeyDown(KeyCode.Escape);
            state.ToggleFullscreen = Input.GetKeyDown(KeyCode.F11);
            state.TimeScaleStep =
                (Input.GetKeyDown(KeyCode.RightBracket) ? 1f : 0f) -
                (Input.GetKeyDown(KeyCode.LeftBracket) ? 1f : 0f);

            state.Look = new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * 12f;
            state.Zoom = Input.GetAxisRaw("Mouse ScrollWheel");
            state.OrbitDrag = Input.GetMouseButton(1);
            state.PanDrag = Input.GetMouseButton(2);
            state.Select = Input.GetMouseButtonDown(0);
            state.PointerPosition = Input.mousePosition;
#endif
            // With the cursor locked (walk mode) the pointer is the crosshair, not wherever the
            // hidden mouse last was.
            if (Cursor.lockState == CursorLockMode.Locked)
                state.PointerPosition = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);

            return state;
        }
    }
}

using UnityEngine;
using UnityEngine.InputSystem;

namespace Race
{
    /// <summary>
    /// Reads the local player's input from the Input System.
    /// </summary>
    [CreateAssetMenu(fileName = "InputReader", menuName = "Race/InputReader")]
    public class InputReader : ScriptableObject, PlayerInputActions.IPlayerActions, IDrive, IInputToggle
    {
        PlayerInputActions inputActions;

        public Vector2 Move => inputActions?.Player.Move.ReadValue<Vector2>() ?? Vector2.zero;
        public bool IsBraking => inputActions != null && inputActions.Player.Brake.ReadValue<float>() > 0f;

        void OnEnable()
        {
            if (inputActions != null) return;

            inputActions = new PlayerInputActions();
            inputActions.Player.SetCallbacks(this);
        }

        void OnDisable() => inputActions?.Disable();

        public void Enable() => inputActions?.Enable();
        public void Disable() => inputActions?.Disable();

        // Values are polled every tick, so the callbacks are not needed.
        public void OnMove(InputAction.CallbackContext context) { }
        public void OnLook(InputAction.CallbackContext context) { }
        public void OnFire(InputAction.CallbackContext context) { }
        public void OnBrake(InputAction.CallbackContext context) { }
    }
}

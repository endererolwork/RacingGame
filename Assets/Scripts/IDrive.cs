using UnityEngine;

namespace Race
{
    /// <summary>
    /// Anything that can drive a kart: the local player, an AI driver, a replay...
    /// </summary>
    public interface IDrive
    {
        Vector2 Move { get; }
        bool IsBraking { get; }
    }

    /// <summary>
    /// Input sources that make decisions per simulation tick (for example AI drivers).
    /// </summary>
    public interface ITickedDrive : IDrive
    {
        void OnSimulationTick(float deltaTime);
    }

    /// <summary>
    /// Input sources that need to be switched on and off (for example Input System actions).
    /// </summary>
    public interface IInputToggle
    {
        void Enable();
        void Disable();
    }
}

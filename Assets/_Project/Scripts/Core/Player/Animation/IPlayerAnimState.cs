namespace NightShiftJanitor.Core.Animation
{
    /// <summary>
    /// Contract for a single animation state in the player's UpperBody/Action state machine.
    /// </summary>
    public interface IPlayerAnimState
    {
        void Enter();
        void Execute();
        void Exit();
    }
}

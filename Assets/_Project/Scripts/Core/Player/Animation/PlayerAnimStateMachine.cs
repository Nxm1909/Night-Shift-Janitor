namespace NightShiftJanitor.Core.Animation
{
    /// <summary>
    /// Manages transitions and per-frame execution of <see cref="IPlayerAnimState"/> instances.
    /// </summary>
    public sealed class PlayerAnimStateMachine
    {
        public IPlayerAnimState CurrentState { get; private set; }

        public void Initialize(IPlayerAnimState startingState)
        {
            CurrentState = startingState;
            CurrentState?.Enter();
        }

        public void ChangeState(IPlayerAnimState nextState)
        {
            if (nextState == null || ReferenceEquals(CurrentState, nextState)) return;

            CurrentState?.Exit();
            CurrentState = nextState;
            CurrentState.Enter();
        }

        public void Tick()
        {
            CurrentState?.Execute();
        }
    }
}

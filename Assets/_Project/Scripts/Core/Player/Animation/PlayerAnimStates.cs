using UnityEngine;

namespace NightShiftJanitor.Core.Animation
{
    /// <summary>
    /// Shared base for player animation states to avoid boilerplate presenter references.
    /// </summary>
    public abstract class PlayerAnimStateBase : IPlayerAnimState
    {
        protected readonly PlayerAnimationPresenter Presenter;

        protected PlayerAnimStateBase(PlayerAnimationPresenter presenter)
        {
            Presenter = presenter;
        }

        public virtual void Enter() { }
        public virtual void Execute() { }
        public virtual void Exit() { }
    }

    public sealed class EmptyHandAnimState : PlayerAnimStateBase
    {
        public EmptyHandAnimState(PlayerAnimationPresenter presenter) : base(presenter) { }

        public override void Enter() => Presenter.SetHoldingTool(false);
    }

    public sealed class HoldToolAnimState : PlayerAnimStateBase
    {
        public HoldToolAnimState(PlayerAnimationPresenter presenter) : base(presenter) { }

        public override void Enter() => Presenter.SetHoldingTool(true);
    }

    /// <summary>
    /// Sustained tool-use state (e.g., Sweep or Mop) parameterized by Animator bool hash.
    /// </summary>
    public sealed class CleaningAnimState : PlayerAnimStateBase
    {
        private readonly int _boolHash;

        public CleaningAnimState(PlayerAnimationPresenter presenter, int boolHash) : base(presenter)
        {
            _boolHash = boolHash;
        }

        public override void Enter() => Presenter.SetBool(_boolHash, true);
        public override void Exit() => Presenter.SetBool(_boolHash, false);
    }

    /// <summary>
    /// One-shot triggered action state (e.g., EquipBroom, PickUp, PushDoor) that returns to idle/hold after its duration.
    /// </summary>
    public sealed class TimedActionAnimState : PlayerAnimStateBase
    {
        private readonly int _triggerHash;
        private readonly float _duration;
        private float _remaining;

        public TimedActionAnimState(PlayerAnimationPresenter presenter, int triggerHash, float duration) : base(presenter)
        {
            _triggerHash = triggerHash;
            _duration = Mathf.Max(0.05f, duration);
        }

        public override void Enter()
        {
            _remaining = _duration;
            Presenter.SetTrigger(_triggerHash);
        }

        public override void Execute()
        {
            _remaining -= Time.deltaTime;
            if (_remaining <= 0f)
            {
                Presenter.ReturnToDefaultHandState();
            }
        }
    }
}

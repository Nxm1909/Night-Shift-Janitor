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
        private readonly string _stateName;

        public CleaningAnimState(PlayerAnimationPresenter presenter, int boolHash, string stateName) : base(presenter)
        {
            _boolHash = boolHash;
            _stateName = stateName;
        }

        public override void Enter()
        {
            Presenter.SetBool(_boolHash, true);
            Presenter.CrossFadeBaseToLocomotion();
            Presenter.CrossFadeUpperBody(_stateName, 0.1f);
        }

        public override void Exit() => Presenter.SetBool(_boolHash, false);
    }

    /// <summary>
    /// One-shot triggered action state (e.g., EquipBroom, PickUp, PushDoor) that returns to idle/hold after its duration.
    /// </summary>
    public sealed class TimedActionAnimState : PlayerAnimStateBase
    {
        private readonly int _triggerHash;
        private float _duration;
        private float _remaining;
        private bool _completedNaturally;

        public TimedActionAnimState(PlayerAnimationPresenter presenter, int triggerHash, float duration) : base(presenter)
        {
            _triggerHash = triggerHash;
            _duration = Mathf.Max(0.05f, duration);
        }

        public void SetDuration(float duration)
        {
            _duration = Mathf.Max(0.05f, duration);
        }

        public override void Enter()
        {
            _completedNaturally = false;
            _remaining = _duration;
            Presenter.SetTrigger(_triggerHash);
        }

        public override void Execute()
        {
            _remaining -= Time.deltaTime;
            if (_remaining <= 0f)
            {
                _completedNaturally = true;
                Presenter.ReturnToDefaultHandState();
            }
        }

        public override void Exit()
        {
            Presenter.ResetTrigger(_triggerHash);
            if (!_completedNaturally)
            {
                Presenter.CrossFadeDefaultLayers();
            }
        }
    }

    /// <summary>Pushing the cart: both hands forward on its handle until it is let go.</summary>
    public sealed class PushCartAnimState : PlayerAnimStateBase
    {
        public PushCartAnimState(PlayerAnimationPresenter presenter) : base(presenter) { }

        public override void Enter()
        {
            Presenter.SetHoldingTool(false);
            Presenter.CrossFadeToPushCart(true);
        }

        public override void Exit() => Presenter.CrossFadeToPushCart(false);
    }
}

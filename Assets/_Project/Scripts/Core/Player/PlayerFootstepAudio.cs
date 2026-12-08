using UnityEngine;
using System.Collections.Generic;

namespace NightShiftJanitor.Core
{
    [DefaultExecutionOrder(80)]
    [RequireComponent(typeof(PlayerController),typeof(PlayerMovement))]
    public sealed class PlayerFootstepAudio : MonoBehaviour
    {
        [SerializeField] private AudioSource footstepSource;
        [SerializeField, Min(0f)] private float minimumMoveSpeed = .15f;
        [SerializeField] private AudioClip[] footstepClips;
        [Tooltip("Normalized left/right foot contact times sampled from the Walk clip.")]
        [SerializeField] private Vector2 walkContactPhases = new Vector2(0f,.5f);
        [Tooltip("Normalized left/right foot contact times sampled from the Run clip.")]
        [SerializeField] private Vector2 runContactPhases = new Vector2(0f,.5f);
        [Tooltip("Footsteps while crouch-walking are this much quieter.")]
        [SerializeField, Range(0f,1f)] private float crouchVolume = .45f;
        private PlayerController _controller;
        private PlayerMovement _movement;
        private Animator _animator;
        private readonly List<AnimatorClipInfo> _clips = new();
        private float _previousPhase;
        private bool _tracking;
        private int _stepIndex;
        internal int PlayedFootsteps { get; private set; }

        private void Awake()
        {
            _controller=GetComponent<PlayerController>();_movement=GetComponent<PlayerMovement>();
            _animator=GetComponentInChildren<Animator>();
            if(!footstepSource){Debug.LogError("[PlayerFootstepAudio] Assign a dedicated AudioSource.",this);enabled=false;return;}
            footstepSource.playOnAwake=false;footstepSource.loop=false;footstepSource.spatialBlend=0f;footstepSource.Stop();
        }
        private void LateUpdate()
        {
            var velocity=_movement.CurrentVelocity;
            bool moving=Time.timeScale>0f&&!AudioListener.pause&&_controller.isActiveAndEnabled&&_movement.IsGrounded&&
                new Vector2(velocity.x,velocity.z).magnitude>minimumMoveSpeed&&_animator&&_animator.isActiveAndEnabled;
            var state=_animator?_animator.GetCurrentAnimatorStateInfo(0):default;
            bool crouched=state.IsName("CrouchLocomotion");
            if(!moving||!state.IsName("Locomotion")&&!crouched)
            {
                _tracking=false;if(footstepSource.isPlaying)footstepSource.Stop();return;
            }
            float phase=state.normalizedTime;
            if(!_tracking||phase<_previousPhase||phase-_previousPhase>2f)
            {_tracking=true;_previousPhase=phase;return;}
            _animator.GetCurrentAnimatorClipInfo(0,_clips);
            float strongest=-1f;bool running=false;
            foreach(var clip in _clips)if(clip.weight>strongest)
            {strongest=clip.weight;running=clip.clip.name.Contains("Run");}
            Vector2 contacts=running?runContactPhases:walkContactPhases;
            bool left=Crossed(_previousPhase,phase,contacts.x),right=Crossed(_previousPhase,phase,contacts.y);
            _previousPhase=phase;
            if(left||right)
            {
                var clip=footstepClips!=null&&footstepClips.Length>0?footstepClips[_stepIndex++%footstepClips.Length]:footstepSource.clip;
                if(clip){footstepSource.PlayOneShot(clip,crouched?crouchVolume:1f);PlayedFootsteps++;}
            }
        }
        private static bool Crossed(float before,float after,float contact)=>Mathf.FloorToInt(after-contact)>Mathf.FloorToInt(before-contact);
        private void OnDisable(){_tracking=false;if(footstepSource)footstepSource.Stop();}
    }
}

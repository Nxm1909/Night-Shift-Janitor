using System;
using System.Collections;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.UI;
using UnityEngine;
using UnityEngine.InputSystem;

namespace NightShiftJanitor.Gameplay.Stress
{
    // A presentation lease: disposing it restores only the HUD/clock owned by this sequence.
    internal sealed class EncounterCinematic : IDisposable
    {
        private readonly UnityEngine.Object owner;
        private readonly ShiftTimeManager clock;
        private readonly DayBootstrapper bootstrapper;
        private readonly int firstFrame = Time.frameCount;
        private bool skipped, disposed;

        public EncounterCinematic(UnityEngine.Object owner, ShiftTimeManager clock)
        {
            this.owner = owner;
            this.clock = clock;
            bootstrapper = UnityEngine.Object.FindFirstObjectByType<DayBootstrapper>();
            clock?.SetCinematicPaused(owner, true);
            HudVisibility.Hide(owner);
        }

        public bool SkipRequested
        {
            get
            {
                if (Time.timeScale > 0f && bootstrapper?.IsGameplayPaused != true &&
                    Time.frameCount > firstFrame &&
                    (TouchControls.PrimaryPressedThisFrame() || TouchControls.ScreenHoldSeconds > .5f))
                    skipped = true;
                return skipped;
            }
        }

        public float DeltaTime => Time.deltaTime * (SkipRequested ? 8f : 1f);
        public IEnumerator Wait(float seconds)
        {
            while (seconds > 0f && !SkipRequested)
            {
                seconds -= Time.deltaTime;
                yield return null;
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            clock?.SetCinematicPaused(owner, false);
            HudVisibility.Show(owner);
        }
    }
}

using System;

namespace NightShiftJanitor.AR
{
    /// <summary>How an embedded AR minigame ended (mobile game).</summary>
    public sealed class ArMinigameOutcome
    {
        /// <summary>The map was shown: the code counts as used for this shift.</summary>
        public bool Started;
        /// <summary>Every monster was banished.</summary>
        public bool Won;
        public int Banished;
        public int Total;
        public float Seconds;
        public int ByGesture;
        public int ByButton;
        /// <summary>Why AR could not run (no ARCore, camera refused...) in both languages, or null.</summary>
        public ArPhrase Failure;
    }

    /// <summary>What the mobile game asks the AR scene to play.</summary>
    public sealed class ArLaunchRequest
    {
        /// <summary>Zone of the code found in the game (ArAreaCatalog id).</summary>
        public string AreaId;
        /// <summary>The map appeared (the hidden code was found in the room).</summary>
        public Action MapShown;
        /// <summary>The player left the minigame; the game unloads the AR scene and resumes.</summary>
        public Action<ArMinigameOutcome> Closed;
    }

    /// <summary>
    /// Hand-over between the mobile game and the AR scene loaded on top of it. The game sets <see cref="Pending"/>
    /// before loading the scene; the AR controller sees it and skips the real QR scan (the code is on the same screen),
    /// hiding a virtual copy of the code in the room instead. The stand-alone AR app never sets it.
    /// </summary>
    public static class ArLaunch
    {
        public static ArLaunchRequest Pending { get; private set; }
        public static bool Embedded => Pending != null;

        public static void Begin(ArLaunchRequest request) => Pending = request;

        public static void Clear() => Pending = null;

        public static void NotifyMapShown() => Pending?.MapShown?.Invoke();

        public static void Close(ArMinigameOutcome outcome) => Pending?.Closed?.Invoke(outcome);
    }
}

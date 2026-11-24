namespace NightShiftJanitor.Gameplay
{
    public sealed class ObjectiveProgressEvent
    {
        public ObjectiveId ObjectiveId { get; }
        public float Value { get; }

        public ObjectiveProgressEvent(ObjectiveId objectiveId, float value)
        {
            ObjectiveId = objectiveId;
            Value = value;
        }
    }
}

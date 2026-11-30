namespace Game.Core.Configs
{
    public readonly struct InputConfigData
    {
        public readonly float TapMaxTime;
        public readonly float DragThreshold;
        public readonly float DoubleTapMaxInterval;
        public readonly float DoubleTapDistance;
        public readonly float ArenaScaleMin;
        public readonly float ArenaScaleMax;

        public InputConfigData(
            float tapMaxTime,
            float dragThreshold,
            float doubleTapMaxInterval,
            float doubleTapDistance,
            float arenaScaleMin,
            float arenaScaleMax)
        {
            TapMaxTime = tapMaxTime;
            DragThreshold = dragThreshold;
            if (!float.IsFinite(doubleTapMaxInterval) || doubleTapMaxInterval <= 0
                || !float.IsFinite(doubleTapDistance) || doubleTapDistance <= 0)
            {
                throw new System.ArgumentOutOfRangeException(nameof(doubleTapMaxInterval));
            }

            DoubleTapMaxInterval = doubleTapMaxInterval;
            DoubleTapDistance = doubleTapDistance;
            ArenaScaleMin = arenaScaleMin;
            ArenaScaleMax = arenaScaleMax;
        }
    }
}

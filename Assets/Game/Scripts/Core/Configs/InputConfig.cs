using Alchemy.Inspector;
using UnityEngine;

namespace Game.Core.Configs
{
    [CreateAssetMenu(fileName = "Input Config", menuName = "Game/Configs/Input Config", order = 0)]
    public class InputConfig : ScriptableObject
    {
        [BoxGroup("Gestures")]
        [Tooltip("Maximum touch duration in seconds that still counts as a tap.")]
        [SerializeField] private float _tapMaxTime = 0.3f;

        [BoxGroup("Gestures")]
        [Tooltip("Finger movement in dp (pixels at 160 dpi) after which a touch becomes a drag.")]
        [SerializeField] private float _dragThreshold = 10f;

        [BoxGroup("Gestures"), Min(0.01f)]
        [Tooltip("Maximum interval between tap releases for a hook double tap, in seconds.")]
        [SerializeField] private float _doubleTapMaxInterval = 0.25f;

        [BoxGroup("Gestures"), Min(0.1f)]
        [Tooltip("Maximum distance between double tap positions in dp (pixels at 160 dpi).")]
        [SerializeField] private float _doubleTapDistance = 32f;

        [BoxGroup("Arena Scale")]
        [Tooltip("Minimum ArenaRoot scale, meters per arena unit.")]
        [SerializeField] private float _arenaScaleMin = 0.02f;

        [BoxGroup("Arena Scale")]
        [Tooltip("Maximum ArenaRoot scale, meters per arena unit.")]
        [SerializeField] private float _arenaScaleMax = 0.08f;

        public InputConfigData ToData()
        {
            return new InputConfigData(
                _tapMaxTime,
                _dragThreshold,
                _doubleTapMaxInterval,
                _doubleTapDistance,
                _arenaScaleMin,
                _arenaScaleMax);
        }
    }
}

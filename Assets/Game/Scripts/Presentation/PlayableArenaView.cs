using Game.Core.Configs;
using Game.Core.Geometry;
using Game.Core.Hook;
using Game.Core.Hero;
using Game.Core.Match;
using Game.Input.Routing;

using UnityEngine;
using Unity.Mathematics;

namespace Game.Presentation
{
    public sealed class PlayableArenaView : MonoBehaviour
    {
        [SerializeField] private Transform _hero;
        [SerializeField] private Transform _dummy;
        [SerializeField] private Transform _floor;
        [SerializeField] private Transform _river;
        [SerializeField] private Transform[] _corners = System.Array.Empty<Transform>();
        [SerializeField] private LineRenderer _hook;
        [SerializeField] private float _hookWidth = 0.12f;

        [SerializeField] private Camera _camera;

        private Vector2 _size;
        private float _aspect;
        private RoomArena _cameraRoom;
        private bool _cameraAR;
        private Vector2 _defaultSize;
        private Vector3 _cameraHome;
        private FacingIndicator _heroFacing;
        private FacingIndicator _dummyFacing;
        private void Awake()
        {
            ArenaLineRenderer.Initialize(_hook);
            EnsureFacingIndicators();
        }

        private void EnsureFacingIndicators()
        {
            if (_heroFacing == null)
            {
                _heroFacing = FacingIndicator.Create(transform, _hero.GetComponent<Renderer>().sharedMaterial);
            }

            if (_dummyFacing == null)
            {
                _dummyFacing = FacingIndicator.Create(transform, _dummy.GetComponent<Renderer>().sharedMaterial);
            }
        }

        private void LateUpdate()
        {
            bool room = Game.Net.MatchStateNet.Active?.IsRoom == true;
            _floor.gameObject.SetActive(!room);
            _river.gameObject.SetActive(!room);

            foreach (Transform corner in _corners)
            {
                corner.gameObject.SetActive(!room);
            }

            UpdateRoomCamera();
        }

        public void Configure(ArenaConfigData arena)
        {
            _size = new Vector2(arena.Size.x, arena.Size.y);
            _defaultSize = _size;
            _cameraHome = _camera.transform.position;
            _floor.localScale = new Vector3(arena.Size.x, 0.15f, arena.Size.y);
            _river.localScale = new Vector3(arena.RiverWidth, 0.05f, arena.Size.y);
            FitCamera();
        }

        public void SetSandboxVisible(bool visible)
        {
            EnsureFacingIndicators();
            _hero.gameObject.SetActive(visible);
            _dummy.gameObject.SetActive(visible);
            _heroFacing.gameObject.SetActive(visible);
            _dummyFacing.gameObject.SetActive(visible);
            _hook.gameObject.SetActive(visible);
        }

        private void FitCamera()
        {
            _aspect = _camera.aspect;
            _camera.orthographicSize = Mathf.Max(_size.y / 2f / Mathf.Sin(60 * Mathf.Deg2Rad),
                _size.x / (2f * _aspect)) * 1.2f;
        }

        private void UpdateRoomCamera()
        {
            RoomArena room = Game.Net.MatchStateNet.Active?.Room;
            bool useAR = ArenaMode.UseAR;
            if (ReferenceEquals(room, _cameraRoom) && useAR == _cameraAR && Mathf.Approximately(_aspect, _camera.aspect))
            {
                return;
            }

            _cameraRoom = room;
            _cameraAR = useAR;
            _size = _defaultSize;
            _camera.transform.position = _cameraHome;
            if (room != null && !useAR)
            {
                float2 size = room.Bounds.Max - room.Bounds.Min;
                float2 center = (room.Bounds.Max + room.Bounds.Min) * 0.5f;
                _size = new Vector2(size.x, size.y);
                _camera.transform.position += transform.TransformVector(new Vector3(center.x, 0, center.y));
            }

            FitCamera();
        }

        public void Render(
            MatchSimulation simulation,
            HeroState previousHero,
            HeroState previousDummy,
            HookState previousHook,
            float alpha)
        {
            if (_camera.aspect != _aspect)
            {
                FitCamera();
            }

            var hero = simulation.GetHero(0);
            var dummy = simulation.GetHero(1);
            float2 heroPosition = math.lerp(previousHero.Pos, hero.Pos, alpha);
            float2 dummyPosition = math.lerp(previousDummy.Pos, dummy.Pos, alpha);
            _hero.localPosition = Point(heroPosition.x, heroPosition.y, 0.75f);
            _dummy.localPosition = Point(dummyPosition.x, dummyPosition.y, 0.75f);
            _dummy.localScale = dummy.Alive ? new Vector3(1, 0.75f, 1) : new Vector3(1, 0.3f, 1);
            RenderFacing(_hero, _heroFacing, hero);
            RenderFacing(_dummy, _dummyFacing, dummy);
            HookState hook = simulation.GetHook(0);
            _hook.enabled = hook.Phase != HookPhase.Idle;
            float2 tip = hook.Tip;
            bool sameSegment = hook.Phase == previousHook.Phase && math.all(hook.Origin == previousHook.Origin)
                && hook.ReturnIndex == previousHook.ReturnIndex;
            if (sameSegment)
            {
                tip = math.lerp(previousHook.Tip, hook.Tip, alpha);
            }

            int count = hook.Path.Count;
            if (hook.Phase != HookPhase.Extending)
            {
                count = math.clamp(hook.ReturnIndex + 1, 0, count);
            }

            ArenaLineRenderer.Draw(
                _hook,
                transform,
                new Vector2(heroPosition.x, heroPosition.y),
                hook.Path,
                count,
                new Vector2(tip.x, tip.y),
                0.5f,
                _hookWidth);
        }

        private static void RenderFacing(Transform body, FacingIndicator indicator, HeroState hero)
        {
            var facing = new Vector2(hero.Facing.x, hero.Facing.y);
            indicator.Render(body.localPosition, facing, hero.Alive);
            if (facing.sqrMagnitude > 0)
            {
                body.localRotation = Quaternion.Euler(0, Mathf.Atan2(facing.x, facing.y) * Mathf.Rad2Deg, 0);
            }
        }

        private static Vector3 Point(float x, float y, float height) => new(x, height, y);
    }
}

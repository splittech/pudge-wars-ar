using System.Collections.Generic;
using Game.Net;
using UnityEngine;

namespace Game.Presentation
{
    public sealed class HarpoonTraceView : MonoBehaviour
    {
        private sealed class Trace
        {
            public LineRenderer Line;
            public float Until;
        }

        private readonly List<Trace> _traces = new();
        private Material _material;

        private void OnEnable()
        {
            HeroNet.HarpoonTrace += Show;
        }

        private void OnDisable()
        {
            HeroNet.HarpoonTrace -= Show;
        }

        private void Show(HeroNet hero, Vector2 origin, Vector2 end)
        {
            if (hero.ViewArenaRoot != transform || !hero.IsArenaVisible)
            {
                return;
            }

            Trace trace = _traces.Find(value => !value.Line.enabled);
            if (trace == null)
            {
                if (_material == null)
                {
                    _material = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                    _material.SetColor("_BaseColor", Color.cyan);
                }

                var lineObject = new GameObject("Harpoon trace");
                lineObject.transform.SetParent(transform, false);
                var line = lineObject.AddComponent<LineRenderer>();
                line.sharedMaterial = _material;
                line.useWorldSpace = false;
                line.positionCount = 2;
                line.widthMultiplier = 0.06f;
                trace = new Trace { Line = line };
                _traces.Add(trace);
            }

            trace.Line.enabled = true;
            trace.Line.widthMultiplier = 0.06f * Mathf.Abs(transform.lossyScale.x);
            trace.Line.SetPosition(0, new Vector3(origin.x, 0.5f, origin.y));
            trace.Line.SetPosition(1, new Vector3(end.x, 0.5f, end.y));
            trace.Until = Time.unscaledTime + 0.15f;
        }

        private void Update()
        {
            foreach (Trace trace in _traces)
            {
                if (Time.unscaledTime >= trace.Until)
                {
                    trace.Line.enabled = false;
                }
            }
        }

        private void OnDestroy()
        {
            if (_material != null)
            {
                Destroy(_material);
            }
        }
    }
}

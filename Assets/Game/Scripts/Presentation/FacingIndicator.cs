using UnityEngine;

namespace Game.Presentation
{
    public sealed class FacingIndicator : MonoBehaviour
    {
        private Mesh _mesh;
        private MeshRenderer _renderer;

        public static FacingIndicator Create(Transform parent, Material material)
        {
            var root = new GameObject("Facing Indicator");
            root.transform.SetParent(parent, false);
            var indicator = root.AddComponent<FacingIndicator>();
            indicator._mesh = new Mesh
            {
                name = "Facing Arrow",
                vertices = new[]
                {
                    new Vector3(-0.18f, 0, 0.65f),
                    new Vector3(0, 0, 1.2f),
                    new Vector3(0.18f, 0, 0.65f)
                },
                triangles = new[] { 0, 1, 2 }
            };
            indicator._mesh.RecalculateNormals();
            root.AddComponent<MeshFilter>().sharedMesh = indicator._mesh;
            indicator._renderer = root.AddComponent<MeshRenderer>();
            indicator._renderer.sharedMaterial = material;
            indicator._renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            indicator._renderer.receiveShadows = false;
            var properties = new MaterialPropertyBlock();
            properties.SetColor("_BaseColor", new Color(1, 0.9f, 0.15f));
            indicator._renderer.SetPropertyBlock(properties);
            return indicator;
        }

        public void Render(Vector3 position, Vector2 facing, bool visible)
        {
            _renderer.enabled = visible;
            transform.localPosition = new Vector3(position.x, 0.08f, position.z);
            if (facing.sqrMagnitude > 0)
            {
                transform.localRotation = Quaternion.Euler(0, Mathf.Atan2(facing.x, facing.y) * Mathf.Rad2Deg, 0);
            }
        }

        private void OnDestroy()
        {
            if (_mesh != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(_mesh);
                }
                else
                {
                    DestroyImmediate(_mesh);
                }
            }
        }
    }
}

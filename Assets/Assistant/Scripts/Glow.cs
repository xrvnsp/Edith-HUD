using UnityEngine;

namespace SuryaMR
{
    /// <summary>Soft additive light sprites, drawn in code: a round glow for flashes and sparks, a streak for beams.</summary>
    public static class Glow
    {
        static Texture2D soft, streak;

        /// <summary>A round glow, bright in the middle and gone at the edge.</summary>
        public static Texture2D Soft => soft != null ? soft : soft = Draw(64, 64, (x, y) =>
            Mathf.Pow(Mathf.Clamp01(1f - Mathf.Sqrt(x * x + y * y)), 2.2f));

        /// <summary>Bright along the middle of a line and fading to both sides, whatever the position along it.</summary>
        public static Texture2D Streak => streak != null ? streak : streak = Draw(4, 64, (x, y) =>
            Mathf.Pow(Mathf.Clamp01(1f - Mathf.Abs(y)), 1.7f));

        static Texture2D Draw(int width, int height, System.Func<float, float, float> alpha)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave
            };
            var pixels = new Color[width * height];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    pixels[y * width + x] = new Color(1f, 1f, 1f,
                        alpha((x + 0.5f) / width * 2f - 1f, (y + 0.5f) / height * 2f - 1f));
            texture.SetPixels(pixels);
            texture.Apply(false, true);
            return texture;
        }

        /// <summary>A material that adds light. With overlay it shows through everything.</summary>
        public static Material Material(Texture2D picture, bool overlay = false)
        {
            var shader = Resources.Load<Shader>("AssistantGlow");
            if (shader == null) Debug.LogError("[Glow] The glow shader is missing from Resources.");
            var material = new Material(shader != null ? shader : Shader.Find("Sprites/Default")) { mainTexture = picture };
            if (material.HasProperty("_ZTest")) material.SetFloat("_ZTest", overlay ? 8f : 4f);
            return material;
        }

        /// <summary>A flat square, one unit across, with its picture on it and white vertex colours.</summary>
        public static Mesh Square()
        {
            var mesh = new Mesh
            {
                vertices = new[] { new Vector3(-0.5f, -0.5f), new Vector3(-0.5f, 0.5f), new Vector3(0.5f, 0.5f), new Vector3(0.5f, -0.5f) },
                uv = new[] { new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0) },
                colors = new[] { Color.white, Color.white, Color.white, Color.white },
                triangles = new[] { 0, 1, 2, 0, 2, 3 }
            };
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}

using UnityEngine;
using UnityEngine.UI;

namespace RouletteDeluxe
{
    // The gold side arcs and the embossed sockets are baked into the same 1280x242 image.
    public sealed class RouletteDeckPanelEdges : BaseMeshEffect
    {
        public override void ModifyMesh(VertexHelper mesh)
        {
            if (!IsActive()) return;
            var image = (RawImage)graphic;
            Rect art = ((RectTransform)image.rectTransform.parent).rect;
            Rect frame = image.rectTransform.rect;
            float extraX = Mathf.Max(0, (frame.width - art.width) * .5f);
            float extraY = Mathf.Max(0, (frame.height - art.height) * .5f);
            // Aspect fitting leaves space on only one axis. On wider glass keep
            // the whole design at its calibrated scale, including its red grain.
            if (extraX >= .01f)
            {
                FillHorizontalMargins(mesh, image.color, frame, art.width, extraX);
                return;
            }
            if (extraY < .01f) return;

            // The gaps between the arcs and the first/last socket contain only blue paint.
            // Join the two mappings there so neither a rim nor a socket crosses the join.
            float[] u = { 0, 4, 12, 272, 280, 1098, 1106, art.width - 12, art.width - 4, art.width };
            float[] v = { 0, 4, 12, art.height - 12, art.height - 4, art.height };
            mesh.Clear();
            for (int row = 0; row < v.Length; row++)
            {
                float socketY = PanelPosition(v[row], row, v.Length, extraY);
                float rimY = v[row] * frame.height / art.height;
                for (int col = 0; col < u.Length; col++)
                {
                    float x = frame.xMin + u[col];
                    float y = frame.yMin + (col == 4 || col == 5 ? socketY : rimY);
                    mesh.AddVert(new Vector3(x, y, 0), image.color,
                        new Vector2(u[col] / art.width, v[row] / art.height));
                    if (row == 0 || col == 0) continue;
                    int i = row * u.Length + col;
                    mesh.AddTriangle(i - u.Length - 1, i - 1, i);
                    mesh.AddTriangle(i, i - u.Length, i - u.Length - 1);
                }
            }
        }

        private static void FillHorizontalMargins(VertexHelper mesh, Color32 color, Rect frame,
            float artWidth, float margin)
        {
            mesh.Clear();
            float left = frame.xMin + margin, right = left + artWidth;
            AddStrip(mesh, color, frame, left, right, 0, 1);
            // The outer 96 artwork pixels on each side contain only background.
            // Reflect at each join so both the grain and the thin horizontal trim meet.
            const float grainWidth = 96f;
            bool forward = true;
            for (float offset = 0; offset < margin; offset += grainWidth)
            {
                float length = Mathf.Min(grainWidth, margin - offset);
                float near = forward ? 0 : grainWidth / artWidth;
                float far = near + (forward ? length : -length) / artWidth;
                AddStrip(mesh, color, frame, left - offset - length, left - offset, far, near);
                AddStrip(mesh, color, frame, right + offset, right + offset + length, 1 - near, 1 - far);
                forward = !forward;
            }
        }

        private static void AddStrip(VertexHelper mesh, Color32 color, Rect frame,
            float left, float right, float uLeft, float uRight)
        {
            int start = mesh.currentVertCount;
            mesh.AddVert(new Vector3(left, frame.yMin), color, new Vector2(uLeft, 0));
            mesh.AddVert(new Vector3(left, frame.yMax), color, new Vector2(uLeft, 1));
            mesh.AddVert(new Vector3(right, frame.yMax), color, new Vector2(uRight, 1));
            mesh.AddVert(new Vector3(right, frame.yMin), color, new Vector2(uRight, 0));
            mesh.AddTriangle(start, start + 1, start + 2);
            mesh.AddTriangle(start + 2, start + 3, start);
        }

        private static float PanelPosition(float source, int stop, int count, float extra)
        {
            if (stop < 2) return source;
            if (stop < count - 2) return source + extra;
            return source + 2 * extra;
        }
    }
}

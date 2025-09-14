using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace SierpinskiRender.Rendering
{
    // A simple persistent vector-based 3D canvas control using GDI+ as a fallback renderer.
    // It stores scene data separately and only reprojects/redraws on demand, so zoom/resize
    // does not trigger expensive data recomputation.
    public class PersistentVector3DCanvas : Control
    {
        private VectorScene3D _scene;
        private float _zoom = 1.0f;
        private float _yaw = 0.0f;
        private float _pitch = 0.0f;
        private bool _antialias = true;

        public PersistentVector3DCanvas()
        {
            this.DoubleBuffered = true; // prevent flicker
            this.SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            this.BackColor = Color.White;
        }

        // Fired before drawing begins.
        public event EventHandler DrawStarted;
        // Fired after drawing completes. Provides the number of points drawn and render time.
        public event EventHandler<DrawCompletedEventArgs> DrawCompleted;

        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public VectorScene3D Scene
        {
            get => _scene;
            set { _scene = value; Invalidate(); }
        }

        [DefaultValue(1.0f)]
        public float Zoom
        {
            get => _zoom;
            set { _zoom = Math.Max(0.01f, value); InvalidateView(); }
        }

        [DefaultValue(0.0f)]
        public float Yaw
        {
            get => _yaw;
            set { _yaw = value; InvalidateView(); }
        }

        [DefaultValue(0.0f)]
        public float Pitch
        {
            get => _pitch;
            set { _pitch = value; InvalidateView(); }
        }

        [DefaultValue(true)]
        public bool Antialias
        {
            get => _antialias;
            set { _antialias = value; InvalidateView(); }
        }

        // Call when scene content changed (points added/removed). Avoids recomputation on zoom.
        public void InvalidateScene()
        {
            this.Invalidate();
        }

        // Call when only camera/view params changed (zoom/rotation/resize). Does not touch scene.
        public void InvalidateView()
        {
            this.Invalidate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            InvalidateView();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            var sw = Stopwatch.StartNew();
            DrawStarted?.Invoke(this, EventArgs.Empty);

            var g = e.Graphics;
            if (_antialias)
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            }

            g.Clear(this.BackColor);
            var client = this.ClientRectangle;
            if (client.Width <= 0 || client.Height <= 0)
            {
                DrawCompleted?.Invoke(this, new DrawCompletedEventArgs(0, TimeSpan.Zero));
                return;
            }
            if (_scene == null)
            {
                DrawCompleted?.Invoke(this, new DrawCompletedEventArgs(0, TimeSpan.Zero));
                return;
            }

            // Camera transform matrix (rotation only; object space assumed near origin)
            Matrix.YawPitch(_yaw, _pitch, out var m11, out var m12, out var m13, out var m21, out var m22, out var m23, out var m31, out var m32, out var m33);

            // Simple orthographic-ish projection with manual zoom and viewport mapping
            float halfW = client.Width * 0.5f;
            float halfH = client.Height * 0.5f;

            var points = _scene.Snapshot();
            // Draw tiny squares for points for visibility
            int count = points.Length;
            if (count == 0)
            {
                DrawCompleted?.Invoke(this, new DrawCompletedEventArgs(0, sw.Elapsed));
                return;
            }

            // Choose point size based on zoom and density
            float pointSize = Math.Max(1f, _zoom * 1f);
            float halfPt = pointSize * 0.5f;
            using (var brush = new SolidBrush(Color.Black))
            {
                for (int i = 0; i < count; i++)
                {
                    var p = points[i];
                    // rotate
                    var pr = Matrix.Transform(p, m11, m12, m13, m21, m22, m23, m31, m32, m33);
                    // project (ignore Z; could add perspective by dividing by (1 + pr.Z * k))
                    float sx = halfW + pr.X * _zoom * halfW;
                    float sy = halfH - pr.Y * _zoom * halfH;
                    // draw pixel/point
                    g.FillRectangle(brush, sx - halfPt, sy - halfPt, pointSize, pointSize);
                }
            }

            DrawCompleted?.Invoke(this, new DrawCompletedEventArgs(count, sw.Elapsed));
        }
    }

    public sealed class DrawCompletedEventArgs : EventArgs
    {
        public int PointsDrawn { get; }
        public TimeSpan Elapsed { get; }
        public DrawCompletedEventArgs(int pointsDrawn, TimeSpan elapsed)
        {
            PointsDrawn = pointsDrawn;
            Elapsed = elapsed;
        }
    }
}
